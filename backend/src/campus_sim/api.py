import asyncio
import os
from contextlib import asynccontextmanager, suppress
from pathlib import Path
from threading import RLock

from fastapi import FastAPI, HTTPException, status, WebSocket, WebSocketDisconnect, Request
from fastapi.responses import RedirectResponse
from fastapi.staticfiles import StaticFiles

from campus_sim import __version__
from campus_sim.avoidance_demo import AvoidancePreview, avoidance_preview
from campus_sim.avoidance_simulation import simulate_avoidance
from campus_sim.dispatch_comparison import DispatchComparison, compare_dispatch
from campus_sim.domain import CommandAck, CreateRequest, Landmark, RequestView
from campus_sim.environment import EnvironmentUpdate
from campus_sim.service import MobilityService
from campus_sim.unity_map import unity_map
from campus_sim.web_demo import CrowdTime, DemoControl, DemoPlan, DemoScenario, DemoSession, DisplayPedestriansUpdate
from campus_sim.unity_drive import AutoMission, EgoObservation, DriveCommand
from pydantic import ValidationError, BaseModel, Field


class EditorMapReload(BaseModel):
    expected_geometry_hash: str = Field(pattern=r"^[0-9a-f]{64}$")
    geometry_hash: str = Field(pattern=r"^[0-9a-f]{64}$")


class PassengerCancellation(BaseModel):
    owner_id: str = Field(min_length=1, max_length=128)
    command_id: str = Field(min_length=1, max_length=128)


class PassengerEarlyDropoff(BaseModel):
    owner_id: str = Field(min_length=1, max_length=128)
    command_id: str = Field(min_length=1, max_length=128)


