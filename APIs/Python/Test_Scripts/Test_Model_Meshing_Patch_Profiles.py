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
from System import Array, Double, Int32, Object
from System.Collections.Generic import List
from System.Reflection import BindingFlags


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
    def check_sweep(cx, cy, radius, hx, hole_radius, direction, depth, hy=None, full_arc=False):
        # Follow opposite edges of each quad fan. A smoothed grid can look radial but
        # cannot pass this check if the columns still terminate at a singularity.
        cx += 2000 * index
        hx += 2000 * index
        if hy is None:
            hy = cy
        fan = {n: [] for n in neighbours}
        for cell in cells:
            for n in cell:
                fan[n].append(cell)
        arc = []
        for n in boundary:
            x, y = points[n][0], points[n][1]
            angle_deg = math.degrees(math.atan2(y-cy, x-cx))
            offset = (angle_deg-direction+180) % 360-180
            if abs(offset) < (45.001 if full_arc else 21) and abs(math.hypot(x-cx, y-cy)-radius) < 1e-4:
                arc.append((offset, n))
        run = longest = 0
        for _, start in sorted(arc):
            previous = start
            current, = set(neighbours[start]) - set(rim[start])
            for _ in range(depth-1):
                if current in boundary or len(neighbours[current]) != 4:
                    break
                adjacent = {v for cell in fan[current] if previous in cell for v in cell}
                opposite, = set(neighbours[current]) - adjacent
                previous, current = current, opposite
            else:
                x, y = points[current][0], points[current][1]
                if current in boundary and abs(math.hypot(x-hx, y-hy)-hole_radius) < 1e-4:
                    run += 1
                    longest = max(longest, run)
                    continue
            run = 0
        assert longest >= 3, (index, cx, cy, longest)
        if full_arc:
            assert longest == len(arc) == 9, (index, cx, cy, longest, len(arc))
            assert sum(abs(math.hypot(points[n][0]-hx, points[n][1]-hy)-hole_radius) < 1e-4 for n in boundary) == 32

    if index in (2, 6):
        # A separated transition should end with the 3- and 5-valent nodes sharing an edge.
        targets = [(306, 605), (442, 205)] if index == 2 else [(453, 164)]
        for x, y in targets:
            close = [n for n in neighbours if n not in boundary and len(neighbours[n]) == 5 and
                     math.hypot(points[n][0]-2000*index-x, points[n][1]-y) < 4]
            assert len(close) == 1, (index, x, y, close)
            five = close[0]
            three, = [n for n in neighbours[five] if n not in boundary and len(neighbours[n]) == 3]
            assert 3 < math.hypot(*vector(three, five)) < 7, (index, three, five)
    if index == 2:
        check_sweep(315, 570, 360/7, 315, 165/7, 135, 4)
        check_sweep(3030/7, 240, 360/7, 3030/7, 165/7, -45, 4)
        # The middle bore is offset vertically. Both ends of the arc must reach it through four rows,
        # including the end where one of the nodes in the original transition was a CAD vertex.
        check_sweep(3030/7, 2790/7, 360/7, 3030/7, 165/7, 45, 4, hy=2805/7, full_arc=True)
        # Collapse the diamond at the tangent junction without changing the bore or losing the CAD vertex.
        cx, cy = 4315, 570
        assert sum(abs(math.hypot(points[n][0]-cx, points[n][1]-cy)-165/7) < 1e-4 for n in boundary) == 32
        junction, = [n for n in boundary if math.hypot(points[n][0]-cx+360/7, points[n][1]-cy) < 1e-4]
        current, = set(neighbours[junction]) - set(rim[junction])
        previous = junction
        for _ in range(3):
            assert current not in boundary and len(neighbours[current]) == 4
            adjacent = {v for cell in cells if previous in cell and current in cell for v in cell}
            opposite, = set(neighbours[current]) - adjacent
            previous, current = current, opposite
        assert current in boundary and abs(math.hypot(points[current][0]-cx, points[current][1]-cy)-165/7) < 1e-4
    if index == 5:
        check_sweep(515.625, 191.25, 46.875, 515.625, 18.75, 45, 6)
        check_sweep(676.875, 191.25, 46.875, 676.875, 18.75, 135, 6)
    if index == 7:
        # The two bores are offset in opposite directions from the shoulder centres.
        check_sweep(286.875, 196.875, 45, 285, 15, -135, 6)
        check_sweep(738.75, 196.875, 45, 740.625, 15, -45, 6)
    lean, bends, jumps = [], [], []
    for n, around in neighbours.items():
        if n in boundary:
            a, b = rim[n]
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
        assert max(bends) < 33
    if index == 5:
        assert sum(value > 15 for value in lean) < 30 and max(jumps) < 2.1
        assert mean < 1.5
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
    if index == 7:
        assert sum(value > 18 for value in bends) < 23
    if index == 9:
        assert max(jumps) < 2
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
    if index in (3, 6, 7):
        # The four five-valent nodes lie on the first or second contour, depending on local compression.
        layers = Counter()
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
            cx, cy = [sum(points[p][i] for p in group)/len(group) for i in [0, 1]]
            radii = [math.hypot(points[p][0]-cx, points[p][1]-cy) for p in group]
            if max(radii)-min(radii) > 1e-5:
                continue
            first = {p for n in group for p in neighbours[n]} - group
            layers[1 if any(len(neighbours[p]) == 5 for p in first) else 2] += 1
        assert layers == {3: {1: 1, 2: 5}, 6: {1: 2, 2: 4}, 7: {1: 3, 2: 5}}[index], layers


def run():
    check_eccentric_sweep(0)
    check_eccentric_sweep(1.5)
    check_slot_rows()
    check_transition(28, 24, 9)
    check_transition(24, 28, 9)
    check_transition(28, 24, 2)
    loops = [2, 8, 9, 9, 13, 9, 9, 11, 1, 9, 4]
    floors = [0.85, 0.69, 0.72, 0.70, 0.59, 0.68, 0.69, 0.69, 0.70, 0.75, 0.69]
    # A free mesh may pass the corner limits but lose the regular rows through the windows and lugs.
    # Splitting six-valent junctions adds two nodes. The collapse on profile 2 removes a 3/5 pair.
    max_irregular = [6, 35, 34, 38, 238, 42, 30, 44, 0, 28, 11]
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
        assert len(irregular) <= max_irregular[idx], (idx, len(irregular))
        if idx in (2, 3, 5):
            assert all(incidence[n] in (3, 5) for n in irregular)
        if idx == 9:
            assert sorted(incidence[n] for n in irregular) == [5] * 28
        if idx == 0:
            check_tab({n: points[n] for cell in cells for n in cell}, cells, boundary)
    print("TEST PASSED")


run()
