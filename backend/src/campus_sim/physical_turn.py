"""Prepare a low-speed turnaround before an otherwise unavailable lane route."""
from dataclasses import dataclass, replace
import math

from campus_sim.turnaround import TurnController


@dataclass
class PhysicalTurn:
    controller: TurnController
    center: tuple
    heading: float

    def update(self, ego):
        rear=(ego.x+ego.rear_axle_offset_m*math.sin(ego.heading_rad),
              ego.z+ego.rear_axle_offset_m*math.cos(ego.heading_rad))
        dx,dz=rear[0]-self.center[0],rear[1]-self.center[1]
        x=dx*math.cos(self.heading)-dz*math.sin(self.heading)
        z=dx*math.sin(self.heading)+dz*math.cos(self.heading)
        return self.controller.update(x,z,ego.heading_rad-self.heading,ego.speed_mps)


# Arrival poses from pure pursuit are not exactly collinear with the road; the
# turn controller corrects heading on its first arc and every cusp is refitted
# from the measured pose. Tracking/corridor checks remain authoritative.
TURN_HEADING_TOLERANCE_RAD = .2


def _turn_segments(session, half_width):
    """Authored lane-feasible centreline segments (memoised per body width)."""
    cache = session.__dict__.setdefault('_turn_segment_cache', {})
    key = round(half_width, 4)
    if key not in cache:
        profiles = session.lanes.by_edge
        segments = []
        for edge in session.session.service.graph.edges:
            if edge.id not in profiles or not session.lanes.feasible(edge, half_width):
                continue
            points = session._edge_points(edge) if hasattr(session, '_edge_points') else \
                [session.coordinates.to_unity(*p) for p in edge.polyline]
            for a, b in zip(points, points[1:]):
                length = math.dist(a, b)
                if length > .1:
                    segments.append((a, b, ((b[0]-a[0])/length, (b[1]-a[1])/length),
                                     profiles[edge.id]['authored_road_width_m']))
        cache[key] = segments
    return cache[key]


def turn_candidates(session, ego, min_reverse_m=0.):
    """Yield (controller, centre, heading, predicted post-turn ego) for this pose.

    Plans within a collinear authored road strip only. Never extends a road or
    changes the observed pose; the predicted pose is for onward planning only.
    """
    segments = _turn_segments(session, ego.half_width_m)
    rear=(ego.x+ego.rear_axle_offset_m*math.sin(ego.heading_rad),
          ego.z+ego.rear_axle_offset_m*math.cos(ego.heading_rad))
    for a,b,direction,width in segments:
        heading=math.atan2(direction[0],direction[1])
        if abs(math.atan2(math.sin(heading-ego.heading_rad),math.cos(heading-ego.heading_rad)))>TURN_HEADING_TOLERANCE_RAD:
            continue
        right=(direction[1],-direction[0])
        lateral=sum((rear[j]-a[j])*right[j] for j in (0,1))
        # A shared single lane is centred (offset 0); allow a small left offset.
        if not -.1<=lateral<width/2-ego.half_width_m-.2:
            continue
        center=tuple(rear[j]-lateral*right[j] for j in (0,1))
        intervals=[]
        for start,end,d,w in segments:
            # The opposite-direction twin authors the same road strip.
            if w+1e-6<width or abs(sum(d[j]*direction[j] for j in (0,1)))<.9995:
                continue
            if max(abs(sum((p[j]-center[j])*right[j] for j in (0,1))) for p in (start,end))>.05:
                continue
            intervals.append(tuple(sorted(sum((p[j]-center[j])*direction[j] for j in (0,1)) for p in (start,end))))
        merged=[]
        for low,high in sorted(intervals):
            if merged and low<=merged[-1][1]+.01:
                merged[-1]=(merged[-1][0],max(high,merged[-1][1]))
            else:
                merged.append((low,high))
        space=next(((low,high) for low,high in merged if low<0<high),None)
        if space is None:
            continue
        controller=None
        # Prefer steering reserve over an almost full-lock manoeuvre. The larger
        # radius also lengthens the short reverse arc, allowing pose correction.
        # Every option must still pass the full swept-body corridor check.
        # At a dead end (no room ahead) first reverse straight along the lane;
        # the shortest such reverse that admits a checked turn is used.
        # ``min_reverse_m`` backs away from an observed obstacle ahead first.
        reverse_options=tuple(r for r in (0.,)+tuple(float(r) for r in range(1,16) if r < -space[0]-ego.half_length_m)
                              if r >= min_reverse_m)
        reverse_m=0.
        offset=max(0.,lateral)
        for reverse_m in reverse_options:
            for radius_factor in (2., 1.5, 1.35, 1.15):
                try:
                    controller=TurnController(wheelbase_m=ego.wheelbase_m,max_steering_rad=ego.max_steering_rad,
                        lane_offset_m=offset,road_half_width_m=width/2-.05,
                        forward_space_m=space[1],rear_space_m=-space[0],
                        minimum_radius_m=radius_factor*ego.wheelbase_m/math.tan(ego.max_steering_rad),
                        half_width_m=ego.half_width_m,half_length_m=ego.half_length_m,
                        reverse_first_m=reverse_m)
                    break
                except ValueError:
                    pass
            if controller is not None:
                break
        if controller is None:
            continue
        final_rear=tuple(center[j]-offset*right[j]-reverse_m*direction[j] for j in (0,1))
        final_root=tuple(final_rear[j]+ego.rear_axle_offset_m*direction[j] for j in (0,1))
        predicted=ego.model_copy(update=dict(x=final_root[0],z=final_root[1],heading_rad=heading-math.pi,speed_mps=0.))
        yield controller, center, heading, predicted


