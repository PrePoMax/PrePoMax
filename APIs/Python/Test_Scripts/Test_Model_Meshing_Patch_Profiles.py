#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
# Eleven perforated plates, narrow webs and a chamfered step from Models/Generators/Make_Patch_Profiles.py.
# Check the actual shell mesh, including the bore, tab, clearances and all window boundaries. On the tab
# measure bow in the four columns just outside the five-valent nodes, at both ends of each column.
#
# PrePoMax.com -f patch_profiles.brep -u MM_TON_S_C --script Test_Model_Meshing_Patch_Profiles.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

import math
from collections import Counter
import clr
clr.AddReference('CaeMesh')
from CaeMesh import GmshPatchMesher, SubmapFace
from System import Activator, Array, Boolean, Double, Int32, Object
from System.Collections.Generic import HashSet, List
from System.Reflection import BindingFlags


def check_window_partition():
    # With no mesh or edge counts available, four corners project in pairs onto two straight walls.
    planner = clr.GetClrType(GmshPatchMesher).Assembly.GetType("CaeMesh.PatchNeckPartition")
    split = planner.GetMethod("SplitWindow", BindingFlags.Static | BindingFlags.NonPublic)
    rectangle = [(0, 0), (16, 0), (16, 12), (0, 12)]
    opening = [(4, 3), (4, 9), (12, 9), (12, 3)]
    for scale, angle in [(1, 0), (2.5, 0.73), (0.25, -0.41)]:
        c, s = scale*math.cos(angle), scale*math.sin(angle)
        loops = []
        for loop in [rectangle, opening]:
            p = [Array[Double]([c*x-s*y+17, s*x+c*y-32]) for x, y in loop]
            loops.append(Array[Array[Array[Double]]]([Array[Array[Double]]([a, b]) for a, b in zip(p, p[1:]+p[:1])]))
        geometry = Array[Array[Array[Array[Double]]]](loops)
        tags = Array[Array[Int32]]([Array[Int32]([1, 2, 3, 4]), Array[Int32]([5, 6, 7, 8])])
        args = Array[Object]([Int32(1), geometry, tags, tags, Double(20), Int32(-1000)])
        pieces = split.Invoke(None, args)
        assert pieces is not None and len(pieces) == 4 and all(p.EdgeDirections is not None for p in pieces)
        cuts, walls = Counter(), Counter()
        for piece in pieces:
            nodes = list(piece.VertexNodeIds)
            for a, b, edge in zip(nodes, nodes[1:]+nodes[:1], piece.EdgeIds):
                if edge == -1:
                    assert min(a, b) < 0 and max(a, b) in tags[1]
                    cuts[tuple(sorted((a, b)))] += 1
                else:
                    walls[edge] += 1
        assert len(cuts) == 4 and set(cuts.values()) == {2}
        assert sorted(walls.values()) == [1]*6 + [3, 3]


def check_web_partition():
    # A thin frame has an offset shoulder near one corner and a perpendicular landing on the other side.
    planner = clr.GetClrType(GmshPatchMesher).Assembly.GetType("CaeMesh.PatchNeckPartition")
    split = planner.GetMethod("SplitWeb", BindingFlags.Static | BindingFlags.NonPublic)
    rim = [(0, 0), (12, 0), (12, 8), (14, 8), (14, 12), (9.75, 12), (9.75, 9),
           (0.8, 9), (0.8, 12), (-2, 12), (-2, 8), (0, 8)]
    window = [(1, 1), (1, 8), (11, 8), (11, 1)]
    for scale, angle, sign in [(1, 0, 1), (2.5, 0.73, -1), (0.25, -0.41, 1)]:
        c, s = scale*math.cos(angle), scale*math.sin(angle)
        loops, tags = [], []
        for offset, loop in [(1, rim), (21, window)]:
            p = [Array[Double]([sign*c*x-s*y+17, sign*s*x+c*y-32]) for x, y in loop][::sign]
            tags.append(Array[Int32](list(range(offset, offset+len(loop)))[::sign]))
            loops.append(Array[Array[Array[Double]]]([Array[Array[Double]]([a, b]) for a, b in zip(p, p[1:]+p[:1])]))
        geometry = Array[Array[Array[Array[Double]]]](loops)
        labels = Array[Array[Int32]](tags)
        args = Array[Object]([Int32(1), geometry, labels, labels, Double(20), Int32(0), Int32(-1000)])
        pieces = split.Invoke(None, args)
        assert pieces is not None and len(pieces) == 6
        cuts = Counter()
        for piece in pieces:
            nodes = list(piece.VertexNodeIds)
            for a, b, edge in zip(nodes, nodes[1:]+nodes[:1], piece.EdgeIds):
                if edge == -1:
                    cuts[tuple(sorted((a, b)))] += 1
        assert len(cuts) == 6 and set(cuts.values()) == {2}
        assert {(12, 22), (8, 22), (3, 23)}.issubset(cuts) and any(a < 0 and b == 7 for a, b in cuts)


