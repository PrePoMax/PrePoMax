#PrePoMax Python Script
# PrePoMax.com -u MM_TON_S_C --script Make_Curved_Round_Profiles.py -g No -x Yes -w <dir>
# Writes sets of independent trimmed faces at 300 mm spacing along x. The test
# uses the order below to check surface residuals and topology, including trim seams.
# Set PMX_MODEL_DIR to write to another folder.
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


# A sector that is just narrow enough to clip the rounded projected corners
# introduces two additional obtuse CAD vertices on either side of the panel.
CONICAL = {'shallow_clip': (0.30, 55), 'steep_clip': (0.68, 49), 'shallow_full': (0.30, 64), 'steep_full': (0.68, 59)}


def make_surface(kind, arc):
    if kind in CONICAL:
        slope, angle = CONICAL[kind]
        span = math.radians(angle)
        r = 57 + 40*slope
        lower = polar_point(r+40*slope, -math.degrees(span), -40)
        upper = polar_point(r-40*slope, -math.degrees(span), 40)
        profile = OCC.AddLine(lower, upper)
        out = OCC.Revolve(dimtags(1, [profile]), 0.0, 0.0, 0.0, 0.0, 0.0, 1.0, 2*span,
                          None, EMPTY_INTS, EMPTY_DOUBLES, False)
        return next(tag.Item2 for tag in out if tag.Item1 == 2)
    if kind in ('bspline', 'saddle', 'wave'):
        heights = [(0.0, 14.0, 16.0, 2.0), (23.0, 46.0, 49.0, 21.0),
                   (25.0, 49.0, 42.0, 18.0), (3.0, 15.0, 12.0, 0.0)]
        if kind == 'saddle':
            heights = [[(34 + 14 * (i-1.5) * (j-1.5))/0.85 for j in range(4)] for i in range(4)]
        elif kind == 'wave':
            heights = [(15, 20, 20, 15), (88, 52, 48, 80), (-12, 24, 28, -8), (57, 48, 52, 60)]
        poles = [OCC.AddPoint(130.0 * i / 3.0, 100.0 * j / 3.0, 0.85 * heights[i][j])
                 for j in range(4) for i in range(4)]
        return OCC.AddBSplineSurface(Array[Int32](poles), 4, -1, 3, 3, EMPTY_DOUBLES)
    if kind in ('inner', 'outer', 'manifold_inner', 'manifold_outer'):
        side = 1 if kind in ('outer', 'manifold_outer') else -1
        span = math.radians(21 if side == 1 else 46)
        angle = math.radians(59)
        r, z = 120 + side*46*math.cos(angle), 46*math.sin(angle)
        centre = polar_point(120, -math.degrees(span), 0)
        lower = polar_point(r, -math.degrees(span), -z)
        upper = polar_point(r, -math.degrees(span), z)
        profile = OCC.AddCircleArc(lower, centre, upper, True)
        out = OCC.Revolve(dimtags(1, [profile]), 0.0, 0.0, 0.0, 0.0, 0.0, 1.0, 2*span,
                          None, EMPTY_INTS, EMPTY_DOUBLES, False)
        return next(tag.Item2 for tag in out if tag.Item1 == 2)
    if kind in ('barrel', 'dome'):
        span = arc
        if kind == 'barrel':
            profile = OCC.AddLine(polar_point(46, -span, -38), polar_point(46, -span, 38))
        else:
            angle = math.radians(38)
            r, z = 60*math.cos(angle), 60*math.sin(angle)
            profile = OCC.AddCircleArc(polar_point(r, -span, -z), OCC.AddPoint(0, 0, 0), polar_point(r, -span, z), True)
        out = OCC.Revolve(dimtags(1, [profile]), 0.0, 0.0, 0.0, 0.0, 0.0, 1.0, math.radians(2*span),
                          None, EMPTY_INTS, EMPTY_DOUBLES, False)
        return next(tag.Item2 for tag in out if tag.Item1 == 2)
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