def prepare_turn(session, vehicle_id, command):
    """Start a checked turn here when it proves an onward route.

    Never extends a road or changes the observed pose. The temporary endpoint
    pose is used only to plan the route after the manoeuvre.
    """
    vehicle=session.vehicles[vehicle_id]
    ego=vehicle.ego
    if ego.schema_version < 4 or command.driving_profile not in {'campus_fast_no_obstacles','campus_lidar'}:
        return False
    from campus_sim.physical_lidar import manoeuvre_blocked
    for controller, center, heading, predicted in turn_candidates(session, ego, getattr(vehicle, 'turn_min_reverse_m', 0.)):
        if manoeuvre_blocked(ego, controller, center, heading):
            continue
        planned=replace(vehicle,ego=predicted,last_command_id=None,turn=None)
        session.vehicles[vehicle_id]=planned
        try:
            session.mission(vehicle_id,command,_allow_turn=False,_preview=True)
        except ValueError:
            continue
        finally:
            session.vehicles[vehicle_id]=vehicle
        # Keep measured localization/owner/watchdog state; adopt only mission data.
        retained={name:getattr(vehicle,name) for name in ('ego','token','tick','received_s','connected')}
        vehicle.__dict__.update(planned.__dict__)
        vehicle.__dict__.update(retained)
        vehicle.turn=PhysicalTurn(controller,center,heading)
        vehicle.status='MANEUVER'
        vehicle.reason='Three-point turn before onward lane route'
        return True
    return False


def _strip_space(segments, center, direction, right, width):
    """Longitudinal free interval of the collinear authored strip through centre."""
    intervals=[]
    for start,end,d,w in segments:
        if w+1e-6<width or abs(sum(d[j]*direction[j] for j in (0,1)))<.9995:
            continue
        if max(abs(sum((p[j]-center[j])*right[j] for j in (0,1))) for p in (start,end))>.05:
            continue
        intervals.append(tuple(sorted(sum((p[j]-center[j])*direction[j] for j in (0,1)) for p in (start,end))))
    merged=[]
    for low,high in sorted(intervals):
        if merged and low<=merged[-1][1]+.01:
            merged[-1]=(merged[-1][0],max(high,merged[-1][1]))
        else:
            merged.append((low,high))
    return next(((low,high) for low,high in merged if low<0<high),None)


