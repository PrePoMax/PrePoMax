"""Rebuild sweep_source_cuts.brep with the repository's Gmsh 4.13 Python SDK.

A bracket 10 mm thick, as a solid in z = 0 to 10: a wedge shaped arm along -x and a longer one along -y that meet in a
rounded corner with a hole, each with another hole beside the corner. Every hole is a single closed edge.
"""
import math
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[5] / "ThirdParty/gmsh-4.13.0-Windows64-sdk/lib"))
import gmsh

MODELS = Path(__file__).resolve().parents[1]
THICKNESS = 10
HOLE_RADIUS = 13
HOLES = [(0, 0), (-46, -2), (-3, -49)]
# The corners of the outline, counterclockwise, each with the radius of its fillet
OUTLINE = [((30, 30), 30), ((-52, 30), 24), ((-122, -36), 0), ((-122, -41), 0), ((-41, -41), 8), ((-41, -136), 0),
           ((-36, -136), 0), ((30, -58), 24)]


def add_outline():
    """The straight sides of the outline with a circular arc in every rounded corner."""
    ends = []
    for k, ((x, y), radius) in enumerate(OUTLINE):
        if radius == 0:
            ends.append((occ.addPoint(x, y, 0),) * 2)
            continue
        sides = []
        for (px, py), _ in (OUTLINE[k - 1], OUTLINE[(k + 1) % len(OUTLINE)]):
            length = math.hypot(px - x, py - y)
            sides.append(((px - x) / length, (py - y) / length))
        half = math.acos(sides[0][0] * sides[1][0] + sides[0][1] * sides[1][1]) / 2
        reach = radius / math.tan(half)
        middle = (sides[0][0] + sides[1][0], sides[0][1] + sides[1][1])
        scale = radius / math.sin(half) / math.hypot(*middle)
        points = [occ.addPoint(x + reach * dx, y + reach * dy, 0) for dx, dy in sides]
        centre = occ.addPoint(x + scale * middle[0], y + scale * middle[1], 0)
        ends.append((points[0], points[1], centre))
    curves = []
    for k, end in enumerate(ends):
        if len(end) == 3: curves.append(occ.addCircleArc(end[0], end[2], end[1]))
        curves.append(occ.addLine(end[1], ends[(k + 1) % len(ends)][0]))
    return occ.addCurveLoop(curves)


gmsh.initialize()
gmsh.option.setNumber("General.Terminal", 0)
gmsh.model.add("sweep_source_cuts")
occ = gmsh.model.occ
loops = [add_outline()] + [occ.addCurveLoop([occ.addCircle(x, y, 0, HOLE_RADIUS)]) for x, y in HOLES]
occ.extrude([(2, occ.addPlaneSurface(loops))], 0, 0, THICKNESS)
occ.synchronize()
assert len(gmsh.model.getEntities(3)) == 1
gmsh.write(str(MODELS / "sweep_source_cuts.brep"))
gmsh.finalize()