def make_tool(kind, shape, outside, normal_drill=True):
    # The profiles lie in a plane normal to the drill. Each circular end has two quadrants.
    radial = kind in ('barrel', 'dome') and not outside and normal_drill
    if radial:
        centre_y, centre_z = shape[:2]
        radius = 46.0 if kind == 'barrel' else 60.0
        z_normal = 0 if kind == 'barrel' else centre_z / radius
        y_normal = centre_y / radius
        x_normal = math.sqrt(1-y_normal*y_normal-z_normal*z_normal)
        length = math.hypot(x_normal, y_normal)
        normal = (x_normal, y_normal, z_normal)
        tangent = (-y_normal/length, x_normal/length, 0)
        across = (-z_normal*x_normal/length, -z_normal*y_normal/length, length)
        origin = (radius*x_normal, centre_y, centre_z)

    drill = (kind in CONICAL or kind in ('manifold_inner', 'manifold_outer')) and not outside and normal_drill
    if drill:
        y0, z0 = shape[:2]
        if kind in CONICAL:
            slope = CONICAL[kind][0]
            r = 57 + (40-z0)*slope
            c, t = math.sqrt(1-(y0/r)**2), y0/r
            m = 1.0/math.sqrt(1+slope**2)
            origin = (r*c, y0, z0)
            normal = (m*c, m*t, slope*m)
            tangent = (-t, c, 0)
            latitude = (-slope*m*c, -slope*m*t, m)
        else:
            side = 1 if kind == 'manifold_outer' else -1
            rho = math.sqrt(46**2 - z0**2)
            r = 120 + side*rho
            c, t = math.sqrt(1-(y0/r)**2), y0/r
            origin = (r*c, y0, z0)
            normal = (side*rho*c/46, side*rho*t/46, z0/46)
            tangent = (-t, c, 0)
            latitude = (-side*z0*c/46, -side*z0*t/46, rho/46)
        tilt = math.radians(shape[6]) if len(shape) > 6 else 0
        axis = [a*math.cos(tilt) + b*math.sin(tilt) for a, b in zip(normal, tangent)]
        across = [b*math.cos(tilt) - a*math.sin(tilt) for a, b in zip(normal, tangent)]

    def point(u, v):
        if len(shape) > 5:
            dx, dy = u - x, v - y
            angle = math.radians(shape[5])
            u = x + dx * math.cos(angle) - dy * math.sin(angle)
            v = y + dx * math.sin(angle) + dy * math.cos(angle)
        if radial:
            return OCC.AddPoint(*(origin[k] - 25*normal[k] + (u-x)*tangent[k] + (v-y)*across[k] for k in range(3)))
        if kind in ('barrel', 'dome'):
            return OCC.AddPoint(5, u, v)
        if drill:
            return OCC.AddPoint(*(origin[k] - 18*axis[k] + (u-x)*across[k] + (v-y)*latitude[k] for k in range(3)))
        if kind in ('bspline', 'saddle', 'wave'):
            return OCC.AddPoint(u + 65, v + 50, -20)
        if kind in CONICAL:
            return OCC.AddPoint(10, u, v)
        return OCC.AddPoint(10, u, v if kind in ('sphere', 'inner', 'outer', 'manifold_inner', 'manifold_outer') else v + 50)

    x, y, a, b, r = shape[:5]
    if len(shape) == 9 and shape[8] == 'arc':
        # Extrude a circular slot with true tangent semicircular ends along the projection axis.
        t = math.radians(b)
        ct, st = math.cos(t), math.sin(t)
        center = point(x, y)
        tip_a = point(x + (a+r)*ct, y - (a+r)*st)
        tip_b = point(x + (a+r)*ct, y + (a+r)*st)
        inner_b = point(x + (a-r)*ct, y + (a-r)*st)
        inner_a = point(x + (a-r)*ct, y - (a-r)*st)
        end_b = point(x + a*ct, y + a*st)
        end_a = point(x + a*ct, y - a*st)
        crown_b = point(x + a*ct - r*st, y + a*st + r*ct)
        crown_a = point(x + a*ct - r*st, y - a*st - r*ct)
        edges = [OCC.AddCircleArc(u, c, v, True) for u, c, v in
                 [(tip_a, center, tip_b), (tip_b, end_b, crown_b), (crown_b, end_b, inner_b),
                  (inner_b, center, inner_a), (inner_a, end_a, crown_a), (crown_a, end_a, tip_a)]]
    else:

        edges = []
        first = last = point(x + a, y + b - r)
        for dx, dy, start in [(1, 1, 0), (-1, 1, 1), (-1, -1, 2), (1, -1, 3)]:
            u, v = x + dx*(a-r), y + dy*(b-r)
            if start > 0 and (a if start % 2 else b) > r:
                tip = point(u + r*(0, 0, -1, 0)[start], v + r*(0, 1, 0, -1)[start])
                edges.append(OCC.AddLine(last, tip))
                last = tip
            tip = first if start == 3 and b == r else point(u + r*(0, -1, 0, 1)[start], v + r*(1, 0, -1, 0)[start])
            edges.append(OCC.AddCircleArc(last, point(u, v), tip, True))
            last = tip
        if last != first:
            edges.append(OCC.AddLine(last, first))
    wires = [OCC.AddCurveLoop(Array[Int32](edges))]
    if outside:
        pts = [point(u, v) for u, v in [(-90, -80), (90, -80), (90, 80), (-90, 80)]]
        lines = [OCC.AddLine(u, v) for u, v in zip(pts, pts[1:] + pts[:1])]
        wires.insert(0, OCC.AddCurveLoop(Array[Int32](lines)))
    base = OCC.AddPlaneSurface(Array[Int32](wires))
    vector = (0, 0, 110) if kind in ('bspline', 'saddle', 'wave') else (110, 0, 0)
    if kind in CONICAL or kind in ('inner', 'outer', 'manifold_inner', 'manifold_outer'):
        vector = (180, 0, 0)
    if radial:
        vector = tuple(45*n for n in normal)
    if drill:
        vector = tuple(36*a for a in axis)
    out = OCC.Extrude(dimtags(2, [base]), *vector, None, EMPTY_INTS, EMPTY_DOUBLES, False)
    return next(tag.Item2 for tag in out if tag.Item1 == 3)


def hole(u, v, r):
    return u, v, r, r, r


# Profile coordinates are centre, half-width, half-height and corner radius in mm.
SLOT = (0, 0, 28, 10, 10)
RIM = (0, 0, 44, 26, 26)
FRAME = (0, 0, 44, 32, 13)
WINDOW = (0, 0, 28, 16, 7)
PAIR = [hole(-25, 0, 9), hole(25, 0, 9)]
LUG = (0, 0, 46, 22, 22)
FEATURES = [
    ('cylinder', None, [SLOT]),
    ('cylinder', FRAME, [WINDOW]),
    ('cylinder', RIM, [SLOT]),
    ('sphere', RIM, [(3, -2, 26, 9, 9)]),
    ('bspline', FRAME, [(-2, 2, 26, 15, 7)]),
    ('cone', (0, 0, 35, 23, 23), [(0, 0, 21, 9, 9)]),
    ('cylinder', LUG, PAIR),
    ('bspline', LUG, PAIR),
    ('sphere', LUG, PAIR),
    ('cylinder', FRAME, [hole(-24, 0, 8), (16, 0, 9, 19, 9)]),
    ('bspline', FRAME, [hole(-23, 12, 8), hole(-23, -12, 8), (16, 0, 9, 20, 9)]),
    ('cylinder', FRAME, [(0, 29, 10, 21, 10), hole(-23, -9, 8), hole(23, -9, 8)]),
    ('bspline', FRAME, [(0, 29, 10, 21, 10), hole(-23, -9, 8), hole(23, -9, 8)]),
    ('sphere', FRAME, [(0, 29, 10, 21, 10), hole(-23, -9, 8), hole(23, -9, 8)]),
    ('cylinder', FRAME, [(-20, 0, 9, 20, 9), (20, 0, 9, 20, 9)]),
    ('bspline', FRAME, [(0, 0, 18, 7, 7), hole(-31, 0, 6), hole(31, 0, 6)]),
]
SPACING = 300.0


def grid(xs, ys, r):
    return [hole(u, v, r) for u in xs for v in ys]


FOUR = grid([-24, 24], [-15, 15], 7)
SIX = grid([-28, 0, 28], [-16, 16], 7)
EIGHT = grid([-33, -11, 11, 33], [-15, 15], 5)
TRI = [hole(-23, -13, 8), hole(23, -13, 8), hole(0, 15, 8)]
PERFORATIONS = [
    ('cylinder', LUG, grid([-30, -10, 10, 30], [0], 6)),
    ('sphere', FRAME, [hole(-28, -7, 7), hole(0, 0, 9), hole(28, 7, 7)]),
    ('cylinder', FRAME, TRI),
    ('bspline', FRAME, [hole(-24, -12, 8), hole(26, -15, 6), (0, 15, 13, 6, 6)]),
    ('cylinder', FRAME, FOUR),
    ('sphere', FRAME, FOUR),
    ('bspline', FRAME, [hole(-27, 15, 7), hole(-21, -16, 6), hole(22, 16, 8), hole(25, -14, 8)]),
    ('cylinder', FRAME, [(-22, -14, 11, 6, 6), (23, 14, 12, 6, 6), hole(22, -14, 7), hole(-22, 14, 7)]),
    ('cylinder', FRAME, SIX),
    ('sphere', FRAME, SIX),
    ('cylinder', FRAME, EIGHT),
    ('bspline', FRAME, FOUR + [hole(0, 0, 9)]),
]