def check_geometry_partition():
    # The planner receives only boundary coordinates and the integer layout of the face.
    planner = clr.GetClrType(GmshPatchMesher).Assembly.GetType("CaeMesh.SubmapGeometryPartition")
    flags = BindingFlags.Static | BindingFlags.NonPublic
    get_interfaces = planner.GetMethod("GetInterfaces", flags)
    set_points = planner.GetMethod("SetInterfacePoints", flags)
    rectangle = [(0, 0), (16, 0), (16, 10), (0, 10)]
    left_hole = [(3, 3), (3, 7), (6, 7), (6, 3)]
    right_hole = [(10, 3), (10, 7), (13, 7), (13, 3)]
    elbow = [(0, 0), (8, 0), (8, 3), (3, 3), (3, 8), (0, 8)]

    def cuts(outlines, angle=0, mirror=1, shift_hole=0, free_holes=False, neck=False):
        width = max(x for loop in outlines for x, _ in loop)
        height = max(y for loop in outlines for _, y in loop)
        row = width + 1
        logical, boundary, following, free = [], [], [], []
        edges = List[Array[Int32]]()
        node_ids = [-1] * (row * (height + 1))
        walls = set()
        c, s = math.cos(angle), math.sin(angle)
        for l, loop in enumerate(outlines):
            first = len(boundary)
            for k, (x, y) in enumerate(loop):
                bx, by = loop[(k + 1) % len(loop)]
                intervals = abs(bx-x) + abs(by-y)
                di, dj = (bx-x)//intervals, (by-y)//intervals
                start = len(boundary)
                for _ in range(intervals):
                    n = len(boundary)
                    logical.append((x, y))
                    px = x + (shift_hole if l == 2 else 0)
                    py = y + 0.07*(x-13)**2 if neck and y == height else y
                    boundary.append(Array[Double]([mirror*(c*px-s*py)+42, s*px+c*py-23]))
                    following.append(n+1)
                    free.append(l > 0 and free_holes)
                    node_ids[y*row+x] = n
                    if di == 0:
                        walls.add((x, min(y, y+dj)))
                    x, y = x+di, y+dj
                end = len(boundary) if k+1 < len(loop) else first
                edges.Add(Array[Int32](list(range(start, len(boundary))) + [end]))
            following[-1] = first
        cells = []
        for j in range(height):
            inside = False
            for i in range(width):
                if (i, j) in walls:
                    inside = not inside
                cells.append(inside)
                if inside and node_ids[j*row+i] == -1:
                    node_ids[j*row+i] = len(logical)
                    logical.append((i, j))
        points = Array.CreateInstance(Array[Double], len(logical))
        for n, point in enumerate(boundary):
            points[n] = point
        interfaces = get_interfaces.Invoke(None, Array[Object]([
            points, edges, Array[Int32]([i for i, _ in logical[:len(boundary)]]),
            Array[Int32]([j for _, j in logical[:len(boundary)]]), Array[Int32](following), Array[Boolean](free),
            Array[Int32](node_ids), Array[Boolean](cells), Int32(row), Int32(height)]))
        set_points.Invoke(None, Array[Object]([points, interfaces]))
        for line in interfaces:
            assert line[0] < len(boundary) and line[-1] < len(boundary)
            assert all(n >= len(boundary) for n in list(line)[1:-1])
            for k, n in enumerate(line):
                t = k/(len(line)-1)
                for d in range(2):
                    assert abs(points[n][d] - ((1-t)*points[line[0]][d] + t*points[line[-1]][d])) < 1e-10
        return [[logical[n] for n in line] for line in interfaces]

    assert not cuts([rectangle])
    # A varying gap reaches its minimum away from the midpoint of the sampled edge.
    throat = [(0, 0), (36, 0), (36, 6), (0, 6)]
    narrow = cuts([throat], neck=True)
    assert len(narrow) == 1 and {p[0] for p in narrow[0]} == {13}, narrow
    for shape, count, free_holes in (([rectangle, left_hole, right_hole], 1, True),
                                    ([rectangle, left_hole, right_hole], 14, False), ([elbow], 2, False)):
        original = cuts(shape, free_holes=free_holes)
        assert len(original) == count, original
        assert original == cuts(shape, angle=0.35, mirror=-1, free_holes=free_holes)
    # The logical cut at x=8 would cross the shifted second bore in the actual geometry.
    assert not cuts([rectangle, left_hole, right_hole], shift_hole=-3, free_holes=True)
    # Extending the shallow step across the full width would isolate a single row of elements.
    shallow_step = [(0, 0), (16, 0), (16, 1), (15, 1), (15, 10), (0, 10)]
    assert not cuts([shallow_step])


def check_patch_count_transition():
    transition = clr.GetClrType(GmshPatchMesher).Assembly.GetType("CaeMesh.SubmapPatchTransition")
    flags = BindingFlags.Static | BindingFlags.NonPublic
    method, = [m for m in transition.GetMethods(flags) if m.Name == "TryMap" and len(m.GetParameters()) == 5]
    counts = [10, 8, 8, 8]
    starts = [0, counts[0], sum(counts[:2]), sum(counts[:3])]
    for sign, row in ((1, 1), (-1, 6)):
        corners = [(0, 0), (40, 0), (42, 40*sign), (2, 40*sign)]
        perimeter = []
        for i, count in enumerate(counts):
            a, b = corners[i], corners[(i+1) % 4]
            for j in range(count):
                perimeter.append(tuple(a[d] + (b[d]-a[d])*j/count for d in range(2)))
        xy = Array[Array[Double]]([Array[Double](p) for p in perimeter])
        args = Array[Object]([xy, Array[Int32](counts), Int32(row), None, None])
        assert method.Invoke(None, args), (sign, row)
        assert [tuple(p) for p in xy] == perimeter
        points = perimeter + [tuple(p) for p in args[3]]
        cells = [list(map(int, cell)) for cell in args[4]]
        boundary, quality = inspect_cells(points, cells, 1)
        assert boundary == set(range(len(perimeter))) and quality > 0.69, (sign, row, quality)
        directed = Counter((a, cell[(i+1) % 4]) for cell in cells for i, a in enumerate(cell))
        assert set(directed.values()) == {1}
        assert {(a, b) for a, b in directed if (b, a) not in directed} == {
            (i, (i+1) % len(perimeter)) for i in boundary}
        incidence = Counter(n for cell in cells for n in cell)
        assert all(incidence[n] == (1 if n in starts else 2) for n in boundary)
        assert sorted(k for n, k in incidence.items() if n not in boundary and k != 4) == [3, 5]
        assert set(incidence) == set(range(len(points)))


def check_two_sided_patch_rows():
    rows = clr.GetClrType(GmshPatchMesher).Assembly.GetType("CaeMesh.SubmapPatchRows")
    flags = BindingFlags.Static | BindingFlags.NonPublic
    improve = rows.GetMethod("Improve", flags)
    compact = rows.GetMethod("Compact", flags)
    width, length = 14, 20
    # Number the rectangle perimeter in its winding order, then number the interior.
    rim = ([(i, 0) for i in range(width)] + [(width, j) for j in range(length)] +
           [(i, length) for i in range(width, 0, -1)] + [(0, j) for j in range(length, 0, -1)])
    lattice = rim + [(i, j) for j in range(1, length) for i in range(1, width)]
    ids = {ij: n for n, ij in enumerate(lattice)}
    split = length//2
    cells = [[ids[i, j], ids[i+1, j], ids[i+1, j+1], ids[i, j+1]]
             for j in range(length) for i in range(width)]
    seam = [ids[i, split] for i in range(width+1)]
    for pitch, delta in [(5, -2), (9.75, 2), (7.5, 0)]:
        # Distortion on the coarse grid is confined to the far end of one patch. On the fine
        # grid it alternates throughout. Leave the regular control and the shared edge straight.
        def point(i, j):
            bow = 0
            if (delta < 0 and 0 < j < length and j != split) or (delta > 0 and 0 < j <= 3):
                bow = (4 if delta < 0 else 4.5)*math.sin(math.pi*i/width)*(1 if j % 2 else -1)
            return pitch*i + bow, 7.5*j

        vertices = [point(i, j) for i, j in lattice]
        xyz = Array[Array[Double]]([Array[Double](p) for p in vertices])
        quads = Array[Array[Int32]]([Array[Int32](cell) for cell in cells])
        interfaces = Array[Array[Int32]]([Array[Int32](seam)])
        args = Array[Object]([xyz, quads, Int32(len(rim)), interfaces, None])
        assert improve.Invoke(None, args) == (delta != 0)
        if delta == 0:
            assert [tuple(p) for p in args[0]] == vertices
            assert [list(cell) for cell in args[1]] == cells and list(interfaces[0]) == seam
            continue
        compact_args = Array[Object]([args[0], args[1], Int32(len(rim)), interfaces])
        compact.Invoke(None, compact_args)
        output = [tuple(p) for p in compact_args[0]]
        quads = [list(map(int, cell)) for cell in compact_args[1]]
        assert output[:len(rim)] == vertices[:len(rim)]
        assert len(interfaces[0]) == width+delta+1 and interfaces[0][0] == seam[0] and interfaces[0][-1] == seam[-1]
        assert all(abs(output[n][1] - 7.5*split) < 1e-10 for n in interfaces[0])
        boundary, quality = inspect_cells(output, quads, 1)
        assert boundary == set(range(len(rim))) and quality >= 0.69, quality
        incidence = Counter(n for cell in quads for n in cell)
        irregular = {n: k for n, k in incidence.items() if n not in boundary and k != 4}
        for side in (-1, 1):
            assert sorted(k for n, k in irregular.items() if side*(output[n][1] - 7.5*split) > 0) == [3, 5]
        assert len(irregular) == 4 and set(incidence) == set(range(len(output)))



