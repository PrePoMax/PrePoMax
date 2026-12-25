"""Rebuild symmetry_cuts.brep with the repository's Gmsh 4.13 Python SDK.

A flange with a circle of eight holes, a plate with a bore and four slanted slots at its rounded corners, each as a solid
12 mm thick (x = 0 and x = 600) and as a face (x = 300 and x = 900), and the face of a ring with six pairs of unequal holes
(x = 1200), all in z = 0. Every circle starts on its own +x side, so the vertices do not repeat as the shapes do.
"""
import math
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[5] / "ThirdParty/gmsh-4.13.0-Windows64-sdk/lib"))
import gmsh

MODELS = Path(__file__).resolve().parents[1]


def add_circle(x, y, radius):
    return occ.addCurveLoop([occ.addCircle(x, y, 0, radius)])


def add_ring(x, outer, inner, holes):
    """The holes are given by the angle in degrees, the distance from the centre and the radius."""
    loops = [add_circle(x, 0, radius) for radius in (outer, inner)]
    loops += [add_circle(x + distance * math.cos(math.radians(angle)), distance * math.sin(math.radians(angle)), radius)
              for angle, distance, radius in holes]
    return occ.addPlaneSurface(loops)


def add_rounded(points, centres):
    """Lines between the points, taken in pairs, joined by arcs about the centres."""
    tags = [occ.addPoint(x, y, 0) for x, y in points]
    centre_tags = [occ.addPoint(x, y, 0) for x, y in centres]
    curves = []
    for i, centre in enumerate(centre_tags):
        curves.append(occ.addLine(tags[2 * i], tags[2 * i + 1]))
        curves.append(occ.addCircleArc(tags[2 * i + 1], centre, tags[(2 * i + 2) % len(tags)]))
    return occ.addCurveLoop(curves)


def add_slot(x, y, angle, length, radius):
    u, v = math.cos(math.radians(angle)), math.sin(math.radians(angle))
    ends = [(x + 0.5 * length * u, y + 0.5 * length * v), (x - 0.5 * length * u, y - 0.5 * length * v)]
    middles = [(ends[0][0] + radius * u, ends[0][1] + radius * v), (ends[1][0] - radius * u, ends[1][1] - radius * v)]
    tags = [[occ.addPoint(px + side * radius * v, py - side * radius * u, 0) for side in (1, -1)] for px, py in ends]
    centre_tags = [occ.addPoint(px, py, 0) for px, py in ends]
    middle_tags = [occ.addPoint(px, py, 0) for px, py in middles]
    curves = [occ.addCircleArc(tags[0][0], centre_tags[0], middle_tags[0]),
              occ.addCircleArc(middle_tags[0], centre_tags[0], tags[0][1]),
              occ.addLine(tags[0][1], tags[1][1]),
              occ.addCircleArc(tags[1][1], centre_tags[1], middle_tags[1]),
              occ.addCircleArc(middle_tags[1], centre_tags[1], tags[1][0]),
              occ.addLine(tags[1][0], tags[0][0])]
    return occ.addCurveLoop(curves)


def add_plate(x):
    a, b, r = 65, 55, 10
    outline = add_rounded([(x - a + r, -b), (x + a - r, -b), (x + a, -b + r), (x + a, b - r), (x + a - r, b), (x - a + r, b),
                           (x - a, b - r), (x - a, -b + r)],
                          [(x + a - r, -b + r), (x + a - r, b - r), (x - a + r, b - r), (x - a + r, -b + r)])
    slots = [add_slot(x + sx * 46, sy * 38, -30 * sx * sy, 16, 6) for sx in (1, -1) for sy in (1, -1)]
    return occ.addPlaneSurface([outline, add_circle(x, 0, 36)] + slots)


gmsh.initialize()
gmsh.option.setNumber("General.Terminal", 0)
gmsh.model.add("symmetry_cuts")
occ = gmsh.model.occ
holes = [(22.5 + 45 * i, 80, 9) for i in range(8)]
occ.extrude([(2, add_ring(0, 100, 58, holes))], 0, 0, 12)
add_ring(300, 100, 58, holes)
occ.extrude([(2, add_plate(600))], 0, 0, 12)
add_plate(900)
add_ring(1200, 105, 50, [hole for i in range(6) for hole in ((60 * i, 88, 7), (60 * i + 22, 66, 5))])
occ.synchronize()
occ.remove([(0, tag) for dim, tag in gmsh.model.getEntities(0) if not gmsh.model.getAdjacencies(0, tag)[0].size])
occ.synchronize()
assert len(gmsh.model.getEntities(3)) == 2
assert all(gmsh.model.occ.getMass(2, tag) > 0 for dim, tag in gmsh.model.getEntities(2))
gmsh.write(str(MODELS / "symmetry_cuts.brep"))
gmsh.finalize()
