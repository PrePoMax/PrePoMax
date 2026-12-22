#PrePoMax Python Script
# Writes curved_shoulders.brep, fifteen disconnected CAD faces spaced 300 mm apart
# along x, listed below in order from left to right.
#
# PrePoMax.com -u MM_TON_S_C --script Make_Curved_Shoulders.py -g No -x Yes -w <work folder>
# The file goes to PMX_MODEL_DIR, or to the Models folder above this script if unset.
#
# Cylinder faces have radius 80 and height 100 mm. Cone faces have the same height
# and radii 80 and 50 mm. The sphere has radius 80 mm and spans latitudes -35 to 35
# degrees. The faces of revolution span azimuths -45 to 45 degrees before trimming.
#
# 0  cylinder with an L-shaped shoulder
# 1  cylinder with two opposite rectangular recesses
# 2  cylinder with an interior rectangular window
# 3  cone with an L-shaped shoulder
# 4  cone with two opposite rectangular recesses
# 5  sphere with two opposite rectangular recesses
# 6  bicubic B-spline sheet over 130 x 100 mm, arched to about 28 mm, with two interior rectangular windows
# 7-11  four or six windows in an arched sheet, in two rows
# 12    three windows per row in a cone
# 13    three windows per row in a sphere
# 14    two windows per row in an arched sheet, in three rows


import math
import os
import sys
import tempfile

import clr
clr.AddReference('GmshCommon')
from GmshCommon import Gmsh
from System import Array, Double, Int32, Tuple


OCC = Gmsh.Model.OCC
OUT = os.environ.get('PMX_MODEL_DIR') or os.path.dirname(os.path.dirname(os.path.abspath(sys.argv[0])))
EMPTY_INTS = Array[Int32]([])
EMPTY_DOUBLES = Array[Double]([])


def dimtags(dim, tags):
    return Array[Tuple[Int32, Int32]]([Tuple[Int32, Int32](dim, tag) for tag in tags])


def polar_point(radius, azimuth_deg, z):
    angle = math.radians(azimuth_deg)
    return OCC.AddPoint(radius * math.cos(angle), radius * math.sin(angle), z)


def make_surface(kind):
    if kind == 'bspline':
        heights = [(0.0, 14.0, 16.0, 2.0), (23.0, 46.0, 49.0, 21.0),
                   (25.0, 49.0, 42.0, 18.0), (3.0, 15.0, 12.0, 0.0)]
        poles = [OCC.AddPoint(130.0 * i / 3.0, 100.0 * j / 3.0, 0.85 * heights[i][j])
                 for j in range(4) for i in range(4)]
        return OCC.AddBSplineSurface(Array[Int32](poles), 4, -1, 3, 3, EMPTY_DOUBLES)
    if kind == 'sphere':
        radius = 80.0
        lat = math.radians(35.0)
        edge_radius = radius * math.cos(lat)
        edge_height = radius * math.sin(lat)
        low = polar_point(edge_radius, -45.0, -edge_height)
        high = polar_point(edge_radius, -45.0, edge_height)
        center = OCC.AddPoint(0.0, 0.0, 0.0)
        profile = OCC.AddCircleArc(low, center, high, True)
    else:
        top_radius = 80.0 if kind == 'cylinder' else 50.0
        profile = OCC.AddLine(polar_point(80.0, -45.0, 0.0), polar_point(top_radius, -45.0, 100.0))
    out = OCC.Revolve(dimtags(1, [profile]), 0.0, 0.0, 0.0, 0.0, 0.0, 1.0, math.pi / 2.0,
                      None, EMPTY_INTS, EMPTY_DOUBLES, False)
    return next(tag.Item2 for tag in out if tag.Item1 == 2)


def extruded_tool(vertices, height):
    edges = [OCC.AddLine(a, b) for a, b in zip(vertices, vertices[1:] + vertices[:1])]
    wire = OCC.AddCurveLoop(Array[Int32](edges))
    floor = OCC.AddPlaneSurface(Array[Int32]([wire]))
    out = OCC.Extrude(dimtags(2, [floor]), 0.0, 0.0, height, None, EMPTY_INTS, EMPTY_DOUBLES, False)
    return next(tag.Item2 for tag in out if tag.Item1 == 3)


def sector_tool(angle_low, angle_high, z_low, z_high):
    vertices = [OCC.AddPoint(0.0, 0.0, z_low),
                polar_point(200.0, angle_low, z_low), polar_point(200.0, angle_high, z_low)]
    return extruded_tool(vertices, z_high - z_low)


def box_tool(x_low, x_high, y_low, y_high):
    vertices = [OCC.AddPoint(x, y, -10.0) for x, y in
                [(x_low, y_low), (x_high, y_low), (x_high, y_high), (x_low, y_high)]]
    return extruded_tool(vertices, 70.0)


def trim(face, tool):
    OCC.Fragment(dimtags(2, [face]), dimtags(3, [tool]), None, None, True, True)
    OCC.Synchronize()
    OCC.Remove(OCC.GetEntities(3), True)
    OCC.Synchronize()
    pieces = [tag.Item2 for tag in OCC.GetEntities(2)]
    keep = max(pieces, key=lambda tag: OCC.GetMass(2, tag, 0.0))
    OCC.Remove(dimtags(2, [tag for tag in pieces if tag != keep]), True)
    OCC.Synchronize()
    return keep


def boundary(dim, tags):
    return Gmsh.Model.GetBoundary(dimtags(dim, tags), None, False, False, False)


def keep_only_face(face):
    curves = {curve.Item2 for curve in boundary(2, [face])}
    points = {point.Item2 for point in boundary(1, sorted(curves))}
    for dim, keep in [(1, curves), (0, points)]:
        extra = [tag.Item2 for tag in OCC.GetEntities(dim) if tag.Item2 not in keep]
        if extra:
            OCC.Remove(dimtags(dim, extra))
            OCC.Synchronize()
    return len(curves), len(points)