def check_sweep_counts():
    # Start with excess columns in one quadrant, then vary the radial count on uniform bores.
    # The last case puts the fixed CAD seam inside the sector.
    t = clr.GetClrType(GmshPatchMesher).Assembly.GetType("CaeMesh.PatchCornerSweep")
    optimize = t.GetMethod("Optimize", BindingFlags.Instance | BindingFlags.NonPublic)
    for k, depth, offset, scale, sense, locked in [(12, 4, 0, 1, 1, False), (12, 4, 1, 0.4, -1, False),
                                                  (12, 5, 0, 2, 1, False), (8, 6, 0, 1, -1, False),
                                                  (12, 3, 1, 1, 1, False), (12, 5, 1, 1, 1, True)]:
        adjacent = 12 if depth == 3 else 8
        n = k + 3*adjacent
        points, levels, cells = [], {}, []
        for i in [0, depth] + list(range(1, depth)):
            row = []
            radius = 30 * 2**(-i/depth)
            shift = offset * min(1, max(0, (i-1)/(depth-2)))
            for j in range(n):
                u = j/k if j <= k else 1 + (j-k)/adjacent
                a = 0.37 + sense * math.pi * u/2
                row.append(len(points))
                points.append(Array[Double]([scale*(shift+radius*math.cos(a)), scale*radius*math.sin(a)]))
            levels[i] = row
        for i in range(depth):
            a, b = levels[i], levels[i+1]
            for j in range(n):
                cells.append(Array[Int32]([a[j-1], a[j], b[j], b[j-1]]))
        rim = levels[depth]
        strip = [Array[Int32](levels[i][:k+1]) for i in range(depth)] + [Array[Int32](rim)]
        sweep = Activator.CreateInstance(t, Array[Object]([Int32(1), Int32(2), points[rim[0]], points[rim[k]],
                                         Double(math.pi/2), Array[Double]([0, 0]), Array[Double]([scale*offset, 0]),
                                         Double(scale*15)]))
        pitch = Double(60 * scale * math.sin(math.pi/(4*adjacent)))
        args = Array[Object]([Array[Array[Double]](points), Array[Array[Int32]](cells), Array[Array[Int32]](strip),
                              Int32(rim[1 if locked else 0]), Int32(2*n), HashSet[Int32](), Double(7.5*scale),
                              Double(0.75*scale), pitch, pitch, Double(sense), Double(0.7), Int32(0), None])
        changed = optimize.Invoke(sweep, args)
        if locked:
            assert not changed and [list(q) for q in args[1]] == [list(q) for q in cells]
            continue
        columns = 10 if depth == 3 else 8
        assert changed and args[12] == columns, (k, depth, offset, args[12])
        assert len(args[1]) == 4*(columns+3*adjacent), (k, depth, offset, len(args[1]))
        edges = Counter()
        for cell in args[1]:
            assert len(set(cell)) == 4
            for j, v in enumerate(cell):
                edges[tuple(sorted((cell[j-1], v)))] += 1
        boundary = set()
        for i in [0, depth]:
            row = levels[i][:columns] + levels[i][k:]
            boundary.update(tuple(sorted((row[j-1], v))) for j, v in enumerate(row))
        assert max(edges.values()) == 2 and {e for e, count in edges.items() if count == 1} == boundary
        assert len({v for e in edges for v in e}) - len(edges) + len(args[1]) == 0


def check_eccentric_sweep(offset):
    # A skewed five-layer strip. The inner and outer circles have different centres and
    # identical angular stations. Fix both rims and check every radial line at both ends.
    count, layers = 40, 5
    def node(row, k):
        band = 0 if row == 0 else 1 if row == layers else row+1
        return band*count + k % count
    points = Array.CreateInstance(Array[Double], (layers+1)*count)
    incident = Array.CreateInstance(List[Int32], len(points))
    for k in range(len(points)):
        incident[k] = List[Int32]()
    cells = List[Array[Int32]]()
    loops = List[List[Int32]]()
    for row in (0, layers):
        loops.Add(List[Int32](Array[Int32]([node(row, k) for k in range(count)])))
    for row in range(layers+1):
        t = row/layers
        radius = 10 + 10*t
        for k in range(count):
            angle = 2*math.pi*k/count + 0.045*math.sin(math.pi*t)
            points[node(row, k)] = Array[Double]([radius*math.cos(angle)+offset*t, radius*math.sin(angle)])
            if row:
                cell = [node(row-1, k), node(row, k), node(row, k+1), node(row-1, k+1)]
                for n in cell:
                    incident[n].Add(cells.Count)
                cells.Add(Array[Int32](cell))
    original = [tuple(p) for p in points]
    sweep = clr.GetClrType(GmshPatchMesher).Assembly.GetType("CaeMesh.PatchCurveSweep")
    method = sweep.GetMethod("Improve", BindingFlags.Static | BindingFlags.NonPublic)
    assert method.Invoke(None, Array[Object]([points, cells.ToArray(), Int32(2*count), loops, incident, Double(1)]))
    assert [tuple(points[i]) for i in range(2*count)] == original[:2*count]
    for k in range(count):
        angle = 2*math.pi*k/count
        for r, s in [(0, 1), (layers-1, layers)]:
            p, q = points[node(r, k)], points[node(s, k)]
            dx, dy = q[0]-p[0], q[1]-p[1]
            assert dx*math.cos(angle)+dy*math.sin(angle) > 0
            assert abs(dx*math.sin(angle)-dy*math.cos(angle)) < 1e-6
    _, quality = inspect_cells(points, cells, 2)
    assert quality > 0.9, quality