def prepare_realign(session, vehicle_id, command):
    """Recover from an arbitrary stopped pose on an authored road strip.

    Plans alternating full-curvature arcs (``n_point_arcs``) inside the strip
    until the body is aligned with either road direction, then proves an
    onward route from the predicted end pose. Never moves the measured pose.
    """
    from types import SimpleNamespace
    from campus_sim.physical_lidar import manoeuvre_blocked
    from campus_sim.turnaround import n_point_arcs
    vehicle=session.vehicles[vehicle_id]
    ego=vehicle.ego
    if ego.schema_version < 4 or command.driving_profile not in {'campus_fast_no_obstacles','campus_lidar'}:
        return False
    segments=_turn_segments(session, ego.half_width_m)
    rear=(ego.x+ego.rear_axle_offset_m*math.sin(ego.heading_rad),
          ego.z+ego.rear_axle_offset_m*math.cos(ego.heading_rad))
    capability=ego.wheelbase_m/math.tan(ego.max_steering_rad)
    options=[]
    for a,b,direction,width in segments:
        right=(direction[1],-direction[0])
        lateral=sum((rear[j]-a[j])*right[j] for j in (0,1))
        along=sum((rear[j]-a[j])*direction[j] for j in (0,1))
        # Stops sit at clipped road ends, so the body may overhang the polyline.
        if abs(lateral)>width/2-.1 or not -3.<=along<=math.dist(a,b)+3.:
            continue
        options.append((abs(lateral),a,b,direction,right,width,lateral,along))
    for _,a,b,direction,right,width,lateral,along in sorted(options,key=lambda o:o[0]):
        heading=math.atan2(direction[0],direction[1])
        clamped=min(max(along,.05),math.dist(a,b)-.05)
        start_z=along-clamped
        center=tuple(a[j]+clamped*direction[j] for j in (0,1))
        space=_strip_space(segments,center,direction,right,width)
        if space is None:
            continue
        local=math.atan2(math.sin(ego.heading_rad-heading),math.cos(ego.heading_rad-heading))
        if min(abs(local), math.pi-abs(local)) < TURN_HEADING_TOLERANCE_RAD:
            continue  # Already aligned with this road; turnarounds are prepare_turn's job.
        feasible=[]
        for target in sorted((0.,math.pi,-math.pi),key=lambda h:abs(math.atan2(math.sin(h-local),math.cos(h-local)))):
            for factor,first in ((1.35,-1),(1.35,1),(1.15,-1),(1.15,1)):
                geometry=dict(road_half_width_m=width/2-.05,forward_space_m=space[1],rear_space_m=-space[0],
                              minimum_radius_m=capability*factor,half_width_m=ego.half_width_m,half_length_m=ego.half_length_m)
                try:
                    arcs=n_point_arcs(x=lateral,z=start_z,heading=local,target_heading=target,first_direction=first,**geometry)
                except ValueError:
                    continue
                if not arcs:
                    continue
                if manoeuvre_blocked(ego, SimpleNamespace(arcs=arcs), center, heading):
                    continue
                end=arcs[-1][-1]
                world_heading=heading+end.heading_rad
                end_rear=tuple(center[j]+end.x*right[j]+end.z*direction[j] for j in (0,1))
                root=(end_rear[0]-ego.rear_axle_offset_m*math.sin(world_heading),
                      end_rear[1]-ego.rear_axle_offset_m*math.cos(world_heading))
                predicted=ego.model_copy(update=dict(x=root[0],z=root[1],heading_rad=world_heading,speed_mps=0.))
                planned=replace(vehicle,ego=predicted,last_command_id=None,turn=None)
                session.vehicles[vehicle_id]=planned
                try:
                    session.mission(vehicle_id,command,_allow_turn=False,_preview=True)
                except ValueError:
                    continue
                finally:
                    session.vehicles[vehicle_id]=vehicle
                length=sum(math.hypot(b.x-a.x,b.z-a.z) for arc in arcs for a,b in zip(arc,arc[1:]))
                # Prefer an end heading that needs no further turnaround.
                feasible.append(((planned.pending_command is not None, length), planned, arcs, geometry))
                break
        if feasible:
            _, planned, arcs, geometry = min(feasible, key=lambda item: item[0])
            retained={name:getattr(vehicle,name) for name in ('ego','token','tick','received_s','connected')}
            vehicle.__dict__.update(planned.__dict__)
            vehicle.__dict__.update(retained)
            vehicle.turn=PhysicalTurn(TurnController.from_arcs(arcs,wheelbase_m=ego.wheelbase_m,
                max_steering_rad=ego.max_steering_rad,**geometry),center,heading)
            vehicle.status='MANEUVER'
            vehicle.reason='Realignment manoeuvre before onward lane route'
            return True
    return False


