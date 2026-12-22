"""Rebuild patch_tapers.brep with the repository's Gmsh 4.13 Python SDK.

Two plates of patch_profiles.brep, each as it is and with its outline narrowing upwards by TAPERS degrees at the sides.
The projective map keeps straight edges straight. An arc is laid through its mapped end points and middle.
"""
import math
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[5] / "ThirdParty/gmsh-4.13.0-Windows64-sdk/lib"))
import gmsh

MODELS = Path(__file__).resolve().parents[1]
PLATES = [6, 7]
TAPERS = [0, 0.01, 0.5]
SPACING = 1500

gmsh.initialize()
gmsh.option.setNumber("General.Terminal", 0)
gmsh.model.add("profiles")
gmsh.model.occ.importShapes(str(MODELS / "patch_profiles.brep"))
gmsh.model.occ.synchronize()


def ends(curve):
    low, high = gmsh.model.getParametrizationBounds(1, curve)
    return [gmsh.model.getValue(1, curve, [low[0] + t * (high[0] - low[0])]) for t in (0, 0.5, 1)]


faces = [(gmsh.model.getBoundingBox(2, tag), tag) for _, tag in gmsh.model.getEntities(2)]
faces = [faces[i][1] for i in sorted(range(len(faces)), key=lambda i: faces[i][0][0])]
plates = []
for plate in PLATES:
    box = gmsh.model.getBoundingBox(2, faces[plate])
    _, loops = gmsh.model.occ.getCurveLoops(faces[plate])
    plates.append((box, [[(gmsh.model.getType(1, abs(c)), ends(abs(c))) for c in loop] for loop in loops]))

gmsh.model.add("tapers")
occ = gmsh.model.occ
for i, (box, loops) in enumerate(plates):
    x0, y0, half = (box[0] + box[3]) / 2, (box[1] + box[4]) / 2, (box[3] - box[0]) / 2
    for j, taper in enumerate(TAPERS):
        k = math.tan(math.radians(taper)) / half

        def mapped(point):
            x, y = point[0] - x0, point[1] - y0
            return x / (1 + k * y) + (i * len(TAPERS) + j) * SPACING, y / (1 + k * y), 0

        points = {}

        def add(point):
            key = tuple(round(value, 6) for value in point)
            if key not in points:
                points[key] = occ.addPoint(*mapped(point))
            return points[key]

        surfaces = []
        for loop in loops:
            curves = []
            for kind, (start, middle, end) in loop:
                if math.dist(start, end) < 1E-6:
                    # A bore keeps its circle
                    opposite = mapped(middle)
                    first = mapped(start)
                    centre = [(a + b) / 2 for a, b in zip(first, opposite)]
                    curves.append(occ.addCircle(*centre, math.dist(first, opposite) / 2,
                                                angle1=math.atan2(first[1] - centre[1], first[0] - centre[0]),
                                                angle2=math.atan2(first[1] - centre[1], first[0] - centre[0]) + 2 * math.pi))
                elif kind == "Line":
                    curves.append(occ.addLine(add(start), add(end)))
                else:
                    curves.append(occ.addCircleArc(add(start), occ.addPoint(*mapped(middle)), add(end), center=False))
            surfaces.append((2, occ.addPlaneSurface([occ.addCurveLoop(curves)])))
        occ.cut(surfaces[:1], surfaces[1:])
occ.synchronize()
occ.remove([point for point in occ.getEntities(0) if not gmsh.model.getAdjacencies(*point)[0].size])
occ.synchronize()
assert len(gmsh.model.getEntities(2)) == len(PLATES) * len(TAPERS)
gmsh.write(str(MODELS / "patch_tapers.brep"))
gmsh.finalize()