NINE = grid([-28, 0, 28], [-21, 0, 21], 5)
TWELVE = grid([-33, -11, 11, 33], [-21, 0, 21], 5)
FRAME_GRID = grid([-29, 0, 29], [-16, 16], 6)
INSERT = [hole(14, 0, 5)]
BOTH = INSERT + [hole(-14, 0, 5)]
DENSE = [
    ('cylinder', FRAME, NINE),
    ('sphere', FRAME, TWELVE),
    ('cylinder', FRAME, FRAME_GRID + INSERT),
    ('bspline', FRAME, FRAME_GRID + INSERT),
    ('cylinder', FRAME, FRAME_GRID + BOTH),
    ('sphere', FRAME, FRAME_GRID + BOTH),
]

CLUSTER = [hole(-26, -14, 7), hole(0, -14, 6), hole(26, -14, 7), hole(-14, 14, 8), hole(14, 14, 8)]
DIAMOND = [hole(-27, 0, 7), hole(27, 0, 7), hole(0, 18, 7), hole(0, -18, 7)]
CROSS = DIAMOND + [hole(0, 0, 5)]
RING = [hole(29 * math.cos(j * math.pi / 3), 19 * math.sin(j * math.pi / 3), 6) for j in range(6)]
CLUSTERS = [
    ('cylinder', FRAME, CLUSTER),
    ('sphere', FRAME, CLUSTER),
    ('bspline', FRAME, CLUSTER[:3] + [(-13, 14, 9, 6, 6, 15), (16, 13, 10, 6, 6, -15)]),
    ('cylinder', FRAME, DIAMOND),
    ('bspline', FRAME, CROSS),
    ('sphere', FRAME, RING),
    ('cylinder', FRAME, RING + [(0, 0, 10, 5, 5)]),
    ('bspline', FRAME, FOUR + [(0, 0, 12, 6, 6, 30)]),
    ('cylinder', FRAME, grid([-28, 0, 28], [-16], 7) + [(-18, 15, 13, 6, 6, -20), hole(22, 12, 9)]),
    ('sphere', FRAME, [hole(-30, -15, 5), hole(-20, 14, 9), (4, -10, 16, 6, 6, 28), hole(27, 15, 6)]),
    ('cylinder', FRAME, [(-22, 0, 7, 18, 7, 20), (22, 0, 7, 18, 7, -20), hole(0, -11, 6)]),
    ('bspline', FRAME, [hole(-31, -13, 5), hole(-31, 12, 6), (0, 0, 15, 11, 5, 15), hole(31, -13, 5), hole(30, 14, 7)]),
]


def circuit(number, radius, phase=0, rx=30, ry=20):
    angles = [2 * math.pi * i / number + math.radians(phase) for i in range(number)]
    return [hole(rx * math.cos(a), ry * math.sin(a), radius) for a in angles]


BOLT = circuit(8, 5)
RACE = circuit(7, 5, 15)
CURVE = [hole(-32, -12, 5), hole(-17, 5, 6), hole(0, 14, 7), hole(17, 5, 6), hole(32, -12, 5)]
HONEY = grid([-30, -10, 10, 30], [-19, 19], 5) + grid([-20, 0, 20], [0], 5)
CHANNEL = [(-27, -13, 10, 5, 5, -25), (0, -17, 9, 5, 5), (27, -13, 10, 5, 5, 25),
           (-23, 11, 11, 5, 5, 15), (3, 15, 12, 5, 5), (29, 11, 10, 5, 5, -30)]
CROWNS = [
    ('cylinder', FRAME, BOLT),
    ('sphere', FRAME, BOLT + [hole(0, 0, 9)]),
    ('bspline', FRAME, BOLT + [(0, 0, 14, 6, 6, 15)]),
    ('sphere', FRAME, RACE),
    ('cylinder', FRAME, RACE + [hole(1, 0, 8)]),
    ('bspline', FRAME, circuit(9, 4, 10) + [(0, 0, 11, 6, 5, -25)]),
    ('cylinder', FRAME, CURVE),
    ('bspline', FRAME, CURVE + [(0, -12, 15, 5, 5)]),
    ('sphere', FRAME, HONEY),
    ('cylinder', FRAME, HONEY),
    ('bspline', FRAME, CHANNEL),
    ('sphere', FRAME, CHANNEL),
]



# Open slots are punched through the perimeter. The closed holes remain separate loops.
NOTCH = (0, 29, 8, 24, 8)
HIGH = [hole(-25, 16, 7), hole(25, 16, 7)]
LOW = [hole(-25, -16, 7), hole(25, -16, 7)]
GATE = [NOTCH, (0, -29, 8, 19, 8)]
TEETH = [(-16, 29, 7, 24, 7), (16, 29, 7, 24, 7)]
FORKS = [
    ('cylinder', FRAME, [NOTCH] + HIGH + LOW),
    ('sphere', FRAME, [NOTCH] + HIGH + LOW),
    ('bspline', FRAME, [NOTCH] + HIGH + LOW),
    ('cylinder', FRAME, [NOTCH] + grid([-26, 0, 26], [-13], 7)),
    ('sphere', FRAME, [NOTCH] + HIGH + [(0, -13, 23, 7, 7)]),
    ('bspline', FRAME, [NOTCH] + [(-24, -4, 7, 17, 7, 12), (24, -4, 7, 17, 7, -12)]),
    ('cylinder', FRAME, GATE + PAIR),
    ('sphere', FRAME, GATE + HIGH + LOW),
    ('bspline', FRAME, GATE + HIGH + LOW),
    ('cylinder', FRAME, TEETH + grid([-25, 0, 25], [-13], 7)),
    ('sphere', FRAME, TEETH + grid([-31, 0, 31], [14], 5) + grid([-20, 20], [-13], 8)),
    ('bspline', FRAME, TEETH + [(0, -32, 8, 22, 8)] + [hole(-26, -13, 8), hole(26, -13, 8)]),
]


