"""Rebuild sweep_thin_walls.brep with the repository's Gmsh 4.13 Python SDK.

A profile of thin walls, 5 mm thick, as a solid in z = 0 to 30: a flange along x with a web on it, crossed by an arm. The
free end of the web is split in its middle, as by the edge of a part that touches it there.
"""
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[5] / "ThirdParty/gmsh-4.13.0-Windows64-sdk/lib"))
import gmsh

MODELS = Path(__file__).resolve().parents[1]
LENGTH = 30
# The corners of the outline, counterclockwise
OUTLINE = [(-100, 0), (100, 0), (100, 5), (2.5, 5), (2.5, 80), (80, 80), (80, 85), (2.5, 85), (2.5, 160), (0, 160),
           (-2.5, 160), (-2.5, 85), (-80, 85), (-80, 80), (-2.5, 80), (-2.5, 5), (-100, 5)]

gmsh.initialize()
gmsh.option.setNumber("General.Terminal", 0)
gmsh.model.add("sweep_thin_walls")
occ = gmsh.model.occ
points = [occ.addPoint(x, y, 0) for x, y in OUTLINE]
lines = [occ.addLine(points[k], points[(k + 1) % len(points)]) for k in range(len(points))]
occ.extrude([(2, occ.addPlaneSurface([occ.addCurveLoop(lines)]))], 0, 0, LENGTH)
occ.synchronize()
assert len(gmsh.model.getEntities(3)) == 1
gmsh.write(str(MODELS / "sweep_thin_walls.brep"))
gmsh.finalize()
