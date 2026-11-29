"""Crowd prior applied to global route search (AGENTS §6 crowd_penalty_s, §8 detour rule).

Prior only: the edge levels come from the synthetic time-of-day model in
``campus_sim.crowd``. No Unity pedestrian Ground Truth is read and CLOSED is
never produced, so no edge is hard-excluded by this module. AVOID edges are
excluded only for the detour attempt; if no acceptable detour exists the route
passes through at low speed with a selection penalty, and the reason is kept.

Cost model (seconds, all additions are >= 0, so A*'s heuristic stays consistent):
- travel (``slow``): base edge time + inside-zone length * (1/slow_speed - 1/edge_speed)
  for CAUTION and AVOID edges. This is the time used for ETA and replay.
- selection (``penalized``): travel + inside-zone length * avoid_penalty_s_per_m
  for AVOID edges. Used only to pick a pass-through route; never reported as ETA.
"""

from __future__ import annotations

from collections.abc import Callable, Iterable, Mapping
from dataclasses import dataclass, replace
from typing import TypeVar

from campus_sim.planning import (
    CostSnapshot,
    DijkstraPlanner,
    EdgeId,
    NoPath,
    RoadGraph,
    RoutePlan,
    SearchStats,
)

R = TypeVar("R")


@dataclass(frozen=True)
class CrowdCostView:
    """Edge costs for one crowd time bucket (one second of prior time)."""

    time_of_day: str
    base: CostSnapshot
    slow: CostSnapshot
    penalized: CostSnapshot
    avoid_edges: frozenset[EdgeId]
    caution_edges: frozenset[EdgeId]
    edge_zones: Mapping[EdgeId, str]
    detour_extra_s: float
    detour_ratio: float


def _sum(costs: CostSnapshot, edge_ids: Iterable[EdgeId]) -> float:
    return sum(costs.costs_s[e] for e in edge_ids)


def choose_route(
    view: CrowdCostView,
    search: Callable[[CostSnapshot, frozenset[EdgeId]], R | None],
    edge_ids_of: Callable[[R], tuple[EdgeId, ...]],
) -> tuple[R | None, dict]:
    """§8 decision. ``search(costs, excluded_edges)`` returns a route or None.

    1. Best route under travel costs (CAUTION/AVOID slowdown included).
    2. If it uses AVOID edges, search again without them. Take that detour when
       its extra travel time <= max(detour_extra_s, through_time * detour_ratio).
    3. Otherwise search with the AVOID selection penalty (slow pass-through).

    A route that differs from the free-flow route only because of the slowdown
    cost is also reported as ``CROWD_AVOIDANCE`` (passenger-facing reason).
    """
    if not view.avoid_edges and not view.caution_edges:
        route = search(view.base, frozenset())
        if route is None:
            return None, {"reason": "NO_PATH", "time_of_day": view.time_of_day}
        return route, _decision(view, edge_ids_of(route), None)
    free = search(view.base, frozenset())
    through = search(view.slow, frozenset())
    if free is None or through is None:
        return None, {"reason": "NO_PATH", "time_of_day": view.time_of_day}
    free_ids = edge_ids_of(free)
    crowded = view.avoid_edges | view.caution_edges
    through_ids = edge_ids_of(through)
    through_s = _sum(view.slow, through_ids)
    if not view.avoid_edges.intersection(through_ids):
        if through_ids != free_ids and crowded.intersection(free_ids):
            return through, _decision(
                view,
                through_ids,
                "CROWD_AVOIDANCE",
                free_flow_extra_s=round(
                    _sum(view.base, through_ids) - _sum(view.base, free_ids), 3
                ),
                avoided_zones=sorted(
                    {view.edge_zones[e] for e in free_ids if e in crowded}
                    - {view.edge_zones[e] for e in through_ids if e in crowded}
                ),
            )
        return through, _decision(view, through_ids, None)
    allowed = max(view.detour_extra_s, through_s * view.detour_ratio)
    detour = search(view.slow, view.avoid_edges)
    detour_extra = None
    if detour is not None:
        detour_ids = edge_ids_of(detour)
        detour_extra = _sum(view.slow, detour_ids) - through_s
        if detour_extra <= allowed + 1e-9:
            return detour, _decision(
                view,
                detour_ids,
                "CROWD_AVOIDANCE",
                detour_extra_s=round(detour_extra, 3),
                allowed_extra_s=round(allowed, 3),
                free_flow_extra_s=round(_sum(view.base, detour_ids) - _sum(view.base, free_ids), 3),
                avoided_zones=sorted(
                    {view.edge_zones[e] for e in through_ids if e in view.avoid_edges}
                ),
            )
    passage = search(view.penalized, frozenset())
    if passage is None:  # Cannot happen when ``through`` exists; fail closed anyway.
        return None, {"reason": "NO_PATH", "time_of_day": view.time_of_day}
    passage_ids = edge_ids_of(passage)
    return passage, _decision(
        view,
        passage_ids,
        "CROWD_SLOW_PASSAGE",
        detour_found=detour is not None,
        detour_extra_s=None if detour_extra is None else round(detour_extra, 3),
        allowed_extra_s=round(allowed, 3),
    )


def _decision(view: CrowdCostView, edge_ids: tuple[EdgeId, ...], reason, **extra) -> dict:
    avoid = [e for e in edge_ids if e in view.avoid_edges]
    caution = [e for e in edge_ids if e in view.caution_edges]
    if reason is None and caution:
        reason = "CROWD_CAUTION_COST"
    travel = _sum(view.slow, edge_ids)
    return {
        "reason": reason,
        "time_of_day": view.time_of_day,
        "source": "time_of_day_prior",
        "observed": False,
        "avoid_edge_count": len(avoid),
        "caution_edge_count": len(caution),
        "zones": sorted({view.edge_zones[e] for e in (*avoid, *caution)}),
        # Extra travel from crowd slowdown on the chosen route, and the selection
        # penalty that is never part of the ETA.
        "delay_s": round(travel - _sum(view.base, edge_ids), 3),
        "penalty_s": round(_sum(view.penalized, edge_ids) - travel, 3),
        **extra,
    }


def plan_with_crowd(
    planner: DijkstraPlanner,
    graph: RoadGraph,
    start: str,
    goal: str,
    view: CrowdCostView,
) -> RoutePlan | NoPath:
    """Crowd-aware search. The returned cost/edge costs are travel time (``slow``).

    Search statistics are summed over every search the decision ran, so A* and
    Dijkstra stay comparable on the same sequence of snapshots.
    """
    runs: list[SearchStats] = []

    def search(costs: CostSnapshot, excluded: frozenset[EdgeId]) -> RoutePlan | None:
        result = planner.search(graph, start, goal, costs, closed_edges=excluded)
        runs.append(result.stats)
        return None if isinstance(result, NoPath) else result

    route, decision = choose_route(view, search, lambda r: r.edge_ids)
    stats = SearchStats(
        sum(s.expanded_nodes for s in runs),
        sum(s.generated_nodes for s in runs),
        max(s.peak_open_set_size for s in runs),
        sum(s.planning_time_s for s in runs),
        runs[-1].expanded_node_ids,
    )
    if route is None:
        return NoPath(graph.map_version, view.slow.id, stats)
    edge_costs = tuple(view.slow.costs_s[e] for e in route.edge_ids)
    return replace(
        route,
        cost_snapshot_id=view.slow.id,
        cost_s=sum(edge_costs),
        edge_costs_s=edge_costs,
        stats=stats,
        crowd=decision,
    )