CAP = (0, 0, 37, 30, 11)
SMALL = grid([-21, 21], [-14, 14], 6)
TIPS = [hole(-21, 14, 6), hole(21, 14, 6)]
JAW = [(0, 28, 7, 21, 7)]
CONVEX = grid([-27, 27], [-17, 17], 8)
TALL = [(-26, 0, 8, 24, 8, 15), (26, 0, 8, 24, 8, -15)]
SLITS = [(0, 44, 9, 26, 9), (0, -42, 9, 23, 9)]
RIMS = [
    ('cone', CAP, JAW + SMALL),
    ('cone', CAP, JAW + TIPS + [(0, -13, 19, 6, 6)]),
    ('cone', CAP, JAW + [(0, -28, 7, 17, 7)] + SMALL),
    ('cone', CAP, [(0, 0, 10, 5, 5, -20)] + SMALL),
    ('cylinder', None, CONVEX),
    ('bspline', None, CONVEX + [(0, 0, 15, 6, 6, 16)]),
    ('sphere', None, CONVEX + [(0, 0, 13, 7, 7)]),
    ('cylinder', None, TALL + [hole(0, -6, 9)]),
    ('sphere', None, TALL + [hole(0, -6, 9)]),
    ('cylinder', None, SLITS + CONVEX),
    ('sphere', None, SLITS + CONVEX),
    ('bspline', None, SLITS + CONVEX),
]


SHIELD = (0, 0, 55, 39, 13)
BOLTS = grid([-37, 37], [-24, 24], 7)
THROAT = [(0, 35, 10, 26, 10), (0, -35, 10, 24, 10)]
HUB = [(0, 0, 20, 10, 8, 24)]
SLOTS = [(-33, 2, 8, 24, 8, 18), (33, -2, 8, 24, 8, 18)]
TRACK = [(-26, 19, 17, 7, 7, -12), (26, -19, 17, 7, 7, -12), hole(-35, -16, 10), hole(35, 16, 10)]
MID = [hole(-11, -11, 6), hole(11, 11, 6)]
GEAR = [hole(37 * math.cos(j * math.pi / 5), 25 * math.sin(j * math.pi / 5), 5) for j in range(10)]
FINGERS = [(-23, 38, 6, 25, 6), (0, 38, 6, 25, 6), (23, 38, 6, 25, 6)]
WEB = grid([-39, -13, 13, 39], [-24, 3], 6)
SADDLES = [
    ('saddle', SHIELD, BOLTS + HUB),
    ('wave', SHIELD, BOLTS + HUB),
    ('saddle', SHIELD, THROAT + BOLTS),
    ('wave', SHIELD, THROAT + BOLTS),
    ('saddle', SHIELD, SLOTS + grid([0], [-19, 0, 19], 6)),
    ('wave', SHIELD, SLOTS + grid([0], [-19, 0, 19], 6)),
    ('saddle', SHIELD, TRACK + MID),
    ('wave', SHIELD, TRACK + MID),
    ('saddle', SHIELD, GEAR + [(0, 0, 14, 7, 7, 25)]),
    ('wave', SHIELD, GEAR + [(0, 0, 14, 7, 7, 25)]),
    ('saddle', SHIELD, FINGERS + WEB),
    ('wave', SHIELD, FINGERS + WEB),
]


PANEL = (0, 0, 46, 34, 11)
ACCESS = [(0, 0, 23, 14, 6)]
SCREWS = grid([-35, 35], [-23, 23], 5)
COVER = SCREWS + grid([-12, 12], [-24, 24], 4)
SEAL = COVER + grid([-35, 35], [0], 5)
HINGES = [(-35, 0, 5, 11, 5), (35, 0, 5, 11, 5)]
OFFSET = [(-7, 0, 20, 13, 6, 12), (28, 1, 6, 13, 6, -12)]
WINDOW_BOLTS = [hole(-34, 21, 5), hole(-34, -22, 5), hole(-10, 23, 4), hole(3, -23, 5), hole(28, 24, 4), hole(28, -22, 4)]
DIVIDED = [(-16, 0, 10, 14, 5), (16, 0, 10, 14, 5)] + SCREWS + grid([0], [-24, 24], 5)
WINDOWS = [
    ('cylinder', PANEL, ACCESS + SCREWS),
    ('sphere', PANEL, ACCESS + SCREWS),
    ('bspline', PANEL, ACCESS + COVER),
    ('sphere', PANEL, ACCESS + COVER),
    ('cylinder', PANEL, ACCESS + SEAL),
    ('sphere', PANEL, ACCESS + SEAL),
    ('bspline', PANEL, ACCESS + COVER + HINGES),
    ('cylinder', PANEL, ACCESS + COVER + HINGES),
    ('cylinder', PANEL, OFFSET + WINDOW_BOLTS),
    ('sphere', PANEL, OFFSET + WINDOW_BOLTS),
    ('bspline', PANEL, DIVIDED),
    ('sphere', PANEL, DIVIDED),
]


BELT = (0, 0, 46, 34, 11)
CHEEKS = grid([-35, 35], [-22, 22], 5)
OVAL = [(0, 0, 22, 10, 10, 14)] + CHEEKS
INLETS = [(-19, 0, 6, 14, 6, -23), (19, 0, 6, 14, 6, 23)] + CHEEKS + grid([0], [-17, 15], 5)
DRAIN = [(0, 33, 6, 20, 6), (0, -33, 6, 20, 6)]
VANES = [(-23, 0, 6, 17, 6, -25), (23, 0, 6, 17, 6, -25)]
RING_HOLES = [hole(32*math.cos(j*math.pi/6), 22*math.sin(j*math.pi/6), 4) for j in range(12)]
COUPLING = [(0, 0, 16, 8, 8)] + RING_HOLES
OFFSET_RACK = grid([-34, -11, 12, 35], [-23, 23], 5) + [(-46, 0, 21, 6, 6), (46, 0, 21, 6, 6)]
LOUVRES = [(x, 0, 4, 12, 4, 22) for x in (-12, 0, 12)]
TRIPLE = [(x, 0, 6, 12, 5) for x in (-24, 0, 24)] + grid([-36, -12, 12, 36], [-24, 24], 5)
TORI = [(kind, BELT, apertures)
            for apertures in (OVAL, INLETS, DRAIN + VANES + CHEEKS, COUPLING, OFFSET_RACK + LOUVRES, TRIPLE)
            for kind in ('outer', 'inner')]


# The rim is cut in projection and each opening along the local surface normal.
WRAP = (0, 0, 42, 31, 9)
LUGS = grid([-34, 34], [-21, 21], 5)
ARC_ROW = grid([-34, -17, 0, 17, 34], [-18, 18], 5)
PORTHOLE = [(0, 0, 21, 10, 7, 17)]
CHEVRON = [(-19, 0, 5, 14, 5, -28), (19, 0, 5, 14, 5, 28)]
DRAINAGE = [(0, 30, 5, 18, 5), (0, -30, 5, 18, 5)]
ARMS = [(-18, 0, 4, 14, 4, -15), (18, 0, 4, 14, 4, 15)]
BRIDGES = [(-9, 0, 5, 11, 5, 14), (9, 0, 5, 11, 5, 14)]
LATCHES = [(-41, 0, 17, 6, 6), (41, 0, 17, 6, 6)]
SPIGOTS = grid([-33, -11, 11, 33], [-21, 21], 5)
WAVE_SLOTS = [(u, 0, 4, 10, 4, 20) for u in (-26, -13, 0, 13, 26)]
PLATES = [ARC_ROW, LUGS + PORTHOLE + grid([-13, 13], [-23, 23], 4),
          LUGS + CHEVRON + grid([0], [-14, 14], 6),
          LUGS + DRAINAGE + ARMS + grid([-34, 34], [0], 5),
          SPIGOTS + LATCHES + BRIDGES, SPIGOTS + WAVE_SLOTS]
