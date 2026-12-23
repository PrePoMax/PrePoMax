"""Rebuild patch_mirrored.brep with the repository's Gmsh 4.13 Python SDK.

A plate of 100 x 100 with a wide arc cut out of both corners on one side and a narrow one out of those on the other. Its
mirror line y = 50 runs from the middle of one side to the middle of the opposite one.
"""
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[5] / "ThirdParty/gmsh-4.13.0-Windows64-sdk/lib"))
import gmsh

MODELS = Path(__file__).resolve().parents[1]
CORNERS = [(5, 0), (35, 0), (100, 18.03), (100, 81.97), (35, 100), (5, 100), (0, 81.97), (0, 18.03)]
MIDDLES = {1: (60.65, 33.73), 3: (60.65, 66.27), 5: (3.73, 90.65), 7: (3.73, 9.35)}

gmsh.initialize()
gmsh.option.setNumber("General.Terminal", 0)
gmsh.model.add("mirrored")
occ = gmsh.model.occ
points = [occ.addPoint(x, y, 0) for x, y in CORNERS]
edges = []
for i, start in enumerate(points):
    end = points[(i + 1) % len(points)]
    if i in MIDDLES: edges.append(occ.addCircleArc(start, occ.addPoint(*MIDDLES[i], 0), end, center=False))
    else: edges.append(occ.addLine(start, end))
occ.addPlaneSurface([occ.addCurveLoop(edges)])
occ.synchronize()
occ.remove([point for point in occ.getEntities(0) if not gmsh.model.getAdjacencies(*point)[0].size])
occ.synchronize()
assert len(gmsh.model.getEntities(1)) == len(CORNERS)
gmsh.write(str(MODELS / "patch_mirrored.brep"))
gmsh.finalize()