def check_slot_rows():
    # The tips coincide in CAD. Changing the arm counts moves the highest tip in the lattice.
    # Rotate the walk's starting point so that no particular seam or edge numbering is required.
    outer = [(0, 0), (12, 0), (12, 12), (0, 12)]
    slot = [(2, 2), (2, 9), (4, 9), (4, 4), (8, 4), (8, 9), (10, 9), (10, 2)]
    directions = [1, 0, 3, 0, 1, 0, 3, 2]
    ids = list(range(5, 13))
    for seam in range(8):
        def rotate(values):
            return values[seam:] + values[:seam]
        edges = Array[Int32](rotate(ids))
        hole = SubmapFace(1, edges, edges, Array[Int32](rotate(directions)), None, None)
        sides = Array[Int32]([1, 2, 3, 4])
        face = SubmapFace(1, sides, sides, Array[Int32]([0, 1, 2, 3]), None, None, Array[SubmapFace]([hole]))
        loops = Array[Array[Array[Double]]]([Array[Array[Double]]([Array[Double](p) for p in loop])
                                            for loop in (outer, rotate(slot))])
        rows = face.GetRoomRows(loops, 1, 0.0)
        for left, right in [(7, 7), (8, 6), (6, 8)]:
            counts = dict(zip(ids, [left, 2, left-2, 4, right-2, 2, right, 8]))
            for height in (max(left, right)+1, max(left, right)+2):
                counts.update({1: 12, 2: height, 3: 12, 4: height})
                fits = all(sum(counts[e] for e in row.TowardsEdgeIds) - sum(counts[e] for e in row.BackEdgeIds)
                           >= row.Bound for row in rows)
                assert fits == (height == max(left, right)+2), (seam, left, right, height)


def check_transition(outer, inner, gap):
    """The counts are fixed by adjacent patches. Test the transition independently of interval assignment."""
    points = List[Array[Double]]()
    for count, radius in [(outer, 10 + gap), (inner, 10)]:
        for i in range(count):
            angle = 2 * math.pi * i / count
            points.Add(Array[Double]([radius * math.cos(angle), radius * math.sin(angle)]))
    cells = List[Array[Int32]]()
    method = clr.GetClrType(GmshPatchMesher).GetMethod('LayTransition', BindingFlags.Static | BindingFlags.NonPublic)
    args = Array[Object]([List[Int32](Array[Int32](list(range(outer)))),
                          List[Int32](Array[Int32](list(range(outer, outer + inner)))), points, 3.0, cells, None])
    ok = method.Invoke(None, args)
    if gap < 6:
        assert not ok and cells.Count == 0 and points.Count == outer + inner
        return
    assert ok, args[5]
    boundary, quality = inspect_cells(points, cells, 2)
    assert quality > 0.1, quality
    assert boundary == set(range(outer + inner))


def inspect_cells(points, cells, loops):
    uses = Counter()
    worst = 1
    sign = None
    for cell in cells:
        assert len(cell) == 4 and len(set(cell)) == 4
        for i, node in enumerate(cell):
            other = cell[(i + 1) % 4]
            uses[tuple(sorted((node, other)))] += 1
            p, a, b = points[node], points[other], points[cell[(i + 3) % 4]]
            u, v = a[0] - p[0], a[1] - p[1]
            x, y = b[0] - p[0], b[1] - p[1]
            sine = (u*y - v*x) / (math.hypot(u, v) * math.hypot(x, y))
            if sign is None:
                sign = 1 if sine > 0 else -1
            worst = min(worst, sign*sine)
    assert worst > 0 and max(uses.values()) == 2, worst
    nodes = set(n for edge in uses for n in edge)
    assert len(nodes) - len(uses) + len(cells) == 2 - loops
    boundary = Counter(n for edge, count in uses.items() if count == 1 for n in edge)
    assert set(boundary.values()) == {2}
    return set(boundary), worst


def check_tab(points, cells, boundary):
    incidence = Counter(n for cell in cells for n in cell)
    bore = [n for n in boundary if abs(math.hypot(points[n][0]-60, points[n][1]-68)-25) < 1e-5]
    assert len(bore) == 32 and all(incidence[n] == 2 for n in bore)
    tip = [n for n in boundary if points[n][0] < -45.001]
    assert len(tip) == 7 and all(incidence[n] == 2 for n in tip)
    assert len(boundary) == 118
    assert sorted(k for n, k in incidence.items() if n not in boundary and k != 4) == [3, 3, 5, 5, 5, 5]
    # Measure bow against the chord. The opposite side has different prescribed node heights.
    right = sorted(points[n][1] for n in boundary if abs(points[n][0]-120) < 1e-6)
    for j in range(1, 4):
        y0 = 136 - 7*j
        slope = (right[-1-j] - y0) / 165
        offsets = [abs(y-y0-slope*(x+45)) for x, y, z in points.values() if x >= -45.00001]
        assert sum(d < 0.08 for d in offsets) == 23
    # Check each complete layer, including the corner cells outside the four five-valent nodes.
    remaining = cells
    front = set(bore)
    for count, floor in [(32, 0.99), (32, 0.92), (40, 0.94)]:
        layer = [cell for cell in remaining if front.intersection(cell)]
        remaining = [cell for cell in remaining if not front.intersection(cell)]
        _, quality = inspect_cells(points, layer, 2)
        front = {n for cell in layer for n in cell} - front
        assert len(front) == count and quality > floor, (count, quality)
        xy = [(points[n][0], points[n][1]) for n in front]
        for x, y in xy:
            for a, b in [(120-x, y), (x, 136-y)]:
                assert min(math.hypot(u-a, v-b) for u, v in xy) < 1e-6
    columns = sorted(points[n][0] for n in boundary if abs(points[n][1]-136) < 1e-6 and points[n][0] > 0.001)
    for x in [columns[1], columns[2], columns[-4], columns[-3]]:
        for side in (-1, 1):
            values = [abs(p[0]-x) for n, p in points.items() if n not in boundary and
                      abs(p[0]-x) < 3 and side*(p[1]-68) > 27]
            print("column", x, side, "bow", max(values))
            assert len(values) >= 4 and max(values) < 0.25, values