RADIAL = [(kind, WRAP, apertures) for apertures in PLATES for kind in ('barrel', 'dome')]



# Toroidal faces with individual tool directions and optional off-normal drilling.
CASING = (0, 0, 46, 34, 11)
PINS = grid([-35, 35], [-23, 23], 5)
RACK = grid([-35, -12, 12, 35], [-23, 23], 5)
SKEW = [(u, v, 4, 4, 4, 0, 24 if u * v > 0 else -24) for u in (-34, -17, 0, 17, 34) for v in (-21, 21)]
BOLT_RING = [hole(32*math.cos(j*math.pi/7), 23*math.sin(j*math.pi/7), 4) for j in range(14)]
SLIDE = [(0, 0, 19, 9, 8, 8, -15)]
NOZZLES = [(x, 0, 5, 12, 5, 8, 18 if x < 0 else -18) for x in (-19, 19)]
GILLS = [(x, 0, 4, 11, 4, 18, 8) for x in (-28, -14, 0, 14, 28)]
FORK_MOUTHS = [(0, -33, 6, 18, 6), (0, 33, 6, 18, 6)]
WINGS = [(x, 0, 5, 15, 5, 16, -12) for x in (-19, 19)]
DETENTS = [(-43, 0, 16, 5, 5), (43, 0, 16, 5, 5)]
CENTRE = [(x, 0, 4, 11, 4, -15, 9) for x in (-13, 0, 13)]
DRILLS = [SKEW + SLIDE, RACK + NOZZLES + [hole(0, 0, 7)], BOLT_RING + SLIDE, RACK + GILLS,
          PINS + FORK_MOUTHS + WINGS + grid([-35, 35], [0], 5), DETENTS + RACK + CENTRE]
MANIFOLD = [(kind, CASING, apertures) for apertures in DRILLS for kind in ('manifold_outer', 'manifold_inner')]


# A smooth shaft and one or two rows of rotated openings on warped shells.
ROTOR = hole(0, 0, 39)


def distribute(n, radius, length, width, angle, offset=0):
    profiles = []
    for i in range(n):
        bearing = offset + 360*i/n
        theta = math.radians(bearing)
        x, y = radius*math.cos(theta), radius*math.sin(theta)
        profiles.append((x, y, length, width, width, angle + bearing))
    return profiles


SHAFT = [hole(0, 0, 9)]
SPOKES = SHAFT + distribute(8, 24, 10, 4, 17)
BLADES = SHAFT + distribute(11, 25, 9, 3.5, 28, 8)
TANGENTS = [hole(0, 0, 16)] + distribute(9, 27, 7, 4, 88, 10)
SPLIT_ROW = [hole(1, -1, 7)] + distribute(6, 16, 5, 3, 10, 8) + distribute(12, 31, 4, 4, 0, 23)
SKEW_VANES = [hole(0, 0, 7)] + distribute(7, 19, 7, 3.5, 30) + distribute(7, 32, 4, 4, 0, 25)
HONEYCOMB = [hole(0, 0, 6)] + distribute(7, 15, 3.5, 3.5, 0, 12) + distribute(14, 30, 4, 4, 0)
PATTERNS = [SPOKES, BLADES, TANGENTS, SPLIT_ROW, SKEW_VANES, HONEYCOMB]
ROTORS = [(kind, ROTOR, shapes) for shapes in PATTERNS for kind in ('saddle', 'wave')]


# The circular outline is cut first, then each tool follows its own surface normal.
def offset_ring(n, radius, length, width, angle, offset, dx, dy):
    return [(x+dx, y+dy, a, b, r, turn) for x, y, a, b, r, turn in distribute(n, radius, length, width, angle, offset)]


DISC = hole(0, 0, 36)
ECCENTRIC = [hole(2.5, -2, 8)] + offset_ring(9, 22, 8, 3.5, 23, 7, -1, 0.6)
LOUVRED = [hole(-2.2, 1, 11)] + distribute(10, 23, 6, 3.5, 73, 8)
ALTERNATE = [hole(0, 0, 7)] + distribute(6, 21, 9.5, 3.5, -25, 0) + distribute(6, 26, 4, 4, 0, 30)
DOUBLE_ROW = [hole(1, -0.5, 6)] + distribute(5, 15, 5, 3, 10, 13) + distribute(10, 28, 4, 4, 0, 31)
SCALLOPED = [hole(0, 0, 9)] + distribute(8, 22, 7, 4, 13, 0) + distribute(4, 35, 7, 4, 0, 22.5)
KEYED = [(1, 0, 9, 6, 5, 30)] + distribute(6, 17, 5, 3, 35, 5) + distribute(12, 29, 4, 3, -23, 20)
IMPELLER_ROWS = [ECCENTRIC, LOUVRED, ALTERNATE, DOUBLE_ROW, SCALLOPED, KEYED]
IMPELLERS = [(kind, DISC, openings) for openings in IMPELLER_ROWS for kind in ('barrel', 'dome')]


# The recesses are cut parallel to the disc axis. Drill the holes normal to the skin.
def drill_ring(count, distance, radius, phase):
    holes = []
    for i in range(count):
        theta = math.radians(phase + 360*i/count)
        holes.append(hole(distance*math.cos(theta), distance*math.sin(theta), radius))
    return holes


LOBE_ROWS = [
    ((4, 36, 5, 45), [hole(0, 0, 7)] + drill_ring(4, 21, 4.5, 0)),
    ((5, 36, 6, 36), [hole(1, -0.5, 7)] + drill_ring(5, 23, 5.5, 0)),
    ((6, 35, 6, 0), [hole(0, 0, 5)] + drill_ring(3, 13, 3.5, 0) + drill_ring(6, 24, 5, 30)),
    ((7, 35, 8, 0), [hole(0, 0, 5)] + drill_ring(7, 14, 3.5, 180/7) + drill_ring(7, 26, 5.5, 180/7)),
    ((8, 36, 7, 0), [hole(1, -1, 6)] + drill_ring(8, 22, 4.5, 0) + drill_ring(8, 28, 4.75, 22.5)),
    ((9, 35, 8, 0), [hole(2, -1, 8)] + drill_ring(9, 21.5, 4.5, 0) + drill_ring(9, 28, 4.75, 20)),
]
LOBES = [(kind, scallops, drills) for scallops, drills in LOBE_ROWS for kind in ('barrel', 'dome')]


