"""Rebuild weak_elements.brep with the repository's Gmsh 4.13 Python SDK.

A bar with four holes close to its edges as a solid at y = 0 and as a face at y = 100, a ring open at one side with round
ends about x = 300 and one with pointed ends about x = 400, all in z = 0.
"""
import math
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[5] / "ThirdParty/gmsh-4.13.0-Windows64-sdk/lib"))
import gmsh

MODELS = Path(__file__).resolve().parents[1]
BAR = [(0, 0), (150, 0), (143, 21), (4, 18)]
BAR_HOLES = [(17, 9.5, 7), (52, 10, 7.5), (88.5, 9.5, 7.5), (125, 10, 8)]
INNER_RADIUS = 14
OUTER_RADIUS = 22
MIDDLE_RADIUS = 18


def add_polar(x, radius, angle):
    return occ.addPoint(x + radius * math.cos(angle), radius * math.sin(angle), 0)


def add_bar(y):
    points = [occ.addPoint(px, py + y, 0) for px, py in BAR]
    loops = [occ.addCurveLoop([occ.addLine(points[i], points[(i + 1) % 4]) for i in range(4)])]
    loops += [occ.addCurveLoop([occ.addCircle(px, py + y, 0, radius)]) for px, py, radius in BAR_HOLES]
    return occ.addPlaneSurface(loops)


def add_round_ring(x, half_gap):
    """Each end is a half circle of two arcs about the middle of the ring, its tip in the gap."""
    start, stop, cap = half_gap, 2 * math.pi - half_gap, (OUTER_RADIUS - INNER_RADIUS) / 2
    centre = occ.addPoint(x, 0, 0)
    outer = [add_polar(x, OUTER_RADIUS, angle) for angle in (start, math.pi, stop)]
    inner = [add_polar(x, INNER_RADIUS, angle) for angle in (stop, math.pi, start)]
    stop_centre = add_polar(x, MIDDLE_RADIUS, stop)
    start_centre = add_polar(x, MIDDLE_RADIUS, start)
    stop_tip = occ.addPoint(x + MIDDLE_RADIUS * math.cos(stop) - cap * math.sin(stop),
                            MIDDLE_RADIUS * math.sin(stop) + cap * math.cos(stop), 0)
    start_tip = occ.addPoint(x + MIDDLE_RADIUS * math.cos(start) + cap * math.sin(start),
                             MIDDLE_RADIUS * math.sin(start) - cap * math.cos(start), 0)
    arcs = [(outer[0], centre, outer[1]), (outer[1], centre, outer[2]), (outer[2], stop_centre, stop_tip),
            (stop_tip, stop_centre, inner[0]), (inner[0], centre, inner[1]), (inner[1], centre, inner[2]),
            (inner[2], start_centre, start_tip), (start_tip, start_centre, outer[0])]
    return occ.addPlaneSurface([occ.addCurveLoop([occ.addCircleArc(*arc) for arc in arcs])])


def add_pointed_ring(x, outer_gap, inner_gap, tip_angle):
    """Each end is a spline through a tip in the gap, which meets the two arcs in corners; the angles are in degrees."""
    centre = occ.addPoint(x, 0, 0)
    outer = [add_polar(x, OUTER_RADIUS, math.radians(angle)) for angle in (outer_gap, 180, 360 - outer_gap)]
    inner = [add_polar(x, INNER_RADIUS, math.radians(angle)) for angle in (360 - inner_gap, 180, inner_gap)]
    curves = [occ.addCircleArc(outer[0], centre, outer[1]), occ.addCircleArc(outer[1], centre, outer[2]),
              occ.addSpline([outer[2], add_polar(x, MIDDLE_RADIUS, math.radians(360 - tip_angle)), inner[0]]),
              occ.addCircleArc(inner[0], centre, inner[1]), occ.addCircleArc(inner[1], centre, inner[2]),
              occ.addSpline([inner[2], add_polar(x, MIDDLE_RADIUS, math.radians(tip_angle)), outer[0]])]
    return occ.addPlaneSurface([occ.addCurveLoop(curves)])


gmsh.initialize()
gmsh.option.setNumber("General.Terminal", 0)
gmsh.model.add("weak_elements")
occ = gmsh.model.occ
occ.extrude([(2, add_bar(0))], 0, 0, 10)
add_bar(100)
add_round_ring(300, 0.35)
add_pointed_ring(400, 30, 40, 21)
occ.synchronize()
assert len(gmsh.model.getEntities(3)) == 1
gmsh.write(str(MODELS / "weak_elements.brep"))
gmsh.finalize()
