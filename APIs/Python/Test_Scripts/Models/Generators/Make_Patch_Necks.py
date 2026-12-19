"""Rebuild patch_necks.brep with the repository's Gmsh 4.13 Python SDK.

Three perforated pads. The two necks join existing reflex corners and the face
has more edges than a single patch search accepts. Both axes are mirror planes.
"""
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[5] / "ThirdParty/gmsh-4.13.0-Windows64-sdk/lib"))
import gmsh

gmsh.initialize()
occ = gmsh.model.occ
rim = [(0, 0), (140, 0), (140, 60), (170, 60), (170, 0), (310, 0), (310, 60), (340, 60), (340, 0), (480, 0),
       (480, 140), (340, 140), (340, 80), (310, 80), (310, 140), (170, 140), (170, 80), (140, 80), (140, 140), (0, 140)]
points = [occ.addPoint(x, 140 - y, 0) for x, y in rim]
edges = [occ.addLine(points[i-1], p) for i, p in enumerate(points)]
face = occ.addPlaneSurface([occ.addCurveLoop(edges)])
holes = [(2, occ.addDisk(170*k + 17.5 + 35*i, 122.5 - 35*j, 0, 7, 7)) for k in range(3) for i in range(4) for j in range(4)]
occ.cut([(2, face)], holes)
occ.synchronize()
assert len(gmsh.model.getEntities(2)) == 1 and len(gmsh.model.getEntities(1)) == 68
gmsh.write(str(Path(__file__).resolve().parents[1] / "patch_necks.brep"))
gmsh.finalize()
