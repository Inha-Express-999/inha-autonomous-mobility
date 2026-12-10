import pytest
from fastapi.testclient import TestClient

from campus_sim.api import create_app
from campus_sim.map_coordinates import MapCoordinates


@pytest.mark.parametrize(
    "arguments,expected", [([], "0.0.0.0"), (["--host", "127.0.0.1"], "127.0.0.1")]
)
def test_pc_owned_server_defaults_to_lan_and_supports_explicit_loopback(
    monkeypatch, arguments, expected
):
    from campus_sim import desktop_server

    configs = []

    class Server:
        def __init__(self, config):
            configs.append(config)

        def run(self):
            pass

    monkeypatch.setenv("CAMPUS_SIM_LISTEN_HOST", "unknown")
    monkeypatch.setattr(desktop_server.sys, "argv", ["desktop-server", *arguments])
    monkeypatch.setattr(desktop_server.uvicorn, "Server", Server)
    desktop_server.main()
    assert configs[0].host == expected


def order(identifier="mobile-one", owner="passenger-one", **changes):
    return dict(
        command_id=identifier,
        owner_id=owner,
        service_type="PASSENGER",
        pickup_landmark_id="library",
        dropoff_landmark_id="hitech",
        **changes,
    )


def test_mobile_client_and_operator_share_requests_and_run_and_isolate_owners():
    # A non-loopback peer uses exactly the same session as the PC operator.
    with TestClient(create_app(), client=("192.168.10.42", 51000)) as mobile:
        run = mobile.get("/v1/desktop/info").json()["run_id"]
        headers = {"X-Campus-Run-Id": run}
        first = mobile.post("/v1/demo/requests", json=order(), headers=headers)
        assert first.status_code == 201
        ack = first.json()
        retry = mobile.post("/v1/demo/requests", json=order(), headers=headers).json()
        assert retry["request"]["id"] == ack["request"]["id"]
        own = mobile.get("/v1/demo/passengers/passenger-one/requests").json()
        assert len(own) == 1 and own[0]["id"] == ack["request"]["id"]
        assert mobile.get("/v1/demo/passengers/passenger-two/requests").json() == []
        state = mobile.get("/v1/demo/state").json()
        assert state["run_id"] == run
        assert [r["id"] for r in state["requests"]] == [ack["request"]["id"]]
        coordinates = MapCoordinates()
        for vehicle in state["vehicles"]:
            expected = coordinates.to_unity(*vehicle["position"])
            assert vehicle["position_unity"] == {"x": expected[0], "y": 0.0, "z": expected[1]}
        cancel = {"owner_id": "passenger-two", "command_id": "cancel-one"}
        endpoint = f"/v1/demo/passengers/requests/{ack['request']['id']}/cancel"
        assert mobile.post(endpoint, json=cancel).status_code == 404
        cancel["owner_id"] = "passenger-one"
        assert mobile.post(endpoint, json=cancel).json()["request"]["status"] == "CANCELLED"
        assert mobile.post(endpoint, json=cancel).json()["request"]["status"] == "CANCELLED"


def test_stale_mobile_command_cannot_enter_restarted_session():
    with TestClient(create_app()) as client:
        run = client.get("/v1/desktop/info").json()["run_id"]
        assert client.post("/v1/demo/reset").status_code == 200
        response = client.post("/v1/demo/requests", json=order(), headers={"X-Campus-Run-Id": run})
        assert response.status_code == 409
        assert client.get("/v1/demo/state").json()["requests"] == []


def test_mobile_service_needs_are_validated_by_same_server():
    with TestClient(create_app()) as client:
        data = order(service_needs={"requires_step_free": False, "wheelchair_slots": 1})
        assert client.post("/v1/demo/requests", json=data).status_code == 422
        assert client.get("/v1/demo/passengers/passenger-one/requests").json() == []


def test_mobile_early_dropoff_preview_and_execution_in_virtual_session():
    wall = [0.0]
    from campus_sim.web_demo import DemoSession

    app = create_app()
    session = DemoSession(wall_clock=lambda: wall[0])
    app.state.demo = session
    with TestClient(app, client=("192.168.10.42", 51000)) as mobile:
        run = mobile.get("/v1/desktop/info").json()["run_id"]
        created = mobile.post(
            "/v1/demo/requests",
            json=order() | {"pickup_landmark_id": "library", "dropoff_landmark_id": "dorm_3"},
            headers={"X-Campus-Run-Id": run},
        )
        assert created.status_code == 201
        req_id = created.json()["request"]["id"]
        trip = session.service.trips[req_id]
        # Before boarding, early dropoff is rejected with 409.
        assert (
            mobile.get(
                f"/v1/demo/passengers/requests/{req_id}/early-dropoff",
                params={"owner_id": "passenger-one"},
            ).status_code
            == 409
        )
        session.clock.paused = False
        session.clock.speed = 1.0
        wall[0] = trip.pickup_at_s + 5.0
        session.advance()
        assert session.service.requests[req_id].status.value == "IN_TRANSIT"
        # Cannot cancel after boarding; must use early dropoff instead.
        assert (
            mobile.post(
                f"/v1/demo/passengers/requests/{req_id}/cancel",
                json={"owner_id": "passenger-one", "command_id": "late-cancel"},
            ).status_code
            == 409
        )
        # Wrong owner cannot preview or execute early dropoff.
        assert (
            mobile.get(
                f"/v1/demo/passengers/requests/{req_id}/early-dropoff",
                params={"owner_id": "passenger-two"},
            ).status_code
            == 404
        )
        preview = mobile.get(
            f"/v1/demo/passengers/requests/{req_id}/early-dropoff",
            params={"owner_id": "passenger-one"},
        )
        assert preview.status_code == 200
        preview_body = preview.json()
        assert preview_body["landmark_id"] != "dorm_3"
        assert not preview_body["unchanged"]

        payload = {"owner_id": "passenger-one", "command_id": "early-1"}
        response = mobile.post(
            f"/v1/demo/passengers/requests/{req_id}/early-dropoff", json=payload
        )
        assert response.status_code == 200
        updated = response.json()["request"]
        assert updated["early_dropoff"] is True
        assert updated["dropoff_landmark_id"] == preview_body["landmark_id"]
        # Idempotent retry with same command_id returns same acknowledgement.
        repeated = mobile.post(
            f"/v1/demo/passengers/requests/{req_id}/early-dropoff", json=payload
        )
        assert repeated.status_code == 200
        assert repeated.json()["request"]["dropoff_landmark_id"] == updated["dropoff_landmark_id"]

        # Advance virtual time to completion and home return.
        wall[0] = session.service.trips[req_id].returns_at_s + 1.0
        state = mobile.get("/v1/demo/state").json()
        final_req = next(r for r in state["requests"] if r["id"] == req_id)
        assert final_req["status"] == "COMPLETED"
        assert final_req["early_dropoff"] is True
