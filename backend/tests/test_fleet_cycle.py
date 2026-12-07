import math

import pytest

from campus_sim import stall_sim as sim
from campus_sim.fleet_cycle import FleetCycle, detected_cycle, matching_peer
from campus_sim.unity_drive import AutoMission
from campus_sim.web_demo import DemoSession


@pytest.fixture
def junction():
    session = DemoSession()
    clock = sim.Clock()
    drive = session.physical
    drive.clock = clock
    ids = ("V01", "V02", "V03")
    points = [(54.49, -38.01), (57.90, -36.78), (55.12, -34.41)]
    bodies = {}
    for i, key in enumerate(ids):
        x, z = points[i]
        target_x, target_z = points[(i + 1) % 3]
        heading = math.atan2(target_x - x, target_z - z)
        bodies[key] = sim.KinematicVehicle(x, z, heading)
    sim.BODIES[:] = bodies.values()
    tokens = {key: drive.connect(key) for key in ids}
    for key, landmark in zip(ids, ("main_building", "hitech", "anniversary_60"), strict=True):
        v = drive.vehicles[key]
        body = bodies[key]
        v.route_unity = [
            (body.x + math.sin(body.heading) * d, body.z + math.cos(body.heading) * d)
            for d in (-12, 0, 12, 17)
        ]
        v.progress_m = 12.0
        v.lane_width_m = 3.2
        v.status = "DRIVING"
        v.driving_profile = "campus_lidar"
        v.cruise_speed_mps = 1.1
        v.active_command = AutoMission(
            run_id=session.run_id,
            command_id=key,
            driving_profile="campus_lidar",
            stop_id=session.service.landmarks[landmark].stop_ids[0],
            cruise_speed_kmh=8.0,
        )
    session.clock.paused = False
    try:
        yield session, drive, clock, bodies, tokens
    finally:
        sim.BODIES.clear()


def test_sensor_confirmed_cycle_replans_and_releases_each_original_mission(junction):
    session, drive, clock, bodies, tokens = junction
    order = None
    cleared = []
    initial_goals = {key: v.active_command.stop_id for key, v in drive.vehicles.items()}
    for tick in range(1, 1050):
        clock.t += 0.1
        responses = {
            key: drive.observation(key, tokens[key], sim.observation(session, body, tick))
            for key, body in bodies.items()
        }
        cycle = drive.fleet_cycle
        if cycle:
            order = cycle.order
            cleared = list(cycle.order[: cycle.index])
            if len(cycle.retreated) == 2:
                for waiting in cycle.order[cycle.index + 1 :]:
                    assert responses[waiting]["target_speed_kmh"] == 0.0
        if order and cycle is None:
            cleared = list(order)
            break
        for key, response in responses.items():
            bodies[key].step(response, 0.1)
    assert order == ("V01", "V02", "V03")
    assert cleared == list(order)
    for key, vehicle in drive.vehicles.items():
        assert vehicle.active_command.stop_id == initial_goals[key]
        assert vehicle.lane_ids


def test_unobserved_or_ambiguous_peers_cannot_supply_a_cycle_edge(junction):
    session, drive, _, bodies, _ = junction
    blocker = drive.vehicles["V02"]
    blocker.ego = sim.observation(session, bodies["V02"], 1)
    peer = ("V02", blocker, 3.65)
    point = (blocker.ego.x, blocker.ego.z)
    assert matching_peer([], [peer]) is None
    assert matching_peer([point], [peer]) == "V02"
    assert matching_peer([point], [peer, ("V03", blocker, 3.65)]) is None


def test_stale_peer_and_open_wait_chain_do_not_acquire_cycle(junction):
    session, drive, clock, bodies, _ = junction
    clock.t = 5.0
    for i, (key, body) in enumerate(bodies.items()):
        vehicle = drive.vehicles[key]
        vehicle.ego = sim.observation(session, body, 1)
        vehicle.received_s = clock()
        vehicle.standoff_since = 3.0
        vehicle.blocked_by = tuple(bodies)[(i + 1) % 3]
    assert detected_cycle(drive, "V01", clock()) == list(bodies)
    drive.vehicles["V03"].received_s -= 0.5
    assert detected_cycle(drive, "V01", clock()) is None
    drive.vehicles["V03"].received_s = clock()
    drive.vehicles["V03"].blocked_by = None
    assert detected_cycle(drive, "V01", clock()) is None


def test_cycle_holds_on_reconnect_without_localization(junction):
    session, drive, clock, bodies, _ = junction
    for key, body in bodies.items():
        drive.vehicles[key].ego = sim.observation(session, body, 1)
    cycle = FleetCycle.start(drive, list(bodies))
    drive.vehicles["V03"].ego = None
    response = {"target_speed_kmh": 3.0, "emergency_stop": False}
    assert cycle.step(drive, "V01", drive.vehicles["V01"].ego, response, clock()) == "hold"
    assert response["target_speed_kmh"] == 0.0
    assert response["emergency_stop"]
    assert not cycle.retreat_started
