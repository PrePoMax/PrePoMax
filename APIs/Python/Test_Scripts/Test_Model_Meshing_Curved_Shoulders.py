#PrePoMax Python Script
# Fifteen single-face shells from Models/Generators/Make_Curved_Shoulders.py. Check the patches
# actually used, the conformity of the assembled quadratic grid, and the original CAD surfaces.
#
# PrePoMax.com -f curved_shoulders.brep -u MM_TON_S_C --script Test_Model_Meshing_Curved_Shoulders.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

from collections import Counter
import math
from System.Reflection import BindingFlags
from System.Windows.Forms import Application

PATCHES = [2, 5, 4, 2, 5, 5, 7, 7, 7, 8, 9, 9, 9, 9, 11]
WINDOWS = [0, 0, 1, 0, 0, 0, 2, 4, 4, 4, 4, 6, 6, 6, 6]


def bernstein(t):
    return [(1-t)**3, 3*t*(1-t)**2, 3*t*t*(1-t), t**3]


def residual(index, point):
    x, y, z = point
    x -= 300 * index
    if index < 3:
        return math.hypot(x, y) - 80
    if index in (3, 4, 12):
        return math.hypot(x, y) - (80 - 0.3*z)
    if index in (5, 13):
        return math.sqrt(x*x + y*y + z*z) - 80
    heights = [(0, 14, 16, 2), (23, 46, 49, 21), (25, 49, 42, 18), (3, 15, 12, 0)]
    u, v = bernstein(x/130), bernstein(y/100)
    return z - 0.85 * sum(u[i]*v[j]*heights[i][j] for i in range(4) for j in range(4))


def check_grid(index, part, size):
    mesh = next(p for p in pmx.model.parts if p.name == part.name)
    xyz = dict(zip(map(int, mesh.get_node_ids()), map(list, mesh.get_node_coordinates())))
    data = pmx.model.elements.get_data()
    rows = {int(e): i for i, e in enumerate(data.ids)}
    conn = data.connectivity
    edges, incidence = Counter(), Counter()
    midsides = {}
    worst_cosine = 0.0
    worst_ratio = 1.0
    elements = list(mesh.get_element_ids())
    for element in elements:
        row = rows[int(element)]
        assert int(data.node_counts[row]) == 8
        start = int(data.offsets[row])
        cell = [int(conn[start+i]) for i in range(8)]
        assert len(set(cell)) == 8
        incidence.update(cell[:4])
        lengths = []
        for i in range(4):
            edge = tuple(sorted((cell[i], cell[(i+1) % 4])))
            edges[edge] += 1
            assert midsides.setdefault(edge, cell[4+i]) == cell[4+i]
            p, a, b = xyz[cell[i]], xyz[cell[(i+1) % 4]], xyz[cell[(i-1) % 4]]
            u, v = [a[j]-p[j] for j in range(3)], [b[j]-p[j] for j in range(3)]
            lengths.append(math.hypot(*u))
            cosine = abs(sum(x*y for x, y in zip(u, v))) / (math.hypot(*u)*math.hypot(*v))
            worst_cosine = max(worst_cosine, cosine)
        worst_ratio = max(worst_ratio, max(lengths)/min(lengths))
    assert max(edges.values()) == 2
    assert len(incidence) - len(edges) + len(elements) == 1 - WINDOWS[index]
    boundary = {n for edge, count in edges.items() if count == 1 for n in edge}
    assert all(count == 4 for n, count in incidence.items() if n not in boundary)
    error = max(abs(residual(index, xyz[node])) for node in incidence)
    print(part.name, size, len(elements), "quads, worst angle deviation", math.degrees(math.asin(worst_cosine)),
          "worst edge ratio", worst_ratio, "corner node surface error", error)
    assert error < 0.01 and worst_cosine < 0.28
    if WINDOWS[index] >= 4:
        assert worst_ratio < 2.5, (part.name, size, worst_ratio)


