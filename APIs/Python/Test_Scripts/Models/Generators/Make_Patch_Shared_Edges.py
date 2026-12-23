"""Rebuild patch_shared_edges.brep with the repository's Gmsh 4.13 Python SDK.

The faces of a block of 1 x 1 x 0.3 with a square bar and an elliptic one that cross inside it, all without their
volumes. The edges between the block and the bars belong to three faces, and the plane z = 0.15 is a mirror plane.
"""
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[5] / "ThirdParty/gmsh-4.13.0-Windows64-sdk/lib"))
import gmsh

MODELS = Path(__file__).resolve().parents[1]
THICKNESS = 0.3

gmsh.initialize()
gmsh.option.setNumber("General.Terminal", 0)
gmsh.model.add("shared_edges")
occ = gmsh.model.occ
bars = [(2, occ.addRectangle(0.2, 0.2, 0, 0.3, 0.3)), (2, occ.addDisk(0.6, 0.6, 0, 0.5, 0.3))]
faces, _ = occ.fragment([(2, occ.addRectangle(0, 0, 0, 1, 1))], bars)
occ.extrude(faces, 0, 0, THICKNESS)
occ.synchronize()
occ.remove(occ.getEntities(3))
occ.synchronize()
assert len(gmsh.model.getEntities(2)) == 27
gmsh.write(str(MODELS / "patch_shared_edges.brep"))
gmsh.finalize()
