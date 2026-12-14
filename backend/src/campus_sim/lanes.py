"""Right-hand simulation lane geometry from pinned Unity-authored road widths.

Widths describe authored meshes, not surveyed usable road widths or permission.
The original road graph/OSM source assets are preserved.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import math
from pathlib import Path


def digest(value):
    return hashlib.sha256(json.dumps(value, sort_keys=True, separators=(",", ":"),
                                     ensure_ascii=False, allow_nan=False).encode()).hexdigest()


def build_profiles(graph, geometry_hash, root):
    widths, sources = {}, {}
    files = ["Assets/InhaCampus/Source/campus.json",
             "Assets/CampusSim/Data/road_connections_scoped.json",
             "Assets/CampusSim/Data/road_connections_restored.json"]
    for name in files:
        path = Path(root) / name
        text = path.read_text(encoding="utf-8")
        sources[name] = hashlib.sha256(text.encode()).hexdigest()
        document = json.loads(text)
        for road in document.get("features", document.get("roads", [])):
            if "features" in document and road.get("kind") != "road":
                continue
            if road.get("pedestrian") or road.get("subtype") in {"footway", "path", "steps", "pedestrian"}:
                continue
            width = road.get("width")
            if not isinstance(width, (int, float)) or not math.isfinite(width) or width <= 0:
                continue
            way = str(road.get("osmId", road["id"].split("_")[0])).removeprefix("way/")
            widths.setdefault(way, []).append((width, name))
    # Fallback only: the scene restored asphalt for some graph ways from the
    # stored OSM extension export (Docs/ROAD_CONNECTION_REPAIR.md). Its widths
    # are synthetic visual assumptions and never override the sources above.
    name = "Assets/CampusSim/Data/road_extensions.json"
    path = Path(root) / name
    graph_ways = {e.key.split(":")[0] for e in graph.edges}
    primary_ways = set(widths)
    if path.exists():
        text = path.read_text(encoding="utf-8")
        added = False
        for road in json.loads(text).get("roads", []):
            way = str(road.get("osmId", road["id"].split("_")[0])).removeprefix("way/")
            width = road.get("width")
            if (way in primary_ways or way not in graph_ways or road.get("pedestrian") or
                    not isinstance(width, (int, float)) or not math.isfinite(width) or width <= 0):
                continue
            widths.setdefault(way, []).append((width, name))
            added = True
        if added:
            sources[name] = hashlib.sha256(text.encode()).hexdigest()
    pairs = {(e.u, e.v, e.key.split(":")[0]) for e in graph.edges}
    profiles = []
    for edge in sorted(graph.edges, key=lambda e: e.id):
        way = edge.key.split(":")[0]
        if way not in widths or edge.stairs or not edge.vehicle_allowed:
            continue
        width, source = min(widths[way])
        bidirectional = (edge.v, edge.u, way) in pairs
        two_lanes = bidirectional and width >= 5.5
        profiles.append(dict(edge=list(edge.id), lane_id="|".join(edge.id) + ("|right" if two_lanes else "|shared"),
                             authored_road_width_m=width, lane_width_m=width / 2 if two_lanes else width,
                             right_offset_m=width / 4 if two_lanes else 0.,
                             mode="right_hand_two_way" if two_lanes else "shared_single" if bidirectional else "one_way_single",
                             width_source=source, verification="synthetic_authored_width_not_surveyed"))
    payload = dict(schema_version=1, geometry_hash=geometry_hash, sources=sources,
                   traffic_side="right", operationally_verified=False, profiles=profiles)
    return dict(payload, profile_hash=digest(payload))


class LaneProfiles:
    def __init__(self, document, geometry_hash):
        payload = {k: v for k, v in document.items() if k != "profile_hash"}
        if (document.get("schema_version") != 1 or document.get("geometry_hash") != geometry_hash or
                document.get("operationally_verified") is not False or document.get("profile_hash") != digest(payload)):
            raise ValueError("Lane profile version/map/hash mismatch")
        self.hash = document["profile_hash"]
        self.by_edge = {tuple(p["edge"]): p for p in document["profiles"]}

    def feasible(self, edge, half_width):
        profile = self.by_edge.get(edge.id)
        return profile is not None and profile["lane_width_m"] > 2 * (half_width + .2)


def unit(a, b):
    length = math.dist(a, b)
    if length < .001:
        raise ValueError("Degenerate lane segment")
    return ((b[0] - a[0]) / length, (b[1] - a[1]) / length)


def shift(point, direction, offset):
    return (point[0] + direction[1] * offset, point[1] - direction[0] * offset)


def reverse_twin(graph, edge):
    """The opposite-direction edge of the same road way, if the graph has one."""
    base = edge.key[:-1] if edge.key[-1:] in {"f", "r"} else None
    return next((e for e in graph._outgoing[edge.v]
                 if e.v == edge.u and base is not None and e.key[:-1] == base), None)


def is_uturn(previous, following):
    return following.u == previous.v and following.v == previous.u and following.key[:-1] == previous.key[:-1]


def directed_lane_route(graph, costs, incoming, goal, profiles, coordinates, minimum_radius,
                        algorithm="astar", uturn=None, uturn_cost_s=30., points_of=None,
                        excluded=frozenset()):
    """A* or Dijkstra over directed edges; a node alone loses turn feasibility.

    Returns following edges (excluding incoming), or None. The same geometric
    connector validation used for execution rejects unavailable turns during search.
    ``uturn(edge)`` (optional) admits a checked turnaround near the end of
    ``edge`` onto its reverse twin, paying ``uturn_cost_s``; callers execute it
    as a stop + three-point turn, never as a lane connector.
    ``excluded`` edges are not entered (crowd AVOID detour attempt; incoming stays).
    """
    from heapq import heappop, heappush
    from campus_sim.planning import AStarPlanner

    if algorithm not in {"astar", "dijkstra"}:
        raise ValueError("Unknown lane route algorithm")
    scale = AStarPlanner().heuristic_scale(graph, costs) if algorithm == "astar" else 0.
    by_id = {edge.id: edge for edge in graph.edges}
    points_of = points_of or (lambda edge: [coordinates.to_unity(*point) for point in edge.polyline])
    parts = {edge.id: (points_of(edge), profiles.by_edge[edge.id]["right_offset_m"]) for edge in graph.edges}
    best, parent = {incoming.id: 0.0}, {}
    heap = [(math.dist(graph.nodes[incoming.v], graph.nodes[goal]) * scale, 0.0, incoming.id)]
    while heap:
        _, cost, identifier = heappop(heap)
        if cost != best[identifier]:
            continue
        edge = by_id[identifier]
        if edge.v == goal:
            result = []
            while identifier != incoming.id:
                result.append(by_id[identifier])
                identifier = parent[identifier]
            return list(reversed(result))
        for following in graph._outgoing[edge.v]:
            if not following.vehicle_allowed or following.stairs or following.id in excluded:
                continue
            extra = 0.
            if uturn is not None and is_uturn(edge, following):
                if not uturn(edge):
                    continue
                extra = uturn_cost_s
            else:
                try:
                    lane_path([parts[edge.id], parts[following.id]], minimum_radius)
                except ValueError:
                    continue
            candidate = cost + costs.costs_s[following.id] + extra
            if candidate < best.get(following.id, math.inf):
                best[following.id] = candidate
                parent[following.id] = identifier
                heuristic = math.dist(graph.nodes[following.v], graph.nodes[goal]) * scale
                heappush(heap, (candidate + heuristic, candidate, following.id))
    return None


def lane_path(parts, minimum_radius):
    """Offset each directed road and smoothly connect lanes inside junctions.

    parts: (centreline Unity-XZ points, right-offset metres). Unsupported short
    corners/U-turns are rejected instead of joining lanes with a sharp chord.
    """
    segments = []
    owners = []  # Index of the part each (merged) segment starts in.
    inner = []  # Vertices absorbed into each merged segment.

    def off_chord(points, start, end):
        length = math.dist(start, end)
        return max(abs((end[0] - start[0]) * (start[1] - q[1]) - (start[0] - q[0]) * (end[1] - start[1])) / length
                   for q in points) if length > 0 else math.inf
    for index, (points, offset) in enumerate(parts):
        for a, b in zip(points, points[1:]):
            if math.dist(a, b) < .01:
                continue
            direction = unit(a, b)
            if segments and math.dist(segments[-1][1], a) < .02 and abs(segments[-1][2] - offset) < .01:
                previous = unit(segments[-1][0], segments[-1][1])
                # Merge only a vertex that really lies on the chord: comparing
                # directions alone lets a gently curving road collapse into one
                # long chord metres off the road (seen: 3.6 m over 445 m).
                if (sum(previous[j] * direction[j] for j in (0, 1)) > .9995 and
                        off_chord([*inner[-1], a], segments[-1][0], b) <= .05):
                    segments[-1] = (segments[-1][0], b, offset)
                    inner[-1].append(a)
                    continue
            segments.append((a, b, offset))
            owners.append(index)
            inner.append([])
    if not segments:
        raise ValueError("No lane geometry")
    starts = [shift(a, unit(a, b), offset) for a, b, offset in segments]
    ends = [shift(b, unit(a, b), offset) for a, b, offset in segments]
    curves = {}
    # Junction connectors: preferred trim, and the tightest trim whose lane
    # curve radius stays within steering capability. A connector may use the
    # whole adjacent segment when that segment's other end is a collinear
    # vertex inside the same road part; otherwise it gets half, as before. The
    # rule never depends on neighbouring parts, so a pair accepted during route
    # search is still accepted when the full route is built.
    junctions = []
    for i in range(len(segments) - 1):
        a, b, offset1 = segments[i]
        c, d, offset2 = segments[i + 1]
        if math.dist(b, c) > .1:
            raise ValueError("Disconnected lane graph")
        incoming, outgoing = unit(a, b), unit(c, d)
        turn = math.atan2(incoming[0] * outgoing[1] - incoming[1] * outgoing[0],
                          sum(incoming[j] * outgoing[j] for j in (0, 1)))
        if abs(turn) > math.radians(135):
            raise ValueError("U-turn lane connector requires a dedicated manoeuvre")
        if abs(turn) < .035 and abs(offset1 - offset2) < .01:
            junctions.append(None)
            continue
        if abs(turn) < .035:
            junctions.append(dict(turn=turn, preferred=4., minimum=4., offset=0.))
            continue
        offset = (offset1 + offset2) / 2
        signed = offset if turn < 0 else -offset
        preferred_radius = max(3., minimum_radius * 1.25, max(offset1, offset2) + 1)
        lane_floor = minimum_radius * 1.05  # Simulation tuning margin on capability.
        turn_preferred = (preferred_radius + signed) * math.tan(abs(turn) / 2)
        offset_delta = abs(offset1 - offset2)
        shift_preferred = (math.sqrt(3. * offset_delta * preferred_radius)
                           if offset_delta >= .01 and abs(turn) < math.radians(45) else 0.)
        junctions.append(dict(turn=turn, offset=signed,
                              preferred=max(turn_preferred, shift_preferred),
                              minimum=min(lane_floor, preferred_radius + signed) * math.tan(abs(turn) / 2),
                              shift_dominated=shift_preferred > turn_preferred))

    def free_end(junction_index):
        # Interior collinear vertex: no connector there in any route.
        return (0 <= junction_index < len(junctions) and junctions[junction_index] is None and
                owners[junction_index] == owners[junction_index + 1])

    trims = []
    for i, junction in enumerate(junctions):
        if junction is None:
            trims.append(0.)
            continue
        allowed = junction["preferred"]
        for k, other in ((i, i - 1), (i + 1, i + 1)):
            length = math.dist(segments[k][0], segments[k][1])
            allowed = min(allowed, length * .98 - .02 if free_end(other) else length * .49)
        trims.append(allowed if allowed >= junction["minimum"] else None)
    for i in range(len(segments) - 1):
        a, b, offset1 = segments[i]
        c, d, offset2 = segments[i + 1]
        incoming, outgoing = unit(a, b), unit(c, d)
        junction, trim = junctions[i], trims[i]
        if junction is None or (trim is None and abs(junction["turn"]) <= math.radians(60) and abs(offset1 - offset2) < .01):
            # Collinear, or a densely sampled bend too short for a connector:
            # join the offset lines at their mitre point; pursuit smooths it.
            normal1, normal2 = (incoming[1], -incoming[0]), (outgoing[1], -outgoing[0])
            denominator = 1 + sum(incoming[j] * outgoing[j] for j in (0, 1))
            joint = tuple(b[j] + offset1 * (normal1[j] + normal2[j]) / denominator for j in (0, 1))
            ends[i] = starts[i + 1] = joint
            continue
        if trim is None:
            raise ValueError("Insufficient road length for a feasible lane connector")
        turn = junction["turn"]
        if abs(turn) < .035:
            handle = 8. / 3
        elif not junction.get("shift_dominated") and trim >= junction["preferred"] - 1e-9:
            radius = trim / math.tan(abs(turn) / 2) - junction["offset"]
            handle = 4 / 3 * radius * math.tan(abs(turn) / 4)  # Unchanged preferred shape.
        else:
            lane_radius = trim / math.tan(abs(turn) / 2)
            handle = 4 / 3 * lane_radius * math.tan(abs(turn) / 4)
        start = tuple(ends[i][j] - incoming[j] * trim for j in (0, 1))
        end = tuple(starts[i + 1][j] + outgoing[j] * trim for j in (0, 1))
        p1 = tuple(start[j] + incoming[j] * handle for j in (0, 1))
        p2 = tuple(end[j] - outgoing[j] * handle for j in (0, 1))
        curve = []
        for step in range(17):
            t = step / 16
            curve.append(tuple((1 - t) ** 3 * start[j] + 3 * (1 - t) ** 2 * t * p1[j] +
                               3 * (1 - t) * t * t * p2[j] + t ** 3 * end[j] for j in (0, 1)))
        ends[i], starts[i + 1], curves[i] = start, end, curve
    result = []
    for i in range(len(segments)):
        a, b, _ = segments[i]
        direction = unit(a, b)
        # Connectors may meet on a very short piece (zero-length straight); only
        # connectors that cross each other (reversed straight) are invalid.
        if sum((ends[i][j] - starts[i][j]) * direction[j] for j in (0, 1)) < -.01:
            raise ValueError("Overlapping lane connectors")
        result.extend([starts[i], ends[i]])
        result.extend(curves.get(i, []))
    return [p for i, p in enumerate(result) if i == 0 or math.dist(result[i - 1], p) > .001]


def main():
    from campus_sim.service import MobilityService
    from campus_sim.unity_map import unity_map
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--project-root", type=Path, default=Path.cwd())
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    service = MobilityService.from_osm_map()
    data = build_profiles(service.graph, unity_map(service)["geometry_hash"], args.project_root)
    args.output.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(dict(profiles=len(data["profiles"]), profile_hash=data["profile_hash"])))


if __name__ == "__main__":
    main()