def check_curved_recovery():
    # Work in the development of an R80 cylinder. The rectangular holes are ordered
    # differently in the second layout, and the cylinder axis is tilted in space.
    import clr
    from System import Array, Boolean, Double, Int32, Object
    from System.Reflection import Assembly

    clr.AddReference("CaeMesh")
    assembly = Assembly.Load("CaeMesh")
    chart_type = assembly.GetType("CaeMesh.PatchChart")
    partition_type = assembly.GetType("CaeMesh.PatchPartition")
    instance = BindingFlags.Instance | BindingFlags.NonPublic
    constructor = chart_type.GetConstructors(instance)[0]
    build_grid = chart_type.GetMethod("BuildGrid", instance)
    split = partition_type.GetMethod("SplitShoulders", BindingFlags.Static | BindingFlags.NonPublic)
    vector = Array[Double]
    points = Array[vector]
    wire = Array[points]
    face = Array[wire]

    def make_chart(tilt):
        c, s = math.cos(tilt), math.sin(tilt)
        uv, xyz, triangles = [], [], []
        for j in range(33):
            v = 2.5*j
            for i in range(41):
                u = 2.5*i
                x, y = 80*math.cos(u/80), 80*math.sin(u/80)
                uv.append(vector([u, v]))
                xyz.append(vector([x*c-v*s, y, x*s+v*c]))
                if i < 40 and j < 32:
                    k = i+41*j
                    triangles.extend((Array[Int32]([k, k+1, k+42]), Array[Int32]([k, k+42, k+41])))
        chart = constructor.Invoke(Array[Object]([points(xyz), points(uv), Array[Array[Int32]](triangles)]))
        build_grid.Invoke(chart, Array[Object]([]))
        return chart

    def rectangle(x, y, w, h, hole, shift):
        vertices = [(x, y), (x+w, y), (x+w, y+h), (x, y+h)]
        if hole:
            vertices.reverse()
        vertices = vertices[shift:] + vertices[:shift]
        edges = []
        for a, b in zip(vertices, vertices[1:] + vertices[:1]):
            n = math.ceil(max(abs(b[0]-a[0]), abs(b[1]-a[1]))/2.5)
            edges.append(points([vector([a[k]+(b[k]-a[k])*i/n for k in range(2)]) for i in range(n+1)]))
        return wire(edges)

    windows = [(14, 24, 9, 12), (56, 25, 13, 9), (17, 55, 16, 14)]
    before_tilt = {}
    for tilt in (0, math.radians(37)):
        chart = make_chart(tilt)
        for shift in (0, 2):
            order = windows[shift:] + windows[:shift]
            loops = face([rectangle(0, 0, 100, 80, False, shift)] +
                         [rectangle(*window, True, shift) for window in order])
            plan = split.Invoke(None, Array[Object]([loops, chart, Boolean(False), Boolean(True)]))
            assert plan is not None, (tilt, shift)
            assert plan.MinQuality > 0.8, (tilt, shift, plan.MinQuality)
            assert abs(sum(region.Area for region in plan.Regions) - 7551) < 1E-5
            assert all(len(region.Holes) == 0 for region in plan.Regions)
            assert len(plan.Regions) == len(plan.Cuts) - 2
            cuts = tuple(sorted(tuple(sorted(tuple(round(float(v), 8) for v in plan.Graph.GetPoint(point))
                                             for point in (cut.Start, cut.End))) for cut in plan.Cuts))
            if tilt == 0:
                before_tilt[shift] = cuts
            else:
                assert cuts == before_tilt[shift], (tilt, shift)


check_curved_recovery()


form = next(f for f in Application.OpenForms if f.GetType().Name == "FrmMain")
output = form.GetType().GetField("_outputLines", BindingFlags.NonPublic | BindingFlags.Instance)
items = pmx.model.mesh.setup_items
parts = sorted(pmx.model.geometry.parts, key=lambda p: p.get_bounding_box()[0])
assert len(parts) == len(PATCHES)
for index, part in enumerate(parts):
    for size in (4, 7, 3):
        items.add_meshing_parameters("Size", pmx.create.selection_by_ids('geometry', 'parts', 'parts', [part.id]),
                                     relative_size=False, max_size=size, min_size=size/10)
        items.add_shell_gmsh("Shell", pmx.create.selection_by_ids('geometry', 'geometry', 'parts', [part.id]),
                             algorithm_recombine="QuadDominant")
        report = pmx.model.mesh.generate(part.name)
        assert not report[part.name], report[part.name]
        lines = list(output.GetValue(form))
        start = max(i for i, line in enumerate(lines) if line.rstrip().endswith("Create mesh: " + part.name))
        expected = "split into " + str(PATCHES[index]) + " curved patches."
        assert any(expected in line for line in lines[start:]), (part.name, size, expected)
        check_grid(index, part, size)
        items.remove(["Shell", "Size"])
print("TEST PASSED")