def write_face(path, kind, cuts, expected_edges):
    Gmsh.Clear()
    face = make_surface(kind)
    make_tool = box_tool if kind == 'bspline' else sector_tool
    for bounds in cuts:
        face = trim(face, make_tool(*bounds))
    OCC.Synchronize()
    edges, points = keep_only_face(face)
    assert len(OCC.GetEntities(2)) == 1 and len(OCC.GetEntities(3)) == 0, path
    assert edges == points == expected_edges, (path, edges, points)
    Gmsh.Write(path)


def verify_window_angles(tag, x_offset, corners):
    curves = [curve.Item2 for curve in boundary(2, [tag])]
    points = {point.Item2 for point in boundary(1, curves)}
    angles = []
    for point in points:
        coords = Gmsh.Model.GetValue(0, point, EMPTY_DOUBLES)
        x = coords[0] - x_offset
        y = coords[1]
        if not (1.0 < x < 129.0 and 1.0 < y < 99.0):
            continue
        u_v = Gmsh.Model.GetParametrization(2, tag, coords)
        nx, ny, nz = Gmsh.Model.GetNormal(tag, u_v)
        # The window edges lie in vertical x-constant and y-constant planes.
        dx, dy = -nx / nz, -ny / nz
        cosine = dx * dy / (math.hypot(1.0, dx) * math.hypot(1.0, dy))
        angles.append(math.degrees(math.acos(cosine)))
    assert len(angles) == corners and all(80.0 <= angle <= 100.0 for angle in angles), angles
    print('B-spline window angles: {:.2f} to {:.2f} degrees'.format(min(angles), max(angles)), flush=True)


def verify(path):
    Gmsh.Clear()
    OCC.ImportShapes(path, None, False, '')
    OCC.Synchronize()
    faces = OCC.GetEntities(2)
    assert len(faces) == len(FIXTURES) and len(OCC.GetEntities(3)) == 0, path
    expected_total_edges = sum(fixture[2] for fixture in FIXTURES)
    assert len(OCC.GetEntities(1)) == len(OCC.GetEntities(0)) == expected_total_edges, path
    for i, (face, (kind, _, expected_edges)) in enumerate(zip(faces, FIXTURES)):
        tag = face.Item2
        x, _, _ = OCC.GetCenterOfMass(2, tag)
        assert 50.0 < x - SPACING * i < 80.0, (i, x)
        surface_type = Gmsh.Model.GetType(2, tag)
        assert surface_type.split()[0].lower() == kind, (i, surface_type)
        assert len(boundary(2, [tag])) == expected_edges, (i, expected_edges)
        if kind == 'bspline':
            verify_window_angles(tag, SPACING * i, expected_edges - 4)
        print(i, kind, expected_edges, 'edges', 'centroid x {:.3f}'.format(x), flush=True)


SPACING = 300.0
L_CUTS = [(5.0, 60.0, 55.0, 110.0)]
I_CUTS = [(-60.0, -19.0, 27.0, 73.0), (19.0, 60.0, 27.0, 73.0)]
WINDOW_CUTS = [(-12.0, 18.0, 32.0, 62.0)]
SPHERE_CUTS = [(-60.0, -19.0, -16.0, 16.0), (19.0, 60.0, -16.0, 16.0)]
BSPLINE_CUTS = [(22.0, 49.0, 20.0, 46.0), (80.0, 108.0, 54.0, 80.0)]


def windows(x_starts, y_starts, width, height):
    return [(x, x + width, y, y + height) for x in x_starts for y in y_starts]


FIXTURES = [
    ('cylinder', L_CUTS, 6),
    ('cylinder', I_CUTS, 12),
    ('cylinder', WINDOW_CUTS, 8),
    ('cone', L_CUTS, 6),
    ('cone', I_CUTS, 12),
    ('sphere', SPHERE_CUTS, 12),
    ('bspline', BSPLINE_CUTS, 12),
    ('bspline', windows([20, 83], [19, 61], 27, 20), 20),
    ('bspline', windows([17, 81], [15, 62], 32, 23), 20),
    ('bspline', windows([17, 81], [17, 55], 27, 18), 20),
    ('bspline', windows([22, 86], [15, 63], 22, 22), 20),
    ('bspline', windows([15, 54, 93], [18, 62], 23, 20), 28),
    ('cone', windows([-34, -8, 18], [17, 61], 16, 22), 28),
    ('sphere', windows([-34, -8, 18], [-30, 11], 16, 19), 28),
    ('bspline', windows([16, 84], [12, 41, 70], 30, 18), 28),
]

Gmsh.Initialize()
try:
    Gmsh.Option.SetNumber('General.Terminal', 0)
    output = os.path.join(OUT, 'curved_shoulders.brep')
    with tempfile.TemporaryDirectory(prefix='curved_shoulders_', dir=OUT) as staging:
        paths = []
        for i, (kind, cuts, expected_edges) in enumerate(FIXTURES):
            path = os.path.join(staging, str(i) + '.brep')
            write_face(path, kind, cuts, expected_edges)
            paths.append(path)
        Gmsh.Clear()
        for i, path in enumerate(paths):
            imported = OCC.ImportShapes(path, None, True, '')
            assert len(imported) == 1 and imported[0].Item1 == 2, path
            if i:
                OCC.Translate(imported, SPACING * i, 0.0, 0.0)
        OCC.Synchronize()
        combined = os.path.join(staging, os.path.basename(output))
        Gmsh.Write(combined)
        verify(combined)
        os.replace(combined, output)
finally:
    Gmsh.FinalizeAll()
print('TEST PASSED', flush=True)
