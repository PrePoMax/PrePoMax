"""Rebuild thin_profiles.brep with the repository's Gmsh 4.13 Python SDK.

Three faces: a thin plane strip between an arc and a polygon about x = 0, one on the cone of the chamfer of a half of a
hexagonal nut about x = 100, and a bar with a hook at each end, one wall thick all along, from x = 200.
"""
import math
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[5] / "ThirdParty/gmsh-4.13.0-Windows64-sdk/lib"))
import gmsh

MODELS = Path(__file__).resolve().parents[1]
ARC_RADIUS = 20
STRIP_CORNERS = [(-30, 1.043), (0, 1.19), (58, 1.19), (116, 1.21), (144, 1.066)]
NUT_CORNER_RADIUS = 24.17
CONE_RADIUS = 30
CONE_HEIGHT = 6.4
BAR_LENGTH = 40
WALL = 0.5
HOOK_RADIUS = 3.5


def add_polar(x, y, radius, angle):
    return occ.addPoint(x + radius * math.cos(math.radians(angle)), y + radius * math.sin(math.radians(angle)), 0)


def add_strip(x):
    """The corners of the polygon are given by their angles and their distances from the centre of the arc by its radius."""
    outer = [add_polar(x, 0, factor * ARC_RADIUS, angle) for angle, factor in STRIP_CORNERS]
    inner = [add_polar(x, 0, ARC_RADIUS, STRIP_CORNERS[k][0]) for k in (-1, 0)]
    curves = [occ.addLine(outer[k], outer[k + 1]) for k in range(len(outer) - 1)]
    curves += [occ.addLine(outer[-1], inner[0]), occ.addCircleArc(inner[0], occ.addPoint(x, 0, 0), inner[1]),
               occ.addLine(inner[1], outer[0])]
    return occ.addPlaneSurface([occ.addCurveLoop(curves)])


def add_cone_strip(x):
    """The cone runs from CONE_RADIUS up to ARC_RADIUS; half of the nut is left, from the middle of one side to
    the middle of the opposite one, whose sides cut the lower end of the cone."""
    corners = [add_polar(x, 0, NUT_CORNER_RADIUS, 60 * k) for k in range(6)]
    loop = occ.addCurveLoop([occ.addLine(corners[k], corners[(k + 1) % 6]) for k in range(6)])
    nut = occ.extrude([(2, occ.addPlaneSurface([loop]))], 0, 0, CONE_HEIGHT)[1]
    cone = occ.addCone(x, 0, 0, 0, 0, CONE_HEIGHT, CONE_RADIUS, ARC_RADIUS)
    occ.rotate([(3, cone)], x, 0, 0, 0, 0, 1, math.radians(300))
    chamfered = occ.intersect([nut], [(3, cone)])[0]
    ends = [occ.addPoint(x, 0, 0)] + [add_polar(x, 0, 4 * ARC_RADIUS, angle) for angle in (210, 270, 330, 390)]
    loop = occ.addCurveLoop([occ.addLine(ends[k], ends[(k + 1) % 5]) for k in range(5)])
    wedge = occ.extrude([(2, occ.addPlaneSurface([loop]))], 0, 0, CONE_HEIGHT)[1]
    solid = occ.cut(chamfered, [wedge])[0]
    occ.synchronize()
    faces = gmsh.model.getBoundary(solid, oriented=False)
    strip = [tag for tag in faces if gmsh.model.getType(*tag) == "Cone"]
    assert len(strip) == 1
    occ.remove(solid)
    occ.remove([tag for tag in faces if tag not in strip], recursive=True)


def add_hooked_bar(x, short_end):
    """The hooks open upwards and touch the bottom of the bar; the outer arm of the left one ends short_end degrees lower."""
    left, right = x, x + BAR_LENGTH
    inner_radius = HOOK_RADIUS - WALL
    joint = 270 - math.degrees(math.acos((HOOK_RADIUS - WALL) / HOOK_RADIUS))
    centres = [occ.addPoint(px, HOOK_RADIUS, 0) for px in (left, right)]
    bottom = [occ.addPoint(px, 0, 0) for px in (left, right)]
    joints = [add_polar(left, HOOK_RADIUS, HOOK_RADIUS, 540 - joint), add_polar(right, HOOK_RADIUS, HOOK_RADIUS, joint)]
    right_tips = [add_polar(right, HOOK_RADIUS, radius, angle)
                  for radius, angle in ((HOOK_RADIUS, 0), (inner_radius, 0), (inner_radius, 180), (HOOK_RADIUS, 180))]
    left_tips = [add_polar(left, HOOK_RADIUS, radius, angle)
                 for radius, angle in ((HOOK_RADIUS, 0), (inner_radius, 0), (inner_radius, 180 + short_end),
                                       (HOOK_RADIUS, 180 + short_end))]
    low = [add_polar(px, HOOK_RADIUS, inner_radius, 270) for px in (left, right)]
    curves = [occ.addLine(bottom[0], bottom[1]), occ.addCircleArc(bottom[1], centres[1], right_tips[0]),
              occ.addLine(right_tips[0], right_tips[1]), occ.addCircleArc(right_tips[1], centres[1], low[1]),
              occ.addCircleArc(low[1], centres[1], right_tips[2]), occ.addLine(right_tips[2], right_tips[3]),
              occ.addCircleArc(right_tips[3], centres[1], joints[1]), occ.addLine(joints[1], joints[0]),
              occ.addCircleArc(joints[0], centres[0], left_tips[0]), occ.addLine(left_tips[0], left_tips[1]),
              occ.addCircleArc(left_tips[1], centres[0], low[0]), occ.addCircleArc(low[0], centres[0], left_tips[2]),
              occ.addLine(left_tips[2], left_tips[3]), occ.addCircleArc(left_tips[3], centres[0], bottom[0])]
    return occ.addPlaneSurface([occ.addCurveLoop(curves)])


gmsh.initialize()
gmsh.option.setNumber("General.Terminal", 0)
gmsh.model.add("thin_profiles")
occ = gmsh.model.occ
add_strip(0)
add_cone_strip(100)
add_hooked_bar(200, 20)
occ.synchronize()
assert len(gmsh.model.getEntities(3)) == 0 and len(gmsh.model.getEntities(2)) == 3
gmsh.write(str(MODELS / "thin_profiles.brep"))
gmsh.finalize()
