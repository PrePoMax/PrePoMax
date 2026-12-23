#PrePoMax Python Script
#  PrePoMax.com -u MM_TON_S_C --script Test_Model_Meshing_Hybrid_Strips.py -g No -x Yes -w <dir>
#Expected process exit code 0.
# A local switch of a quad edge interrupts a regular strip. The end triangles represent
# an unstructured neighbour and must remain connected to the same CAD boundary nodes.
from collections import Counter
import clr
clr.AddReference("CaeMesh")
from CaeMesh import SubmapMapping
from System import Array, Double, Int32, Object
from System.Collections.Generic import List
from System.Reflection import BindingFlags

assembly = clr.GetClrType(SubmapMapping).Assembly
recover = assembly.GetType("CaeMesh.PatchStripRecovery").GetMethod("Map", BindingFlags.Static | BindingFlags.NonPublic)


def test(sign, scale, disturb, opening=False):
    width, height = 16, 8
    outline = ([(i, 0) for i in range(width)] + [(width, j) for j in range(height)] +
               [(i, height) for i in range(width, 0, -1)] + [(0, j) for j in range(height, 0, -1)])
    loops = [outline]
    if opening:
        loops.append([(10, 4), (10, 5), (11, 5), (11, 4)])
    boundary = [p for loop in loops for p in loop]
    nodes = boundary + [(i, j) for i in range(1, width) for j in range(1, height) if (i, j) not in boundary]
    ids = {p: n for n, p in enumerate(nodes)}
    coords = []
    for i, j in nodes:
        y = j
        if disturb and i == 7 and j in (3, 4):
            y += -0.35 if j == 3 else 0.35
        coords.append(Array[Double]([scale * (0.8 * i - 0.6 * y), sign * scale * (0.6 * i + 0.8 * y)]))
    cells = []
    for i in range(width):
        for j in range(height):
            if opening and (i, j) == (10, 4):
                continue
            a, b, c, d = ids[i, j], ids[i + 1, j], ids[i + 1, j + 1], ids[i, j + 1]
            if (i, j) == (0, 0):
                cells.extend([[a, b, c], [c, d, a]])
            elif disturb and (i, j) == (6, 3):
                cells.extend([[a, b, ids[i + 2, j], ids[i + 2, j + 1]], [a, ids[i + 2, j + 1], c, d]])
            elif not disturb or (i, j) != (7, 3):
                cells.append([a, b, c, d])
    incident = Array[List[Int32]]([List[Int32]() for _ in nodes])
    for k, cell in enumerate(cells):
        for n in cell:
            incident[n].Add(k)
    rings = List[List[Int32]]()
    for loop in loops:
        rings.Add(List[Int32](Array[Int32]([ids[p] for p in loop])))
    args = Array[Object]([Array[Array[Double]](coords), Array[Array[Int32]]([Array[Int32](c) for c in cells]),
                          Int32(len(boundary)), rings, incident, Double(sign)])
    changed = recover.Invoke(None, args)
    xyz = [tuple(p) for p in args[0]]
    mesh = [list(c) for c in args[1]]
    assert xyz[:len(boundary)] == [tuple(p) for p in coords[:len(boundary)]]
    assert {n for c in mesh for n in c} == set(range(len(xyz)))
    assert sum(len(c) == 3 for c in mesh) == 2
    edges = Counter((c[k - 1], n) for c in mesh for k, n in enumerate(c))
    exterior = {(ids[loop[k - 1]], ids[p]) for loop in loops for k, p in enumerate(loop)}
    assert all(v == 1 for v in edges.values())
    assert {(a, b) for a, b in edges if (b, a) not in edges} == exterior
    for cell in mesh:
        for k, n in enumerate(cell):
            a, b, c = xyz[cell[k - 1]], xyz[n], xyz[cell[(k + 1) % len(cell)]]
            assert sign * ((b[0] - a[0]) * (c[1] - b[1]) - (c[0] - b[0]) * (b[1] - a[1])) > 0
    if not disturb:
        assert changed == 0 and mesh == cells
    elif not opening:
        assert changed == 1, changed
        assert all(len(c) == 4 for c in mesh if not any(n < len(boundary) for n in c))
        degrees = Counter(n for c in mesh for n in c)
        assert all(degrees[i] == 4 for i in range(len(boundary), len(xyz)) if i != ids[1, 1])


for sign, scale in [(1, 1.0), (-1, 0.01), (1, 200.0)]:
    test(sign, scale, False)
    test(sign, scale, True)
    test(sign, scale, True, True)
print("TEST PASSED")