def create_app(service: MobilityService | None = None) -> FastAPI:
    @asynccontextmanager
    async def lifespan(app: FastAPI):
        async def advance():
            while True:
                app.state.service.step()
                if app.state.demo is not None:
                    await asyncio.to_thread(app.state.demo.advance)
                await asyncio.sleep(0.1)

        task = asyncio.create_task(advance())
        try:
            yield
        finally:
            task.cancel()
            with suppress(asyncio.CancelledError):
                await task

    app = FastAPI(title="Inha Mobil API", version=__version__, lifespan=lifespan)
    app.state.service = service or MobilityService.from_osm_map()
    app.state.demo = None
    app.state.demo_lock = RLock()
    if os.environ.get("CAMPUS_SIM_RECOVERY_DB"):
        app.state.demo = DemoSession(recovery_path=os.environ["CAMPUS_SIM_RECOVERY_DB"])

    def demo():
        with app.state.demo_lock:
            if app.state.demo is None:
                app.state.demo = DemoSession(recovery_path=os.environ.get("CAMPUS_SIM_RECOVERY_DB"))
            return app.state.demo

    @app.get("/", include_in_schema=False)
    def home():
        return RedirectResponse("/demo/")

    @app.get("/v1/demo/map")
    def demo_map():
        return demo().map

    @app.get("/v1/demo/state")
    def demo_state():
        return demo().state()

    @app.get("/v1/demo/crowd")
    def demo_crowd():
        return demo().crowd_state()

    @app.post("/v1/demo/crowd/time")
    def demo_crowd_time(command: CrowdTime):
        try:
            return demo().crowd_time(command)
        except ValueError as error:
            raise HTTPException(status_code=422, detail=str(error)) from error

    @app.get("/v1/demo/environment")
    def demo_environment():
        return demo().environment_state()

    @app.post("/v1/demo/environment")
    def demo_set_environment(command: EnvironmentUpdate):
        try:
            return demo().set_environment(command)
        except ValueError as error:
            raise HTTPException(status_code=422, detail=str(error)) from error

    @app.post("/v1/demo/display-pedestrians")
    def demo_set_display_pedestrians(command: DisplayPedestriansUpdate):
        return demo().set_display_pedestrians(command)

    @app.get("/v1/demo/unity-roads")
    def demo_unity_roads():
        return demo().unity_roads()

    @app.post("/v1/demo/unity/vehicles/{vehicle_id}/mission")
    def unity_mission(vehicle_id: str, command: AutoMission):
        session = demo()
        try:
            with session.lock:
                if session.physical_dispatch.busy(vehicle_id):
                    raise ValueError("Vehicle is reserved for an observed transport request")
                session.physical_dispatch.mission_energy_check(vehicle_id, command)
                return session.physical.mission(vehicle_id, command)
        except ValueError as error:
            raise HTTPException(status_code=409, detail=str(error)) from error

    @app.websocket("/v1/demo/unity/vehicles/{vehicle_id}/control")
    async def unity_control(websocket: WebSocket, vehicle_id: str):
        await websocket.accept()
        session = demo()
        physical, token = None, None
        try:
            with session.lock:
                physical = session.physical
                token = physical.connect(vehicle_id)
            while True:
                data = await websocket.receive_json()
                observation = EgoObservation.model_validate(data)
                with session.lock:
                    command = physical.observation(vehicle_id, token, observation)
                await websocket.send_json(DriveCommand.model_validate(command).model_dump(
                    mode="json", exclude_none=True,
                    exclude={"transport_phase"} if observation.schema_version < 4 else set()))
        except WebSocketDisconnect:
            pass
        except (ValueError, KeyError, ValidationError):
            await websocket.close(code=1008, reason="Invalid/stale ownership, session, map or observation")
        finally:
            if token is not None:
                with session.lock:
                    physical.disconnect(vehicle_id, token)

    @app.get("/v1/demo/unity-map")
    def demo_unity_map():
        session = demo()
        with session.lock:
            return unity_map(session.service)

    @app.get("/v1/desktop/info")
    def desktop_info():
        session = demo()
        with session.lock:
            return {
                "service_id": "inha-mobil-local-demo",
                "schema_version": 1,
                "map_schema_version": 1,
                "project_version": app.version,
                "listen_host": os.environ.get("CAMPUS_SIM_LISTEN_HOST", "unknown"),
                "process_id": os.getpid(),
                "run_id": session.run_id,
                "geometry_hash": unity_map(session.service)["geometry_hash"],
                "simulation_only": True,
                "physics_protocol_versions": [1, 2],
                "lane_profile_hash": session.physical.lanes.hash if session.physical.lanes else None,
            }

    @app.post("/v1/desktop/editor-map")
    def editor_map(command: EditorMapReload, request: Request):
        if request.client is None or request.client.host not in ("127.0.0.1", "::1") or request.headers.get("origin"):
            raise HTTPException(status_code=403, detail="Local Editor only")
        with app.state.demo_lock:
            session = demo()
            with session.lock:
                current = unity_map(session.service)["geometry_hash"]
                if current == command.geometry_hash:
                    return {"geometry_hash": current, "run_id": session.run_id}
                if current != command.expected_geometry_hash:
                    raise HTTPException(status_code=409, detail="Editor map changed concurrently")
                if session.service.requests or app.state.service.requests or any(v.connected for v in session.physical.vehicles.values()) or not session.clock.paused:
                    raise HTTPException(status_code=409, detail="Stop/reset the existing session and disconnect vehicles before editing locations")
                if session.recovery is not None:
                    raise HTTPException(status_code=409, detail="Stop the recovery server before changing map identity")
                replacement = DemoSession()
                if unity_map(replacement.service)["geometry_hash"] != command.geometry_hash:
                    raise HTTPException(status_code=409, detail="Generated map hash does not match Editor")
                replacement_service = replacement.factory()
                app.state.service = replacement_service
                app.state.demo = replacement
                return {"geometry_hash": command.geometry_hash, "run_id": replacement.run_id}

    @app.post("/v1/demo/control")
    def demo_control(command: DemoControl):
        return demo().control(command)

    @app.post("/v1/demo/planning")
    def demo_planning(command: DemoPlan):
        try:
            return demo().compare_planning(command)
        except ValueError as error:
            raise HTTPException(status_code=422, detail=str(error)) from error

    @app.post("/v1/demo/avoidance")
    def demo_avoidance(command: AvoidancePreview):
        return avoidance_preview(command)

    @app.post("/v1/demo/avoidance-simulation")
    def demo_avoidance_simulation(command: AvoidancePreview):
        return simulate_avoidance(command)

    @app.post("/v1/demo/dispatch-comparison")
    def demo_dispatch_comparison(command: DispatchComparison):
        try:
            current = ()
            if command.source == "current":
                session = demo()
                with session.lock:
                    current = tuple(
                        r.model_copy(deep=True) for r in session.service.requests.values()
                    )
            return compare_dispatch(command, current)
        except ValueError as error:
            raise HTTPException(status_code=422, detail=str(error)) from error

    @app.post("/v1/demo/reset")
    def demo_reset(defaults: bool = False):
        """defaults=true: PC client boot reset (policies and shared environment too)."""
        return demo().reset(defaults=defaults)

    @app.post("/v1/demo/scenario")
    def demo_scenario(command: DemoScenario):
        return demo().scenario(command.name)

    @app.post("/v1/demo/requests", response_model=CommandAck, status_code=201)
    def demo_request(command: CreateRequest, request: Request):
        try:
            session = demo()
            with session.lock:
                expected_run = request.headers.get("x-campus-run-id")
                if expected_run and expected_run != session.run_id:
                    raise HTTPException(status_code=409, detail="Server session changed; refresh before requesting")
                return session.submit(command)
        except ValueError as error:
            raise HTTPException(status_code=422, detail=str(error)) from error

    @app.get("/v1/demo/passengers/{owner_id}/requests", response_model=list[RequestView])
    def passenger_requests(owner_id: str):
        session = demo()
        with session.lock:
            return session.service.requests_for_owner(owner_id)

    @app.post("/v1/demo/passengers/requests/{request_id}/cancel", response_model=CommandAck)
    def passenger_cancel(request_id: str, command: PassengerCancellation):
        session = demo()
        with session.lock:
            request = session.service.requests.get(request_id)
            if request is None or request.owner_id != command.owner_id:
                raise HTTPException(status_code=404, detail="request not found")
            try:
                return session.cancel(request_id, command.command_id, command.owner_id)
            except KeyError as error:
                raise HTTPException(status_code=404, detail="request not found") from error
            except ValueError as error:
                raise HTTPException(status_code=409, detail=str(error)) from error

    @app.get("/v1/demo/passengers/requests/{request_id}/early-dropoff")
    def passenger_early_dropoff_preview(request_id: str, owner_id: str):
        session = demo()
        with session.lock:
            request = session.service.requests.get(request_id)
            if request is None or request.owner_id != owner_id:
                raise HTTPException(status_code=404, detail="request not found")
            try:
                return session.preview_early_dropoff(request_id, owner_id)
            except KeyError as error:
                raise HTTPException(status_code=404, detail="request not found") from error
            except ValueError as error:
                raise HTTPException(status_code=409, detail=str(error)) from error

    @app.post("/v1/demo/passengers/requests/{request_id}/early-dropoff", response_model=CommandAck)
    def passenger_early_dropoff(request_id: str, command: PassengerEarlyDropoff):
        session = demo()
        with session.lock:
            request = session.service.requests.get(request_id)
            if request is None or request.owner_id != command.owner_id:
                raise HTTPException(status_code=404, detail="request not found")
            try:
                return session.early_dropoff(request_id, command.command_id, command.owner_id)
            except KeyError as error:
                raise HTTPException(status_code=404, detail="request not found") from error
            except ValueError as error:
                raise HTTPException(status_code=409, detail=str(error)) from error

    @app.post("/v1/demo/requests/{request_id}/cancel", response_model=CommandAck)
    def demo_cancel(request_id: str):
        session = demo()
        try:
            with session.lock:
                return session.cancel(
                    request_id, f"web-cancel-{request_id}", "web-demo"
                )
        except KeyError as error:
            raise HTTPException(status_code=404, detail="request not found") from error
        except ValueError as error:
            raise HTTPException(status_code=409, detail=str(error)) from error

    app.mount("/demo", StaticFiles(directory=Path(__file__).parent / "web", html=True), name="demo")

    @app.get("/health")
    def health() -> dict[str, str]:
        return {"status": "ok", "schema_version": "3"}

    @app.get("/v1/landmarks", response_model=list[Landmark])
    def list_landmarks() -> list[Landmark]:
        return list(app.state.service.landmarks.values())

    @app.get("/v1/debug/virtual-state")
    def virtual_state() -> dict:
        return app.state.service.virtual_state()

    @app.post("/v1/requests", response_model=CommandAck, status_code=status.HTTP_201_CREATED)
    def create_request(command: CreateRequest) -> CommandAck:
        try:
            return app.state.service.create_request(command)
        except ValueError as error:
            raise HTTPException(status_code=422, detail=str(error)) from error

    @app.get("/v1/owners/{owner_id}/requests", response_model=list[RequestView])
    def list_owner_requests(owner_id: str) -> list[RequestView]:
        return app.state.service.requests_for_owner(owner_id)

    @app.post("/v1/requests/{request_id}/cancel", response_model=CommandAck)
    def cancel_request(request_id: str, command_id: str, owner_id: str) -> CommandAck:
        try:
            return app.state.service.cancel_request(request_id, command_id, owner_id)
        except KeyError as error:
            raise HTTPException(status_code=404, detail="request not found") from error
        except ValueError as error:
            raise HTTPException(status_code=409, detail=str(error)) from error

    return app


app = create_app()