# Oblique through-slots on the inside and outside of a torus, with axial scallops.
def flange_ports(count, radius, length, width, yaw, tilt, phase=0):
    holes = []
    for j in range(count):
        theta = phase + 360*j/count
        angle = math.radians(theta)
        holes.append((radius*math.cos(angle), radius*math.sin(angle), length, width, width,
                      theta+yaw, tilt if j%2 == 0 else -tilt))
    return holes


def recesses(count, radius, width, phase=0):
    return [(x, y, a, b, r, angle, 0, True) for x, y, a, b, r, angle, tilt
            in flange_ports(count, radius, width, width, 45, 0, phase)]


FLANGE_ROWS = [
    recesses(4, 36, 7, 45) + [(1, -1, 10, 6, 6, 23, 12)] + flange_ports(8, 21, 4, 4, 0, 15),
    recesses(5, 35, 7) + [hole(0, 0, 7)] + flange_ports(5, 21, 9, 3.8, 22, 14, 36),
    recesses(6, 35, 6) + [hole(-1, 0, 7)] + flange_ports(6, 15, 5, 3, 83, 14) + flange_ports(6, 26, 4, 4, 0, 15, 30),
    recesses(7, 35, 7) + [(0, 0, 7, 5, 5, 15, -20)] + flange_ports(7, 16, 3.5, 3.5, 0, 18)
        + flange_ports(7, 26, 6, 3.5, 20, -14, 180/7),
    recesses(8, 35.5, 6.5) + [hole(0, 0, 6)] + flange_ports(8, 15.5, 4, 2.8, 24, 11)
        + flange_ports(8, 26, 5, 3.5, -12, 16, 22.5),
    recesses(9, 35, 6) + [hole(1, -1, 6)] + flange_ports(9, 16, 4.1, 2.8, 34, 15)
        + flange_ports(9, 26, 5.2, 3, 30, -18, 20),
]
FLANGES = [(kind, hole(0, 0, 36), drills) for drills in FLANGE_ROWS for kind in ('manifold_outer', 'manifold_inner')]

# Curved maintenance covers. The probes vary the number and orientation of the fasteners,
# corner radii, louvres and the depth of the cut-outs in the outer contour.
COVER = (0, 0, 55, 39, 12)
FASTENERS = grid([-45, 45], [-29, 29], 4)
UPPER_RAIL = grid([-25, -5, 15, 32], [30], 3.8)
LOWER_RAIL = grid([-32, -15, 5, 25], [-30], 3.8)
LONG_RAILS = grid([-24, 0, 24], [-30, 30], 4)
HANDLES = [(-46, 0, 13, 4, 4, 86), (46, 0, 13, 4, 4, 94)]
LATCHES = [(-54, 4, 11, 5, 5, 10), (54, -4, 11, 5, 5, 10)]
CROSS_KEYS = [(-11, 40, 10, 4, 4, 78), (11, -40, 10, 4, 4, 78)]
HINGES = [(-54, y, 12, 4, 4) for y in (-14, 14)] + [(54, y, 10, 5, 5) for y in (-16, 16)]
PAIRED_PORTS = [(-21, -2, 14, 18, 8, 8), (20, 2, 12, 17, 7, -13)]
SLATS = [(x, y, 13, 3.5, 3.5, 67) for x, y in [(-31, -3), (-16, -1), (-1, 1), (14, 3), (29, 5)]]
COVER_ROWS = [
    FASTENERS + LONG_RAILS + HANDLES + [(-1, 1, 33, 17, 8, -6)],
    FASTENERS + LONG_RAILS + HANDLES + PAIRED_PORTS + [hole(0, -11, 3.5), hole(0, 10, 3.5)],
    FASTENERS + LONG_RAILS + LATCHES + SLATS,
    FASTENERS + grid([-28, 29], [-30, 30], 4) + LATCHES + CROSS_KEYS + PAIRED_PORTS + [hole(0, 0, 5)],
    FASTENERS + LONG_RAILS + HINGES + [(-22, 0, 12, 18, 7, 5), (21, 0, 13, 16, 7, -7)] + grid([0], [-14, 0, 14], 4),
    FASTENERS + UPPER_RAIL + LOWER_RAIL + HINGES + SLATS + grid([-45, 45], [0], 4),
]
COVERS = [(kind, COVER, openings) for openings in COVER_ROWS for kind in ('saddle', 'wave')]


# Cylindrical and spherical heat shields with staggered radial vents.
SHIELD_PORTS = [
    [hole(0, 0, 7)] + distribute(7, 16, 4.7, 2.8, 24) + distribute(14, 28, 3.2, 3.2, 0, 13),
    [hole(0, 0, 6)] + distribute(8, 16, 3.1, 3.1, 0, 7) + distribute(16, 28, 3.1, 3.1, 0, 18),
    [hole(0, 0, 7)] + distribute(8, 16, 4.8, 2.8, -24, 11) + distribute(16, 28, 4.2, 2.7, 20, 0),
    [hole(1, -1, 6)] + distribute(9, 16, 4.6, 2.8, 25, 4) + distribute(18, 28, 2.9, 2.9, 0, 14),
    [hole(0, 0, 7)] + distribute(10, 16, 4.5, 2.6, 18) + distribute(20, 28, 3.9, 2.5, -21, 9),
    [hole(0, 0, 5)] + distribute(6, 12, 3, 2.3, 20) + distribute(12, 20, 3, 2.2, 42, 15)
        + distribute(18, 29, 3.7, 2.5, 15, 10),
]
SHIELDS = [(kind, DISC, openings) for openings in SHIELD_PORTS for kind in ('barrel', 'dome')]