def prepare_reverse_out(session, vehicle_id, command, *, yield_m=None):
    """Reverse along the recently driven trail until an onward route exists.

    With ``yield_m`` the reverse is a fixed back-off (giving way to another
    vehicle); no onward plan is required and the current mission data is kept.

    The trail is the measured path the body just drove forward, so it is
    known drivable; LiDAR keeps checking the rear sweep while reversing. Tries
    the shortest reverse (4 m steps, up to the recorded trail) whose end pose
    proves an onward route. Never moves the measured pose.
    """
    vehicle = session.vehicles[vehicle_id]
    ego = vehicle.ego
    trail = [p for p in vehicle.trail if math.dist(p[:2], (ego.x, ego.z)) > .05]
    if yield_m is not None and sum(math.dist(a[:2], b[:2]) for a, b in zip(trail, trail[1:])) < yield_m:
        # No recorded path long enough (e.g. just started): back straight out
        # along the body axis; the LiDAR rear sweep still authorises it.
        trail = [(ego.x - k * .25 * math.sin(ego.heading_rad), ego.z - k * .25 * math.cos(ego.heading_rad), ego.heading_rad)
                 for k in range(int(yield_m / .25) + 1, 0, -1)]
    if ego.schema_version < 4 or len(trail) < 8:
        return False
    # Path from the current pose backwards (root positions, forward headings).
    path = [(ego.x, ego.z, ego.heading_rad)] + list(reversed(trail))
    walked = [0.]
    for a, b in zip(path, path[1:]):
        walked.append(walked[-1] + math.dist(a[:2], b[:2]))
    center = (ego.x + ego.rear_axle_offset_m*math.sin(ego.heading_rad),
              ego.z + ego.rear_axle_offset_m*math.cos(ego.heading_rad))
    heading0 = ego.heading_rad

    def local(point):
        # Rear-axle pose of a root pose, in the (centre, heading0) frame.
        rx = point[0] + ego.rear_axle_offset_m*math.sin(point[2])
        rz = point[1] + ego.rear_axle_offset_m*math.cos(point[2])
        dx, dz = rx - center[0], rz - center[1]
        return (dx*math.cos(heading0) - dz*math.sin(heading0), dx*math.sin(heading0) + dz*math.cos(heading0),
                math.atan2(math.sin(point[2]-heading0), math.cos(point[2]-heading0)))
    from campus_sim.turnaround import TurnSample
    distances = [d for d in (4, 8, 16, 32, 60) if d <= walked[-1]] + ([walked[-1]] if 3 <= walked[-1] < 60 else [])
    if yield_m is not None:
        distances = [min(yield_m, walked[-1])] if walked[-1] >= 1.5 else []
    for distance in distances:
        samples, s_at = [], 0.
        index = 0
        while s_at <= distance:
            while index + 1 < len(path) and walked[index + 1] < s_at:
                index += 1
            if index + 1 >= len(path):
                break
            a, b = path[index], path[index + 1]
            span = walked[index + 1] - walked[index]
            ratio = 0. if span <= 0 else (s_at - walked[index]) / span
            heading = a[2] + math.atan2(math.sin(b[2]-a[2]), math.cos(b[2]-a[2])) * ratio
            x, z, h = local((a[0] + ratio*(b[0]-a[0]), a[1] + ratio*(b[1]-a[1]), heading))
            samples.append(TurnSample(x, z, h, -1, 0.))
            s_at += .05
        if len(samples) < 20 if yield_m is None else len(samples) < 10:
            continue
        # Curvature by finite differences of heading along the reversed path.
        samples = [TurnSample(q.x, q.z, q.heading_rad, -1,
                              (samples[min(i+1, len(samples)-1)].heading_rad - samples[max(i-1, 0)].heading_rad) / .1)
                   for i, q in enumerate(samples)]
        from types import SimpleNamespace
        from campus_sim.physical_lidar import manoeuvre_blocked
        if manoeuvre_blocked(ego, SimpleNamespace(arcs=[samples]), center, heading0):
            continue
        last = samples[-1]
        world_heading = heading0 + last.heading_rad
        rear = (center[0] + last.x*math.cos(heading0) + last.z*math.sin(heading0),
                center[1] - last.x*math.sin(heading0) + last.z*math.cos(heading0))
        root = (rear[0] - ego.rear_axle_offset_m*math.sin(world_heading),
                rear[1] - ego.rear_axle_offset_m*math.cos(world_heading))
        predicted = ego.model_copy(update=dict(x=root[0], z=root[1], heading_rad=world_heading, speed_mps=0.))
        if yield_m is None:
            planned = replace(vehicle, ego=predicted, last_command_id=None, turn=None)
            session.vehicles[vehicle_id] = planned
            try:
                session.mission(vehicle_id, command, _preview=True)
            except ValueError:
                continue
            finally:
                session.vehicles[vehicle_id] = vehicle
            # The onward plan may itself start with a turnaround (e.g. after
            # backing into a wider strip); it is re-planned from the measured pose
            # when the reversal completes.
            retained = {name: getattr(vehicle, name) for name in ('ego', 'token', 'tick', 'received_s', 'connected', 'trail')}
            vehicle.__dict__.update(planned.__dict__)
            vehicle.__dict__.update(retained)
        # The trail itself bounds the motion; corridor and n-point re-plans do
        # not apply to a curved path, so tracking error fails it instead.
        controller = TurnController.from_arcs([samples], wheelbase_m=ego.wheelbase_m, max_steering_rad=ego.max_steering_rad,
                                              road_half_width_m=1e3, forward_space_m=1e3, rear_space_m=1e3,
                                              half_width_m=ego.half_width_m, half_length_m=ego.half_length_m)
        controller.reroutes = 99
        controller.reason = 'Reversing along the driven path'
        vehicle.turn = PhysicalTurn(controller, center, heading0)
        vehicle.status = 'MANEUVER'
        vehicle.reason = 'Reversing out along the driven path before onward route'
        return True
    return False


