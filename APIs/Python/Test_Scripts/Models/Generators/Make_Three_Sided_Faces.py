"""Rebuild three_sided_faces.brep with the repository's Gmsh 4.13 Python SDK.

Three plane faces side by side: a sector of a circle of 90 degrees, one of 60 degrees and a triangle with a corner of 120
degrees.
"""
import math
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[5] / "ThirdParty/gmsh-4.13.0-Windows64-sdk/lib"))
import gmsh

MODELS = Path(__file__).resolve().parents[1]
RADIUS = 45

gmsh.initialize()
gmsh.option.setNumber("General.Terminal", 0)
gmsh.model.add("three_sided")
occ = gmsh.model.occ
for x, angle, arc in [(0, 90, True), (100, 60, True), (200, 120, False)]:
    centre = occ.addPoint(x, 0, 0)
    first = occ.addPoint(x + RADIUS, 0, 0)
    last = occ.addPoint(x + RADIUS * math.cos(math.radians(angle)), RADIUS * math.sin(math.radians(angle)), 0)
    across = occ.addCircleArc(first, centre, last) if arc else occ.addLine(first, last)
    occ.addPlaneSurface([occ.addCurveLoop([occ.addLine(centre, first), across, occ.addLine(last, centre)])])
occ.synchronize()
assert len(gmsh.model.getEntities(2)) == 3
gmsh.write(str(MODELS / "three_sided_faces.brep"))
gmsh.finalize()