# Tilted through-ports in a toroidal face, on staggered rings with and without rim recesses.
JET_ROWS = [
    [hole(-1, 0, 6)] + flange_ports(8, 15, 4.7, 2.8, 24, 21, 8) + flange_ports(16, 28, 4.1, 2.7, -15, 18, 19.25),
    recesses(8, 35, 4.5, 11.25) + [hole(0, 0, 6)] + flange_ports(8, 15, 4.5, 2.5, -24, 15, 11.25)
        + flange_ports(16, 26, 3.8, 2.9, 17, -15),
    recesses(9, 35, 4.5) + [hole(0, 0, 6)] + flange_ports(9, 15, 4.7, 2.5, 11, 12)
        + flange_ports(18, 26, 3.7, 2.6, -16, -14, 10),
    [hole(0, 0, 6)] + flange_ports(10, 15, 4.6, 2.4, -10, 16, 6)
        + flange_ports(20, 28, 4.3, 2.4, 17, -17, 15),
    recesses(10, 35, 4) + [hole(0, 0, 6)] + flange_ports(10, 15, 4, 2.6, 20, 18, 18)
        + flange_ports(20, 26, 3.7, 2.7, -12, -15, 9),
    [hole(0, 0, 5)] + flange_ports(6, 12, 3.3, 2.3, 28, 14, 11) + flange_ports(12, 20, 3, 2.3, 28, -15, 26)
        + flange_ports(18, 29, 3.6, 2.5, 28, 14, 1),
]
JETS = [(kind, hole(0, 0, 36), drills) for drills in JET_ROWS for kind in ('manifold_outer', 'manifold_inner')]

def arc_slots(count, radius, length_deg, width, phase=0, x=0, y=0):
    return [(x, y, radius, length_deg / 2, width / 2, phase + 360*i/count, 0, False, 'arc')
            for i in range(count)]


# Changing the angular span bends the medial line through and then beyond the aperture.
ARC_ROWS = [
    (hole(0, 0, 36), [hole(0, 0, 8)] + arc_slots(3, 22, 48, 8, 12)),
    (hole(0, 0, 36), [hole(1, -1, 8)] + arc_slots(3, 22, 86, 7, 18)
        + flange_ports(3, 24, 3.2, 3.2, 0, 8, 78)),
    (hole(0, 0, 36), [hole(0, 0, 7)] + arc_slots(2, 20, 138, 8, 9)
        + flange_ports(2, 21, 4, 3.2, 0, 9, 99) + flange_ports(6, 30, 2.5, 2.5, 0, 0, 9)),
    (hole(0, 0, 36), [hole(0, 0, 6)] + arc_slots(4, 15, 47, 5, 7) + arc_slots(4, 27, 62, 6, 52)),
    (hole(0, 0, 36), [hole(0, 0, 6)] + arc_slots(5, 16, 26, 5, 12)
        + flange_ports(5, 17, 2.7, 2.4, 15, -12, 48) + arc_slots(10, 28, 17, 6, 3)),
    (hole(0, 0, 36), [hole(0, 0, 6)] + arc_slots(3, 14, 76, 5.5, 10)
        + arc_slots(6, 24, 34, 5, 43) + flange_ports(12, 31, 2.6, 2.5, 0, 15, 4)
        + recesses(6, 36, 3.5, 19)),
]
ARCS = [(kind, outer, openings) for outer, openings in ARC_ROWS for kind in ('manifold_outer', 'manifold_inner')]


# Intentionally offset the different rows from one another and the hub.
ECCENTRIC_ROWS = [
    [hole(-2, 1, 7)] + arc_slots(4, 22, 49, 7, 16, 2.4, -1.6),
    [hole(2, 0, 7)] + arc_slots(5, 21, 24, 5.4, 14, -1.8, 1.6)
        + flange_ports(5, 22, 2.6, 2.6, 0, 0, 50),
    arc_slots(4, 18, 48, 6, 9, 1, -2) + flange_ports(12, 29, 2.8, 2.8, 0, 0, 9),
    [hole(-1, -1, 6)] + arc_slots(5, 15, 41, 5, 18, 1.5, 0)
        + arc_slots(7, 27, 30, 5.5, 3, -1.7, 1.2),
    [hole(0, 1, 6)] + arc_slots(4, 15, 52, 5, 16, -1, 2)
        + arc_slots(8, 26, 14, 4.5, 11, 1, -1) + flange_ports(8, 26, 2.2, 2.1, 5, 0, 33.5)
        + recesses(8, 36, 3.2, 33.5),
    [hole(0, -1, 5)] + arc_slots(4, 12, 46, 4.5, 4, 0.9, 0.7)
        + arc_slots(8, 21, 23, 4.5, 26.5, -0.8, -0.5) + flange_ports(16, 30, 2.4, 2.4, 0, 0, 4)
        + recesses(8, 36, 3.0, 15.25),
]
ECCENTRIC = [(kind, hole(0, 0, 36), row) for row in ECCENTRIC_ROWS for kind in ('barrel', 'dome')]


# Curved slot banks on rectangular shells with two different principal curvatures.
MID_KEYS = [(0, y, 10, 4.5, 4.5, 90) for y in (-40, 40)]


def bank(x, y, count, distance, angle, width, phase, bore):
    return [hole(x, y, bore)] + arc_slots(count, distance, angle, width, phase, x, y)


BANK_ROWS = [
    FASTENERS + HANDLES + bank(0, 0, 3, 21, 64, 7, 12, 8),
    FASTENERS + LATCHES + bank(-1, 1, 4, 23, 50, 7, 16, 8) + grid([-26, 26], [-26, 26], 3.2),
    FASTENERS + bank(-24, 0, 3, 17, 72, 6, 8, 6) + bank(24, 0, 3, 17, 72, 6, -8, 6),
    FASTENERS + MID_KEYS + bank(-25, 2, 4, 17, 45, 6, 13, 6) + bank(25, -2, 5, 18, 38, 6, 22, 6),
    FASTENERS + MID_KEYS + grid([-24, 24], [-29, 29], 3) + bank(-25, 1, 3, 18, 78, 5.5, 20, 7)
        + bank(25, -1, 3, 18, 78, 5.5, 40, 7) + [hole(0, 0, 3.2)],
    FASTENERS + LATCHES + MID_KEYS + [s for x in (-19, 19) for y in (-16, 16)
                                  for s in bank(x, y, 3, 11, 65, 4, 0 if x * y > 0 else 60, 4)]
]
BANKS = [(kind, COVER, row) for row in BANK_ROWS for kind in ('saddle', 'wave')]


# Torus panels with tilted bores through groups of curved slots.
ELBOW = (0, 0, 51, 36, 12)
CLAMPS = [(x, y, 3.2, 3.2, 3.2, 0, 19 if x*y > 0 else -19) for x in (-41, 41) for y in (-25, 25)]
KEYS = [(x, y, 9.5, 4, 4, angle, 0, True) for x, y, angle in
        [(-50, 0, 8), (50, 0, -8), (0, 36, 93), (0, -36, 87)]]


def tilted_bank(x, y, count, distance, angle, width, phase, bore, tilt):
    return [(x, y, bore, bore, bore, 0, tilt)] + arc_slots(count, distance, angle, width, phase, x, y)


