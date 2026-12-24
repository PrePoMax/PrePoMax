"""Rebuild submap_hole_rows.brep with the repository's Gmsh 4.13 Python SDK.

Three plane profiles in z = 0, 200 mm apart: an L with a rounded bend and four holes, extruded by 10 mm, the same as a
face, and a strip bent by a quarter of a ring with two holes, extruded by 10 mm.
"""
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[5] / "ThirdParty/gmsh-4.13.0-Windows64-sdk/lib"))
import gmsh

MODELS = Path(__file__).resolve().parents[1]
HOLE_RADIUS = 8.5
THICKNESS = 10
L_CORNERS = [(0, 85), (92, 85), (92, 75, 102, 75), (102, 20), (122, 20, 122, 0), (146, 0), (146, 110),
             (136, 110, 136, 120), (0, 120)]
L_HOLES = [(18, 100), (124, 100), (124, 60), (124, 20)]
STRIP_CORNERS = [(0, -120), (60, -120), (60, 0, 180, 0), (180, 60), (140, 60), (140, 0), (60, 0, 60, -80), (0, -80)]
STRIP_HOLES = [(30, -100), (160, 30)]


def add_profile(corners, holes, x):
    """A corner of four values is reached by an arc, the first two being its centre."""
    first = previous = occ.addPoint(corners[0][0] + x, corners[0][1], 0)
    curves = []
    for corner in corners[1:]:
        point = occ.addPoint(corner[-2] + x, corner[-1], 0)
        if len(corner) == 4:
            curves.append(occ.addCircleArc(previous, occ.addPoint(corner[0] + x, corner[1], 0), point))
        else:
            curves.append(occ.addLine(previous, point))
        previous = point
    curves.append(occ.addLine(previous, first))
    loops = [occ.addCurveLoop(curves)]
    loops += [occ.addCurveLoop([occ.addCircle(hole[0] + x, hole[1], 0, HOLE_RADIUS)]) for hole in holes]
    return occ.addPlaneSurface(loops)


gmsh.initialize()
gmsh.option.setNumber("General.Terminal", 0)
gmsh.model.add("submap_hole_rows")
occ = gmsh.model.occ
occ.extrude([(2, add_profile(L_CORNERS, L_HOLES, 0))], 0, 0, THICKNESS)
add_profile(L_CORNERS, L_HOLES, 200)
occ.extrude([(2, add_profile(STRIP_CORNERS, STRIP_HOLES, 400))], 0, 0, THICKNESS)
occ.synchronize()
assert len(gmsh.model.getEntities(3)) == 2
gmsh.write(str(MODELS / "submap_hole_rows.brep"))
gmsh.finalize()
