#PrePoMax Python Script
#  PrePoMax.com -u MM_TON_S_C --script Test_Model_Meshing_Patch_Row_Quality.py -g No -x Yes -w <dir>
#Expected process exit code 0.
# A rectangular lattice can be perfectly orthogonal yet have very uneven pitch.
# A cylindrical development is valid only on a continuous, constant-radius chart.
import math
import clr
clr.AddReference("CaeMesh")
from CaeMesh import SubmapMapping
from System import Activator, Array, Double, Int32, Object
from System.Reflection import BindingFlags

assembly = clr.GetClrType(SubmapMapping).Assembly
flags = BindingFlags.Static | BindingFlags.NonPublic
quality = assembly.GetType("CaeMesh.PatchLineSmoothing")
flow, = [m for m in quality.GetMethods(flags) if m.Name == "FlowCost" and len(m.GetParameters()) == 2]
rows = assembly.GetType("CaeMesh.GmshBoundaryRows")
radius = rows.GetMethod("CylinderRadius", flags)
face_type = rows.GetNestedType("RowFace", BindingFlags.NonPublic)
cells = Array[Array[Int32]]([Array[Int32]([i, i+1, i+6, i+5]) for i in range(20) if i % 5 < 4])


def points(x):
    return Array[Array[Double]]([Array[Double](p) for p in x])


def score(x, y, scale=1, sign=1):
    p = [(scale * (0.6*u - 0.8*v), sign * scale * (0.8*u + 0.6*v)) for v in y for u in x]
    return flow.Invoke(None, Array[Object]([points(p), cells]))


equal = list(range(5))
graded = [0, 0.2, 1, 2.5, 4]
assert abs(score(equal, equal)) < 1E-12
penalty = score(graded, equal)
assert penalty > 0.01
assert abs(score(equal, graded, 1E-3, -1) - penalty) < 1E-10
assert abs(score(graded[::-1], equal, 1000) - penalty) < 1E-10


def cylinder(r, seam=False, taper=False, periodic=False):
    face = Activator.CreateInstance(face_type, True)
    uv = [(0.23 * i + 0.1, 0.4 * j) for j in range(5) for i in range(5)]
    xyz = [(v, (r + int(taper) * v) * math.cos(u), (r + int(taper) * v) * math.sin(u)) for u, v in uv]
    if seam:
        uv = [(u if u < 0.5 else u - 2*math.pi, v) for u, v in uv]
    face_type.GetField("Uv").SetValue(face, points(uv))
    face_type.GetField("Xyz").SetValue(face, points(xyz))
    face_type.GetField("Elements").SetValue(face, cells)
    return radius.Invoke(None, Array[Object]([face, periodic]))


for r in (0.1, 1, 50):
    assert abs(cylinder(r) - r) < 1E-8
    assert cylinder(r, seam=True) == 0
    assert cylinder(r, taper=True) == 0
    assert abs(cylinder(r, seam=True, periodic=True) - r) < 1E-8
    assert cylinder(r, seam=True, taper=True, periodic=True) == 0


# Two distorted rows opposite one another, one crossing the parameter seam.
smooth = rows.GetMethod("SmoothCylinderCharts", flags)
n = 24
pairs = [(i, j) for j in (0, 6, 1, 2, 3, 4, 5) for i in range(n)]
index = {p: k for k, p in enumerate(pairs)}
quads = [Array[Int32]([index[i, j], index[(i+1) % n, j], index[(i+1) % n, j+1], index[i, j+1]])
         for j in range(6) for i in range(n)]
around = Array[Array[Int32]](quads)
pitch = 2 * math.pi / n
for offset in (0, 0.27, math.pi):
    uv = [((i*pitch + offset) % (2*math.pi), (j + (0.41 if i % 12 == 0 and j == 3 else 0))*pitch) for i, j in pairs]
    test = points(uv)
    assert smooth.Invoke(None, Array[Object]([test, around, Int32(2*n), Double(1.0)]))
    for k, (i, j) in enumerate(pairs):
        if k < 2*n:
            assert tuple(test[k]) == uv[k]
        if i % 12 == 0 and j == 3:
            assert abs(test[k][1]/pitch - j) < 0.4
        assert abs(test[k][0] - uv[k][0]) < pitch/2
print("TEST PASSED")