def uturn_spot(session, ego, edge):
    """Distance before the end of ``edge`` (right lane) where a checked turn fits.

    Lets route search add a turnaround the plain lane graph lacks (dead ends,
    junction connectors too short to build). The probe pose is hypothetical;
    execution re-plans the turn from the measured arrival pose.
    """
    cache = session.__dict__.setdefault('_uturn_cache', {})
    key = (edge.id, round(ego.half_width_m, 4), round(ego.half_length_m, 4),
           round(ego.wheelbase_m, 4), round(ego.max_steering_rad, 4), round(ego.rear_axle_offset_m, 4))
    if key in cache:
        return cache[key]
    cache[key] = None
    profile = session.lanes.by_edge.get(edge.id)
    if profile is None or not session.lanes.feasible(edge, ego.half_width_m):
        return None
    points = session._edge_points(edge)
    a, b = points[-2], points[-1]
    length = math.dist(a, b)
    direction = ((b[0]-a[0])/length, (b[1]-a[1])/length) if length > 0 else None
    if direction is None:
        return None
    right = (direction[1], -direction[0])
    offset = profile['right_offset_m']
    for back in (1., 3., 6.):
        if back > length - .5:
            break
        rear = tuple(b[j] - back*direction[j] + offset*right[j] for j in (0, 1))
        root = tuple(rear[j] - ego.rear_axle_offset_m*direction[j] for j in (0, 1))
        probe = ego.model_copy(update=dict(x=root[0], z=root[1], speed_mps=0.,
                                           heading_rad=math.atan2(direction[0], direction[1])))
        if next(turn_candidates(session, probe), None) is not None:
            cache[key] = back
            return back
    return None


def prefer_shorter_turn(session, vehicle_id, command):
    """Compare a feasible turn against the forward mission without moving ego.

    Use cruise-time distance and explicitly pay for low-speed manoeuvring plus
    six seconds for stops/acceleration. This is a selection cost, not an ETA.
    """
    vehicle = session.vehicles[vehicle_id]
    if vehicle.ego.schema_version < 4 or command.driving_profile not in {'campus_fast_no_obstacles','campus_lidar'}:
        return False
    candidate = replace(vehicle, last_command_id=None, turn=None)
    session.vehicles[vehicle_id] = candidate
    try:
        if not prepare_turn(session, vehicle_id, command):
            return False
    finally:
        session.vehicles[vehicle_id] = vehicle
    if candidate.pending_command is not None:
        return False  # Onward route needs a further turnaround; keep forward route.
    distance = lambda points: sum(math.dist(a,b) for a,b in zip(points,points[1:]))
    turn_distance = sum(sum(math.hypot(b.x-a.x,b.z-a.z) for a,b in zip(arc,arc[1:]))
                        for arc in candidate.turn.controller.arcs)
    cruise = command.cruise_speed_kmh / 3.6
    # Crowd prior slowdown and AVOID pass-through penalty keep the comparison
    # consistent with the route search (zero when no crowd decision applies).
    crowd = lambda v: sum((v.route_crowd or {}).get(k, 0.) for k in ("delay_s", "penalty_s"))
    forward_cost = distance(vehicle.route_unity) / cruise + crowd(vehicle)
    turn_cost = distance(candidate.route_unity) / cruise + turn_distance / .55 + 6. + crowd(candidate)
    if turn_cost + 1. >= forward_cost:
        return False
    vehicle.__dict__.update(candidate.__dict__)
    vehicle.reason = 'Shorter lane route including low-speed turnaround cost'
    return True