ELBOW_ROWS = [
    CLAMPS + KEYS[:2] + tilted_bank(-2, 1, 4, 22, 52, 6, 8, 8, 24),
    CLAMPS + KEYS + tilted_bank(0, 0, 5, 17, 44, 5, 0, 6, -21)
        + [(x, 0, 13, 3.2, 3.2, 78 if x < 0 else 102, 14) for x in (-31, 31)],
    CLAMPS + KEYS[2:] + tilted_bank(-23, 1, 3, 16, 68, 6, 12, 6, 20)
        + tilted_bank(23, -1, 4, 16, 48, 6, 18, 6, -20),
    CLAMPS + KEYS[2:] + tilted_bank(-23, 0, 5, 16, 40, 6, 12, 6, -22)
        + tilted_bank(23, 0, 6, 16, 30, 5.5, 18, 6, 22)
        + grid([-23, 23], [-27, 27], 3),
    CLAMPS + KEYS + [s for x in (-19, 19) for y in (-15, 15)
                    for s in tilted_bank(x, y, 3, 10.5, 66, 4, 5 if x*y > 0 else 55, 4, 17 if x > 0 else -17)],
    CLAMPS + KEYS + [s for x in (-20, 20) for y in (-15, 15)
                    for s in tilted_bank(x, y, 4, 10.5, 41, 4.5, 14 if x*y > 0 else 31, 4, 22 if y > 0 else -22)]
        + [(0, 0, 7.5, 3.5, 3.5, 90, 14)]
]
ELBOWS = [(kind, ELBOW, row) for row in ELBOW_ROWS for kind in ('manifold_outer', 'manifold_inner')]


CONE_ROWS = [
    CLAMPS + KEYS[:2] + tilted_bank(-3, 0, 3, 20, 91, 6, 9, 8, 24)
        + [(x, y, 4, 4, 4, 0, -23) for x in (-34, 30) for y in (-10, 10)],
    CLAMPS + KEYS + tilted_bank(-20, 0, 3, 14, 79, 6, 22, 6, 17)
        + tilted_bank(20, 0, 5, 15, 44, 5, 7, 5, -24)
        + grid([-20, 20], [-26, 26], 3.5),
    CLAMPS + KEYS[:2] + tilted_bank(-1, 0, 4, 13, 51, 5, 22, 5, 22)
        + arc_slots(7, 26, 33, 6, 2, 1, -2) + grid([-36, 36], [-11, 11], 3),
    CLAMPS + KEYS[2:] + tilted_bank(-22, 0, 3, 10, 68, 4, 0, 4, 22)
        + arc_slots(6, 19, 38, 4.5, 30, -22, 0)
        + tilted_bank(22, 0, 4, 10, 52, 4, 12, 4, -19)
        + arc_slots(7, 19, 32, 4.5, 10, 22, 0),
    CLAMPS + KEYS[:2] + tilted_bank(0, 0, 3, 10, 73, 4, 0, 4, 20)
        + arc_slots(5, 19, 47, 4.5, 30) + arc_slots(8, 29, 29, 5, 5)
        + grid([-36, 36], [-12, 12], 3.5),
    CLAMPS + KEYS[:2] + tilted_bank(0, 0, 4, 10, 47, 4, 17, 4, -25)
        + arc_slots(7, 19.5, 30, 4.5, 25, 1, 0) + arc_slots(11, 29, 20, 4.5, 0, -1, 0)
        + [(x, y, 3, 3, 3, 0, 25) for x in (-37, 37) for y in (-14, -5, 5, 14)]
]
CLIPPED = [(kind, ELBOW, row) for row in CONE_ROWS for kind in ('shallow_clip', 'steep_clip')]
TAPERS = [(kind, ELBOW, row) for row in CONE_ROWS for kind in ('shallow_full', 'steep_full')]


def write_faces(name, features, arc=72.0, scalloped=False):
    output = os.path.join(OUT, name + '.brep')
    with tempfile.TemporaryDirectory(prefix='round_', dir=OUT) as staging:
        paths = []
        for i, (kind, outer, openings) in enumerate(features):
            Gmsh.Clear()
            face = make_surface(kind, arc)
            if scalloped:
                face = trim(face, make_tool(kind, DISC, True))
                for j, notch in enumerate(drill_ring(*outer)):
                    angle = outer[3] + 360*j/outer[0]
                    before = OCC.GetMass(2, face, 0.0)
                    face = trim(face, make_tool(kind, notch + (angle + 45,), False, False))
                    assert OCC.GetMass(2, face, 0.0) < before - 1
            elif outer:
                face = trim(face, make_tool(kind, outer, True))
            for opening in openings:
                if len(opening) == 9 and opening[8] == 'arc':
                    face = trim(face, make_tool(kind, opening, False, False))
                elif len(opening) == 8 and opening[7]:
                    face = trim(face, make_tool(kind, opening[:7], False, False))
                else:
                    face = trim(face, make_tool(kind, opening, False))
            edges, points = keep_only_face(face)
            print(i, kind, edges, points, OCC.GetMass(2, face, 0.0), flush=True)
            assert len(OCC.GetEntities(2)) == 1 and len(OCC.GetEntities(3)) == 0
            path = os.path.join(staging, str(i) + '.brep')
            Gmsh.Write(path)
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
        os.replace(combined, output)


Gmsh.Initialize()
try:
    Gmsh.Option.SetNumber('General.Terminal', 0)
    write_faces('curved_round_profiles', FEATURES)
    write_faces('curved_perforations', PERFORATIONS)
    write_faces('curved_dense_arrays', DENSE)
    write_faces('curved_clusters', CLUSTERS)
    write_faces('curved_crowns', CROWNS)
    write_faces('curved_forks', FORKS)
    write_faces('curved_rims', RIMS)
    write_faces('curved_saddles', SADDLES)
    write_faces('curved_windows', WINDOWS)
    write_faces('curved_tori', TORI)
    write_faces('curved_radial', RADIAL)
    write_faces('curved_manifold', MANIFOLD)
    write_faces('curved_rotors', ROTORS)
    write_faces('curved_impellers', IMPELLERS, 54.0)
    write_faces('curved_lobes', LOBES, 54.0, True)
    write_faces('curved_flanges', FLANGES)
    write_faces('curved_covers', COVERS)
    write_faces('curved_shields', SHIELDS, 54.0)
    write_faces('curved_jets', JETS)
    write_faces('curved_arcs', ARCS)
    write_faces('curved_eccentric', ECCENTRIC, 54.0)
    write_faces('curved_banks', BANKS)
    write_faces('curved_elbows', ELBOWS)
    write_faces('curved_clipped', CLIPPED)
    write_faces('curved_tapers', TAPERS)
finally:
    Gmsh.FinalizeAll()
print('TEST PASSED', flush=True)
