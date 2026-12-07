"""Short, sensor-confirmed three-vehicle standoff coordination."""

from dataclasses import dataclass, field
from math import cos, dist, sin


def position(ego):
    return ego.x, ego.z


def matching_peer(points, peers):
    """Associate braking returns to a uniquely observed, self-localized footprint."""
    matches = set()
    for identifier, peer, _ in peers:
        ego = peer.ego
        c, s = cos(ego.heading_rad), sin(ego.heading_rad)
        front = (
            ego.body_front_m
            if ego.body_front_m is not None
            else ego.half_length_m + ego.rear_axle_offset_m
        )
        rear = (
            ego.body_rear_m
            if ego.body_rear_m is not None
            else ego.half_length_m - ego.rear_axle_offset_m
        )
        for x, z in points:
            x, z = x - ego.x, z - ego.z
            if (
                abs(x * c - z * s) <= ego.half_width_m + 0.25
                and -rear - 0.25 <= x * s + z * c <= front + 0.25
            ):
                matches.add(identifier)
                break
    return next(iter(matches)) if len(matches) == 1 else None


def detected_cycle(drive, identifier, now):
    """One directed blocking ring with three distinct stopped owners."""
    members = []
    current = identifier
    for _ in range(3):
        vehicle = drive.vehicles.get(current)
        if (
            current in members
            or not vehicle
            or not vehicle.connected
            or vehicle.ego is None
            or now - vehicle.received_s > drive.stale_s
            or vehicle.standoff_since is None
            or vehicle.active_command is None
            or vehicle.yield_to is not None
        ):
            return None
        members.append(current)
        current = vehicle.blocked_by
    return members if current == identifier else None


@dataclass
class FleetCycle:
    order: tuple[str, ...]
    origins: dict[str, tuple[float, float]]
    retreat_started: set[str] = field(default_factory=set)
    retreated: set[str] = field(default_factory=set)
    next_attempt: dict[str, float] = field(default_factory=dict)
    index: int = 0
    planned: bool = False

    # Existing product stopping and swept-volume checks remain in charge of motion.
    retreat_m = 3.8
    clearance_m = 17.0

    @classmethod
    def start(cls, drive, members):
        order = tuple(sorted(sorted(members), key=drive._priority, reverse=True))
        return cls(order, {key: position(drive.vehicles[key].ego) for key in order})

    def step(self, drive, identifier, ego, response, now):
        """Return 'hold' for a final response or 'owned' to run normal safety recovery."""
        if identifier not in self.order[self.index :]:
            return "owned" if identifier in self.order else None
        vehicle = drive.vehicles[identifier]

        def hold(reason):
            vehicle.stationary_since = None
            vehicle.status = "YIELDING"
            vehicle.reason = "Fleet cycle: " + reason
            response.update(
                target_speed_kmh=0.0,
                steering_angle_rad=0.0,
                emergency_stop=True,
                status=vehicle.status,
                reason=vehicle.reason,
            )
            return "hold"

        pending = (drive.vehicles[key] for key in self.order[self.index :])
        if any(
            not peer.connected or peer.ego is None or now - peer.received_s > drive.stale_s
            for peer in pending
        ):
            return hold("waiting for fresh fleet localization")
        if len(self.retreated) < len(self.order) - 1:
            if identifier == self.order[0]:
                if (
                    len(self.retreat_started) == 2
                    and dist(position(ego), self.origins[identifier]) < 0.82
                ):
                    return "hold"  # Forward motion, if clear, uses the original LiDAR response.
                return hold("waiting for the other vehicles to retreat")
            return self._retreat(drive, identifier, vehicle, ego, now, hold)

        if identifier != self.order[self.index]:
            return hold(f"waiting for {self.order[self.index]} to clear the junction")
        if not self.planned:
            if abs(ego.speed_mps) >= 0.05 or now < self.next_attempt.get(identifier, 0.0):
                return hold("waiting before planning the original destination")
            self.next_attempt[identifier] = now + 2.0
            vehicle.yield_to = None
            if vehicle.active_command is None:
                return hold("mission unavailable for replanning")
            failure = drive._recover(identifier, after_turn=True)
            if failure:
                return hold("no safe onward route; " + failure)
            self.planned = True
            return hold("onward route planned to the original destination")

        center = tuple(
            sum(point[axis] for point in self.origins.values()) / len(self.origins)
            for axis in (0, 1)
        )
        separation = dist(position(ego), center)
        cleared = (
            vehicle.status == "DRIVING"
            and ego.speed_mps > 0.55
            and vehicle.lane_ids
            and separation >= self.clearance_m
        )
        if cleared or vehicle.status == "ARRIVED" and separation >= drive.standoff_radius_m:
            self.index += 1
            self.planned = False
            if self.index == len(self.order):
                drive.fleet_cycle = None
        return "owned"

    def _retreat(self, drive, identifier, vehicle, ego, now, hold):
        from campus_sim.physical_turn import prepare_reverse_out

        if identifier in self.retreated:
            return hold("retreated; waiting for passage")
        displacement = dist(position(ego), self.origins[identifier])
        if identifier in self.retreat_started:
            if displacement >= self.retreat_m - 0.35 or (
                vehicle.turn is None and displacement >= self.retreat_m - 0.65
            ):
                vehicle.turn = None
                vehicle.yield_to = None
                self.retreated.add(identifier)
                return hold("retreated; waiting for passage")
            if vehicle.turn is not None:
                if (
                    vehicle.turn_hold_since is None
                    or now - vehicle.turn_hold_since < drive.blocked_reroute_s
                ):
                    return "hold"  # The active reverse retains its own live LiDAR sweep check.
                vehicle.turn = None
                self.next_attempt[identifier] = now + 2.0
        if abs(ego.speed_mps) >= 0.05 or now < self.next_attempt.get(identifier, 0.0):
            return hold("waiting for safe retreat")
        self.next_attempt[identifier] = now + 2.0
        frame = ego.lidar
        if (
            vehicle.active_command is None
            or frame is None
            or not frame.valid
            or frame.tick != ego.tick
            or not frame.observation_complete
            or not ego.sensor_valid
            or ego.sensor_age_s > 0.2
        ):
            return hold("waiting for a valid retreat scan")
        if not prepare_reverse_out(
            drive,
            identifier,
            vehicle.active_command,
            yield_m=max(1.5, self.retreat_m - displacement),
        ):
            return hold("rear sweep blocked; remaining stopped")
        self.retreat_started.add(identifier)
        vehicle.yield_to = self.order[0]  # Suppress normal turn-finished replanning until handoff.
        return hold("safe reverse planned")
