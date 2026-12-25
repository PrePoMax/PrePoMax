"""Rebuild region_cleanup.brep with the repository's Gmsh 4.13 Python SDK.

A ring with eight holes at uneven angles as a solid at x = 0 and as a face at x = 300, both in z = 0, and a third of a
cylinder of radius 60 about the line x = 600, y = 0 with three holes of different radii.
"""
import math
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[5] / "ThirdParty/gmsh-4.13.0-Windows64-sdk/lib"))
import gmsh

MODELS = Path(__file__).resolve().parents[1]
HOLE_ANGLES = [8, 57, 98, 141, 187, 230, 278, 319]
SHELL_HOLES = [(-35, 30, 9), (12, 62, 14), (40, 105, 7)]


def add_ring(x):
    loops = [occ.addCurveLoop([occ.addCircle(x, 0, 0, radius)]) for radius in (100, 70)]
    loops += [occ.addCurveLoop([occ.addCircle(x + 86 * math.cos(math.radians(angle)), 86 * math.sin(math.radians(angle)),
                                              0, 6 + i % 3)]) for i, angle in enumerate(HOLE_ANGLES)]
    return occ.addPlaneSurface(loops)


def add_shell(x):
    """The holes are given by the angle in degrees, the height and the radius of the tool that cuts them."""
    line = occ.addLine(occ.addPoint(x + 60 * math.cos(math.radians(60)), -60 * math.sin(math.radians(60)), 0),
                       occ.addPoint(x + 60 * math.cos(math.radians(60)), -60 * math.sin(math.radians(60)), 130))
    shell = [entity for entity in occ.revolve([(1, line)], x, 0, 0, 0, 0, 1, math.radians(120)) if entity[0] == 2]
    tools = [(3, occ.addCylinder(x, 0, height, 90 * math.cos(math.radians(angle)), 90 * math.sin(math.radians(angle)), 0,
                                 radius)) for angle, height, radius in SHELL_HOLES]
    occ.cut(shell, tools)


gmsh.initialize()
gmsh.option.setNumber("General.Terminal", 0)
gmsh.model.add("region_cleanup")
occ = gmsh.model.occ
occ.extrude([(2, add_ring(0))], 0, 0, 12)
add_ring(300)
add_shell(600)
occ.synchronize()
assert len(gmsh.model.getEntities(3)) == 1
print([(entity, [round(value, 1) for value in gmsh.model.getBoundingBox(*entity)]) for entity in gmsh.model.getEntities(2)[-2:]])
gmsh.write(str(MODELS / "region_cleanup.brep"))
gmsh.finalize()