def check_grading(points, cells):
    # Compare depths across each shared side and also catch a whole band of similarly thin quads.
    areas, lengths, ratios = [], [], []
    owner = {}
    for cell in cells:
        a, b, c, d = (points[n] for n in cell)
        area = abs((a[0]-c[0])*(b[1]-d[1]) - (a[1]-c[1])*(b[0]-d[0]))/2
        areas.append(area)
        longest = 0
        for i, u in enumerate(cell):
            v = cell[i-1]
            longest = max(longest, math.hypot(points[u][0]-points[v][0], points[u][1]-points[v][1]))
            edge = tuple(sorted((u, v)))
            if edge in owner:
                ratios.append(max(area/owner[edge], owner[edge]/area))
            owner[edge] = area
        lengths.append(longest)
    pitch = math.sqrt(sorted(areas)[len(areas)//2])
    thin = sum(area/length < min(0.65*pitch, length/1.8) for area, length in zip(areas, lengths))
    print("Maximum adjacent area ratio, jumps above 1.5, thin elements", max(ratios), sum(r > 1.5 for r in ratios), thin)
    assert max(ratios) < 1.9 and sum(r > 1.5 for r in ratios) <= 20 and thin == 0


def check_lines(index, points, cells, boundary):
    # At regular interior nodes the opposite edges of the fan continue the same mesh line.
    # A boundary tangent comes from both adjacent chords, excluding sharp CAD corners.
    def vector(a, b):
        return points[b][0]-points[a][0], points[b][1]-points[a][1]

    def angle(u, v):
        return abs(math.degrees(math.atan2(u[0]*v[1]-u[1]*v[0], u[0]*v[0]+u[1]*v[1])))

    edges = Counter(tuple(sorted((p, cell[k-1]))) for cell in cells for k, p in enumerate(cell))
    neighbours = {n: [] for edge in edges for n in edge}
    rim = {n: [] for n in boundary}
    for (a, b), count in edges.items():
        neighbours[a].append(b)
        neighbours[b].append(a)
        if count == 1:
            rim[a].append(b)
            rim[b].append(a)
    # CAD corner (x, y, radius), bore (x, y, radius), sector bisector in degrees,
    # number of columns including the two tangent stations, depth and final bore intervals.
    sectors = {
        1: [
            (624.375, 521.25, 41.25, 624.375, 521.25, 11.25, 135, 7, 5, 18),
            (858.75, 521.25, 41.25, 858.75, 521.25, 11.25, 45, 7, 5, 18),
            (748.125, 243.75, 41.25, 748.125, 243.75, 11.25, -135, 7, 6, 18),
            (240, 225, 48.75, 238.125, 225, 21.5625, 45, 10, 6, 27),
            (390, 225, 48.75, 390, 225, 21.5625, 135, 10, 6, 27),
        ],
        2: [
            (315, 570, 51.428571, 315, 570, 23.571429, 135, 10, 5, 32),
            (315, 237.857143, 51.428571, 315, 240, 23.571429, 135, 9, 4, 32),
            (432.857143, 398.571429, 51.428571, 432.857143, 400.714286, 23.571428, 45, 9, 4, 32),
            (432.857143, 240, 51.428571, 432.857143, 240, 23.571429, -45, 9, 5, 32),
        ],
        3: [
            (36, 304.5, 36, 36, 304.5, 10.5, 135, 7, 5, 18),
            (406.5, 304.5, 36, 406.5, 304.5, 10.5, 45, 6, 4, 17),
            (174, 204, 36, 175.5, 204, 10.5, 45, 7, 4, 18),
            (268.5, 204, 36, 267, 204, 10.5, 135, 6, 5, 16),
        ],
        4: [
            (205, 177.5, 25, 205, 177.5, 12.5, -45, 5, 2, 16),
            (122.5, 100, 25, 122.5, 100, 12.5, -135, 5, 2, 16),
            (122.5, 177.5, 25, 122.5, 177.5, 12.5, 135, 7, 3, 18),
            (207.5, 512.5, 25, 207.5, 512.5, 12.5, 135, 5, 2, 14),
            (207.5, 605, 25, 207.5, 605, 12.5, -135, 5, 2, 14),
        ],
        5: [
            (106.875, 414.375, 30, 106.875, 416.25, 9.375, 45, 7, 4, 18),
            (206.25, 414.375, 30, 204.375, 416.25, 9.375, 135, 7, 4, 18),
            (515.625, 191.25, 46.875, 515.625, 191.25, 18.75, 45, 10, 7, 27),
            (676.875, 191.25, 46.875, 676.875, 191.25, 18.75, 135, 10, 6, 27),
            (204.375, 264.375, 30, 204.375, 264.375, 9.375, -45, 6, 4, 17),
            (108.75, 264.375, 30, 106.875, 264.375, 9.375, -135, 6, 4, 17),
        ],
        6: [
            (428.333333, 263.333333, 38.333333, 428.333333, 263.333333, 20, -45, 7, 4, 24),
            (428.333333, 156.666667, 38.333333, 428.333333, 156.666667, 20, 45, 7, 3, 24),
        ],
        7: [
            (738.75, 196.875, 45, 740.625, 196.875, 15, -45, 9, 5, 26),
            (286.875, 196.875, 45, 285, 196.875, 15, -135, 9, 5, 26),
            (457.5, 196.875, 43.125, 457.5, 196.875, 15, 45, 9, 5, 26),
            (566.25, 196.875, 43.125, 566.25, 196.875, 15, 135, 9, 5, 26),
        ],
    }
    fan = {n: [] for n in neighbours}
    for cell in cells:
        for n in cell:
            fan[n].append(cell)
    circular_bends = 0
    for cx, cy, radius, hx, hy, hole_radius, direction, columns, depth, bore_count in sectors.get(index, []):
        cx += 2000 * index
        hx += 2000 * index
        arc = []
        bore = set()
        for n in boundary:
            x, y = points[n][0], points[n][1]
            offset = (math.degrees(math.atan2(y-cy, x-cx))-direction+180) % 360-180
            if abs(offset) < 45.001 and abs(math.hypot(x-cx, y-cy)-radius) < 1e-4:
                arc.append((offset, n))
            if abs(math.hypot(x-hx, y-hy)-hole_radius) < 1e-4:
                bore.add(n)
        assert len(arc) == columns and len(bore) == bore_count, (index, cx, cy, len(arc), len(bore))
        # Follow opposite edges through regular fans, including both ends. Every consecutive
        # pair must share a row edge at each depth, even when the two centres differ.
        previous_path = None
        seen = set()
        # A quarter turn with a different number of stations on the bore needs redistribution.
        short_sweep = index == 4 and bore_count == 14
        adjusted = short_sweep or (index == 2 and columns == 10) or index in (6, 7)
        # The original bores in these fixtures all have a multiple of four intervals.
        refined = bore_count % 4 != 0 and not adjusted
        paths = []
        for offset, start in sorted(arc):
            inward, = set(neighbours[start]) - set(rim[start])
            path = [start, inward]
            for _ in range(depth-1):
                previous, current = path[-2:]
                assert current not in boundary and len(neighbours[current]) == 4, (index, cx, cy, current)
                adjacent = {v for cell in fan[current] if previous in cell for v in cell}
                opposite, = set(neighbours[current]) - adjacent
                path.append(opposite)
            assert path[-1] in bore and not seen.intersection(path), (index, cx, cy, path)
            # Even a complete strip can land one interval off around the bore. Use the actual
            # bore centre for the radial direction on both concentric and eccentric shoulders.
            if index == 5:
                x, y = points[start][0], points[start][1]
                u, v = points[path[-1]][0], points[path[-1]][1]
                error = angle((x-hx, y-hy), (u-hx, v-hy))
                assert error < 5, (index, cx, cy, start, error)
            if adjusted:
                # The two centres may differ. Test the actual CAD normal at each end of every column.
                outer = (points[start][0]-cx, points[start][1]-cy)
                inner = (points[path[-1]][0]-hx, points[path[-1]][1]-hy)
                assert angle(outer, inner) < 1e-4, (index, cx, cy, offset)
                assert angle(outer, vector(path[1], start)) < 1e-4
                assert angle(inner, vector(path[-1], path[-2])) < 1e-4
            paths.append(path)
            seen.update(path)
            if previous_path:
                for j, (a, b) in enumerate(zip(previous_path, path)):
                    assert edges[tuple(sorted((a, b)))] == (1 if j in (0, depth) else 2), (index, cx, cy, j)
            previous_path = path
        if short_sweep:
            # The neighbouring fan must leave one inward edge at each bore tangent.
            for path in (paths[0], paths[-1]):
                assert len(neighbours[path[-1]]) == 3, (index, cy, path)
        if refined or short_sweep:
            # A uniform bore may still leave the outer chords twice as long as their neighbours.
            # Check both tangent junctions on both rims after inserting complete columns.
            for path, adjacent in [(paths[0], paths[1]), (paths[-1], paths[-2])]:
                for end in (0, -1):
                    node = path[end]
                    other, = set(rim[node]) - {adjacent[end]}
                    a = math.hypot(*vector(node, other))
                    b = math.hypot(*vector(node, adjacent[end]))
                    assert max(a, b) <= 1.5 * min(a, b), (index, cx, cy, a, b)
        if refined or adjusted and index in (6, 7):
            limit = {1: 1.5, 6: 1.8, 7: 1.6}.get(index, 1.7)
            for left, right in zip(paths, paths[1:]):
                for j in range(depth):
                    quad = [left[j], right[j], right[j+1], left[j+1]]
                    lengths = [math.hypot(*vector(quad[k-1], v)) for k, v in enumerate(quad)]
                    assert max(lengths) / min(lengths) < limit, (index, cx, cy, lengths)
        if adjusted:
            # Exclude only the verified turns along circular rows from the count of unintended kinks.
            # Four equal chords across a quadrant turn by 22.5 degrees at every interior vertex.
            for row in list(zip(*paths))[1:-1]:
                for a, b, c in zip(row, row[1:], row[2:]):
                    turn = angle(vector(a, b), vector(b, c))
                    assert abs(turn - 90/(columns-1)) < 1e-4
                    if turn > 18:
                        circular_bends += 1

    if index == 1:
        # Trace the shared edges after topology cleanup. Checking only the endpoints misses a bowed cut.
        for x, y, dx, dy, count in [(101.25, 273.75, -1, 0, 14), (101.25, 311.25, -1, 0, 14),
                                    (667.5, 148.125, -1, 0, 11), (583.125, 172.5, 1, 0, 11),
                                    (667.5, 148.125, 0, -1, 11), (817.5, 148.125, 0, -1, 11)]:
            seed, = [n for n in boundary if math.hypot(points[n][0]-2000-x, points[n][1]-y) < 1e-5]
            current = seed
            for k in range(count):
                current, = [n for n in neighbours[current] if edges[tuple(sorted((current, n)))] == 2 and
                            angle(vector(current, n), (dx, dy)) < 20]
                u, v = vector(seed, current)
                assert abs(u*dy - v*dx) < 1e-5 and (current in boundary) == (k == count-1), (x, y, k, u, v)

    lean, bends, jumps = [], [], []
    for n, around in neighbours.items():
        if n in boundary:
            a, b = rim[n]
            # Compare actual consecutive intervals, including both sides of a virtual cut.
            # Exclude corners and curved chains using the same tangent tolerance as the mesh review.
            # Include tangent junctions where a coarser swept arc meets a straight side.
            turn = angle(vector(a, n), vector(n, b))
            if turn < 18:
                first, second = math.hypot(*vector(a, n)), math.hypot(*vector(n, b))
                assert max(first, second) < 2 * min(first, second), (index, points[n], first, second)
            if len(around) == 3 and angle(vector(a, n), vector(n, b)) <= 36:
                c = next(p for p in around if p != a and p != b)
                lean.append(abs(90-angle(vector(a, b), vector(n, c))))
        elif len(around) == 4:
            rays = sorted((vector(n, p) for p in around), key=lambda v: math.atan2(v[1], v[0]))
            for a, b in zip(rays, rays[2:]):
                bends.append(180-angle(a, b))
                ratio = math.hypot(*a)/math.hypot(*b)
                jumps.append(max(ratio, 1/ratio))
    mean = sum(lean)/len(lean)
    print("Mean boundary lean, largest turn, largest spacing ratio", mean, max(bends), max(jumps))
    assert mean < [3, 2, 2.1, 3, 5.2, 5, 2.7, 4.4, 6, 2, 4][index], (index, mean)
    if index == 4:
        assert max(bends) < 28 and max(jumps) < 2.4
        # The two cuts at each upper lug must cross the narrow webs. Check the actual shared
        # edges after smoothing, including the offset shoulder snapped to the window corner.
        vertices = {(round(points[n][0]-8000, 5), round(points[n][1], 5)): n for n in boundary}
        for start, end in [((30, 367.5), (32.5, 357.5)), ((90, 367.5), (90, 357.5)),
                           ((22.5, 357.5), (32.5, 357.5)), ((112.5, 357.5), (102.5, 357.5)),
                           ((22.5, 295), (32.5, 295)), ((112.5, 295), (102.5, 295))]:
            first, last = vertices[start], vertices[end]
            middle, = [n for n in neighbours[first] if n not in boundary and n in neighbours[last]]
            assert all(edges[tuple(sorted((n, middle)))] == 2 for n in (first, last))
            x, y = vector(first, last)
            u, v = vector(first, middle)
            assert abs(u*y - v*x) < 0.05 * (x*x + y*y), (start, end, u, v)
            if y == 0:
                assert abs(v) < 1e-5 and len(neighbours[middle]) == 4
        # The adjacent shoulder and the lower crossbar remain connected after stitching.
        for start, end, count in [((90, 390), (135, 390), 8), ((57.5, 285), (90, 285), 6)]:
            first, last = vertices[start], vertices[end]
            front = {first}
            seen = set(front)
            for _ in range(count):
                assert last not in front
                front = {b for a in front for b in neighbours[a] if b not in seen and (b == last or b not in boundary)
                         and edges[tuple(sorted((a, b)))] == 2}
                seen.update(front)
            assert last in front, (start, end, count)
        # Each wall carries two cuts. The bridge between the inclined patches may relax slightly.
        for left, right, y, count, bow in [(90, 140, 437.5, 7, 1e-5), (90, 140, 680, 7, 1e-5),
                                           (182.5, 230, 437.5, 8, 1.3), (182.5, 230, 680, 8, 1e-5),
                                           (275, 322.5, 537.5, 7, 1e-5), (275, 322.5, 580, 7, 1e-5)]:
            node, last = vertices[left, y], vertices[right, y]
            for step in range(count):
                candidates = [b for b in neighbours[node] if edges[tuple(sorted((node, b)))] == 2
                              and vector(node, b)[0] > 0 and abs(points[b][1]-y) <= bow
                              and (b == last or b not in boundary and len(neighbours[b]) == 4)]
                assert len(candidates) == 1, (left, y, step, candidates)
                node = candidates[0]
            assert node == last, (left, right, y)
    if index == 5:
        assert sum(value > 15 for value in lean) < 30 and max(jumps) < 2.1
        assert mean < 1.5
        # On the shoulder, right wall and lower leg the spacing changed gradually by more
        # than a factor of two, even though no single pair exceeded the adjacent jump limit.
        for axis, value, low, high, limit in [(1, 444.375, 237, 320, 1.7), (0, 834.375, 140, 246, 1.05),
                                              (1, 0, 468, 580, 1.05)]:
            stations = []
            for n in boundary:
                xy = (points[n][0] - 2000 * index, points[n][1])
                if abs(xy[axis] - value) < 1e-5 and low < xy[1-axis] < high:
                    stations.append(xy[1-axis])
            stations.sort()
            lengths = [b-a for a, b in zip(stations, stations[1:])]
            assert len(lengths) >= 10 and max(lengths) < limit * min(lengths), (axis, value, lengths)
        # Count transverse crossings in the U web and on both sides of the T. Ignore a
        # longitudinal edge that drifts across the section as the columns straighten.
        for x, low, high, target in [(158.85, 101.25, 159.375, 8), (596.21, 0, 95.625, 13), (501.5, 307.5, 403.125, 13)]:
            rows = -1
            for a, b in edges:
                ax, ay = points[a][0], points[a][1]
                bx, by = points[b][0], points[b][1]
                if abs(bx-ax) <= abs(by-ay) or not min(ax, bx) <= 10000+x < max(ax, bx):
                    continue
                y = ay + (by-ay)*(10000+x-ax)/(bx-ax)
                if low-1e-5 <= y <= high+1e-5:
                    rows += 1
            assert abs(rows-target) <= 1, (x, rows, target)
    if index in (6, 7):
        # Trace the actual shared edges between the prescribed CAD stations. In the lower web
        # the two existing vertices are slightly offset. Check straightness on that chord too.
        if index == 6:
            cuts = [(390, 336+2/3, 466+2/3, 336+2/3), (390, 76+2/3, 466+2/3, 75),
                    (360, 301+2/3, 360, 225), (360, 195, 360, 118+1/3)]
        else:
            cuts = [(330, 399.375, 330, 311.25), (695.625, 399.375, 695.625, 311.25),
                    (695.625, 311.25, 783.75, 311.25), (241.875, 240, 330, 240), (695.625, 240, 783.75, 240),
                    (330, 240, 330, 151.875), (695.625, 240, 695.625, 151.875),
                    (414.375, 86.25, 500.625, 86.25), (523.125, 86.25, 611.25, 86.25)]
        for x, y, u, v in cuts:
            x += index*2000
            u += index*2000
            node, = [n for n in boundary if math.hypot(points[n][0]-x, points[n][1]-y) < 1e-5]
            for step in range(20):
                node, = [b for b in neighbours[node] if edges[tuple(sorted((node, b)))] == 2
                         and angle(vector(node, b), (u-x, v-y)) < 0.01]
                if node in boundary:
                    break
                assert len(neighbours[node]) == 4
            assert node in boundary and math.hypot(points[node][0]-u, points[node][1]-v) < 1e-5
        assert sum(value > 18 for value in bends) - circular_bends <= (4 if index == 6 else 7)
        assert max(bends) < 23 and max(jumps) < (1.7 if index == 6 else 1.85)
    if index in (2, 9):
        # A fit must not turn a moderately graded row into a two-to-one step.
        assert max(jumps) < (1.66 if index == 2 else 1.73)
    if index == 10:
        # The concentric quarter bend should be a two-layer sweep, including both tangent stations.
        pitch = 7.5/11
        cx, cy = 20000 + 130*pitch, 237*pitch
        for i in range(9):
            angle = i*math.pi/16
            row = []
            for radius in (29, 42.5, 56):
                x = cx - radius*pitch*math.cos(angle)
                y = cy + radius*pitch*math.sin(angle)
                hits = [n for n in neighbours if math.hypot(points[n][0]-x, points[n][1]-y) < 1e-5]
                assert len(hits) == 1, (i, radius, hits)
                row.append(hits[0])
            assert row[0] in boundary and row[2] in boundary
            assert len(neighbours[row[1]]) == 4 and set(row[::2]).issubset(neighbours[row[1]])
        assert max(lean) < 15 and max(jumps) < 1.8 and max(bends) < 18
        check_grading(points, cells)
        # A pair of compressed intervals at the outer tangent used to stretch a quad by more than 6:1.
        for cell in cells:
            lengths = [math.hypot(*vector(cell[k-1], p)) for k, p in enumerate(cell)]
            assert max(lengths) < 4 * min(lengths), lengths
    if index == 3:
        # One straight CAD edge under three patches. Its 22 intervals included two wider than
        # 16 mm beside the cut ends and one of 2.5 mm. Check the actual edges after export.
        bottom = sorted((points[n][0], n) for n in boundary if abs(points[n][1]) < 1e-6)
        assert len(bottom) == 23 and abs(bottom[0][0]-6139.5) < 1e-6 and abs(bottom[-1][0]-6304.5) < 1e-6
        # A common pitch of 7.5 misses the two opposite vertices. Space each patch uniformly.
        pitches = [70.5/9]*9 + [7.5]*3 + [72/10]*10
        for (x, a), (y, b), pitch in zip(bottom, bottom[1:], pitches):
            assert edges[tuple(sorted((a, b)))] == 1 and abs(y-x-pitch) < 1e-5, (x, y)
        # Follow the upper and lower seams of the notch and the two bottom seams to the far rim.
        # The far end can slide during grading. Measure bow relative to the final endpoints.
        for x, y, sign, count in [(370.5, 268.5, 1, 10), (370.5, 240, -1, 8),
                                  (210, 72, -1, 11), (232.5, 72, -1, 11)]:
            seed, = [n for n in boundary if math.hypot(points[n][0]-6000-x, points[n][1]-y) < 1e-5]
            path = [seed]
            for k in range(count):
                current = path[-1]
                following, = [n for n in neighbours[current] if edges[tuple(sorted((current, n)))] == 2 and
                              angle(vector(current, n), (0, sign)) < 20]
                path.append(following)
            assert path[-1] in boundary and all(n not in boundary for n in path[1:-1])
            dx, dy = vector(seed, path[-1])
            if y == 72:
                assert abs(dx) < 1e-5, (x, dx)
            for n in path[1:-1]:
                u, v = vector(seed, n)
                assert abs(u*dy - v*dx) < 1e-4*math.hypot(dx, dy), (x, y, n)
        assert sum(value > 2 for value in jumps) <= 3
        # The short edges beside the thin link used to flank a cell 3.8 times its neighbour's area.
        area_by_edge = {}
        for cell in cells:
            a, b, c, d = [points[n] for n in cell]
            twice_area = abs((a[0]-c[0])*(b[1]-d[1]) - (a[1]-c[1])*(b[0]-d[0]))
            for k, n in enumerate(cell):
                edge = tuple(sorted((n, cell[k-1])))
                other = area_by_edge.setdefault(edge, twice_area)
                assert max(other, twice_area) < 3.2*min(other, twice_area)
        assert max(bends) < 30 and max(lean) < 21
    if index in (3, 6, 7):
        # The four five-valent nodes lie on the first or second contour, depending on local compression.
        layers = Counter()
        rim_counts = Counter()
        unseen = set(boundary)
        while unseen:
            group = {unseen.pop()}
            stack = list(group)
            while stack:
                for other in rim[stack.pop()]:
                    if other in unseen:
                        unseen.remove(other)
                        stack.append(other)
                        group.add(other)
            # A nonuniformly sampled circle no longer has its centroid at the centre.
            a = min(group)
            b = max(group, key=lambda n: math.hypot(*vector(a, n)))
            x, y = vector(a, b)
            c = max(group, key=lambda n: abs(x*vector(a, n)[1] - y*vector(a, n)[0]))
            u, v = vector(a, c)
            det = 2*(x*v-y*u)
            if not det:
                continue
            cx = points[a][0] + ((x*x+y*y)*v - (u*u+v*v)*y)/det
            cy = points[a][1] + ((u*u+v*v)*x - (x*x+y*y)*u)/det
            radii = [math.hypot(points[p][0]-cx, points[p][1]-cy) for p in group]
            if max(radii)-min(radii) > 1e-5:
                continue
            first = {p for n in group for p in neighbours[n]} - group
            rim_counts[len(group)] += 1
            layers[1 if any(len(neighbours[p]) == 5 for p in first) else 2] += 1
        assert layers == {3: {1: 2, 2: 4}, 6: {1: 5, 2: 1}, 7: {2: 8}}[index], layers
        if index == 7:
            # All four small pads now take the same circumference count. The other four
            # bores share the divisions of their corner sweeps.
            assert rim_counts == {24: 4, 26: 4}, rim_counts


def run():
    check_geometry_partition()
    check_window_partition()
    check_web_partition()
    check_patch_count_transition()
    check_two_sided_patch_rows()
    check_sweep_counts()
    check_eccentric_sweep(0)
    check_eccentric_sweep(1.5)
    check_slot_rows()
    check_transition(28, 24, 9)
    check_transition(24, 28, 9)
    check_transition(28, 24, 2)
    loops = [2, 8, 9, 9, 13, 9, 9, 11, 1, 9, 4]
    floors = [0.85, 0.69, 0.72, 0.70, 0.70, 0.68, 0.69, 0.69, 0.70, 0.75, 0.69]
    # A free mesh may pass the corner limits but lose the regular rows through the windows and lugs.
    # Full sweeps remove the former transition pairs inside the rounded shoulders.
    max_irregular = [6, 15, 20, 22, 95, 22, 22, 28, 0, 28, 11]
    parts = sorted(pmx.model.geometry.parts, key=lambda part: min(p[0] for p in part.get_vertex_data().coordinates))
    assert len(parts) == len(loops)
    items = pmx.model.mesh.setup_items
    ids = [part.id for part in parts]
    items.add_meshing_parameters("Size", pmx.create.selection_by_ids('geometry', 'parts', 'parts', ids),
                                 relative_size=False, max_size=7.5, min_size=0.75)
    items.add_shell_gmsh("Shell", pmx.create.selection_by_ids('geometry', 'geometry', 'parts', ids),
                         algorithm_recombine="QuadDominant")
    for idx, part in enumerate(parts):
        report = pmx.model.mesh.generate(part.name)
        assert not report[part.name], report[part.name]
        meshed = pmx.model.parts[part.name]
        points = dict(zip(map(int, meshed.get_node_ids()), meshed.get_node_coordinates()))
        data = pmx.model.elements.get_data()
        indices = {int(n): i for i, n in enumerate(data.ids)}
        connectivity = list(map(int, data.connectivity))
        counts = list(map(int, data.node_counts))
        offsets = list(map(int, data.offsets))
        cells = []
        for element_id in meshed.get_element_ids():
            i = indices[int(element_id)]
            assert counts[i] in (4, 8)
            start = offsets[i]
            cells.append(connectivity[start:start+4])
        boundary, quality = inspect_cells(points, cells, loops[idx])
        check_lines(idx, points, cells, boundary)
        incidence = Counter(n for cell in cells for n in cell)
        irregular = [n for n, count in incidence.items() if n not in boundary and count != 4]
        print("Profile", idx, len(cells), "quads, minimum corner sine", quality, "irregular interior nodes", len(irregular))
        assert quality >= floors[idx], (idx, quality)
        if idx in (6, 7):
            # Each straight chamfer needs two three-valent nodes and a five-valent node
            # to avoid a flat quad. Check these transitions separately from the bore fans.
            for x, y in ([(375, 94), (375, 319)] if idx == 6 else [(372, 118), (653, 118)]):
                group = [n for n in irregular if math.hypot(points[n][0]-idx*2000-x, points[n][1]-y) < 16]
                assert sorted(incidence[n] for n in group) == [3, 3, 5], group
                for n in group:
                    irregular.remove(n)
        if idx == 6:
            # The two straight webs no longer need either pair of row transitions.
            for bottom in (0, 336):
                band = [cell for cell in cells if min(points[n][0] for n in cell) < 12510 < max(points[n][0] for n in cell)
                        and bottom <= min(points[n][1] for n in cell) < bottom+76]
                assert len(band) == 11, (bottom, len(band))
                assert not any(12470 < points[n][0] < 12610 and bottom < points[n][1] < bottom+78 for n in irregular)
                for cell in band:
                    lengths = [math.hypot(points[n][0]-points[cell[k-1]][0], points[n][1]-points[cell[k-1]][1])
                               for k, n in enumerate(cell)]
                    assert max(lengths) < 1.2*min(lengths), lengths
        assert len(irregular) <= max_irregular[idx], (idx, len(irregular))
        if idx in (2, 3, 5):
            assert all(incidence[n] in (3, 5) for n in irregular)
        if idx == 9:
            assert sorted(incidence[n] for n in irregular) == [5] * 28
        if idx == 0:
            check_tab({n: points[n] for cell in cells for n in cell}, cells, boundary)
    print("TEST PASSED")


run()
