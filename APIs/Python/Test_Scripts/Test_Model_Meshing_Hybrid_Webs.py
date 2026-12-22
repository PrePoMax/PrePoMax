#PrePoMax Python Script
#  PrePoMax.com -u MM_TON_S_C --script Test_Model_Meshing_Hybrid_Webs.py -g No -x Yes -w <dir>
#Expected process exit code 0.
# Check the geometry plan before element counts or a free mesh exist.
import math
from collections import Counter

import clr
clr.AddReference("CaeMesh")
from CaeMesh import GmshPatchMesher, SubmapFace
from System import Array, Boolean, Double, Func, Int32, Object
from System.Collections.Generic import Dictionary, HashSet, List
from System.Reflection import BindingFlags

planner = clr.GetClrType(GmshPatchMesher).Assembly.GetType("CaeMesh.PatchNeckPartition")
split = planner.GetMethod("SplitStrips", BindingFlags.Static | BindingFlags.NonPublic)


def polygon(rim):
    return [[a, b] for a, b in zip(rim, rim[1:] + rim[:1])]


def plan(lines, angle=0, scale=1, shared=(), intact=(), shoulder=None, shared_stations=0, bridge_ends=(), island_bores=None,
         mapped_rims=None):
    c, s = scale * math.cos(angle), scale * math.sin(angle)
    loops, tags = [], []
    offset = 1
    for loop in lines:
        edges = []
        for line in loop:
            points = [Array[Double]([c*x - s*y + 7, s*x + c*y - 15]) for x, y in line]
            edges.append(Array[Array[Double]](points))
        loops.append(Array[Array[Array[Double]]](edges))
        tags.append(Array[Int32](list(range(offset, offset + len(loop)))))
        offset += len(loop)
    geometry = Array[Array[Array[Array[Double]]]](loops)
    labels = Array[Array[Int32]](tags)
    pinned = HashSet[Int32]()
    for tag in shared:
        pinned.Add(tag)
    pieces = split.Invoke(None, Array[Object]([Int32(1), geometry, labels, labels, Double(20), pinned]))
    if pieces is None:
        return None
    owners = Counter()
    directed = Counter()
    shared_nodes = Counter()
    island_owners = 0
    compound = 0
    for piece in pieces:
        if mapped_rims is not None and piece.EdgeDirections is not None:
            mapped_rims.append(set(piece.EdgeIds))
        if island_bores and set(island_bores).issubset({e for h in piece.Holes or [] for e in h.EdgeIds}):
            assert piece.EdgeDirections is not None
            assert len(piece.Holes) == len(island_bores) and all(h.IsRound for h in piece.Holes)
            island_owners += 1
        for hole in piece.Holes or []:
            if -1 not in hole.EdgeIds:
                owners.update(hole.EdgeIds)
                continue
            assert piece.EdgeDirections is None
            compound += 1
            nodes = list(hole.VertexNodeIds)
            for a, b, edge in zip(nodes, nodes[1:] + nodes[:1], hole.EdgeIds):
                if edge == -1:
                    directed[a, b] += 1
        nodes = list(piece.VertexNodeIds)
        assert len(nodes) == len(set(nodes))
        for a, b, edge in zip(nodes, nodes[1:] + nodes[:1], piece.EdgeIds):
            if edge == -1:
                directed[a, b] += 1
            if edge in shared:
                shared_nodes.update(v for v in (a, b) if v < 0)
    if island_bores is not None:
        assert compound == 1 and (not island_bores or island_owners == 1)
        assert {e for p in pieces for e in p.AllEdgeIds if e != -1} == set(range(1, offset))
    assert len(shared_nodes) == shared_stations and all(n == 2 for n in shared_nodes.values()), shared_nodes
    if intact:
        assert owners == Counter(intact), owners
    if shoulder is not None:
        assert ((6, 16) in directed) == shoulder, directed
    for v in bridge_ends:
        assert any(a == v and b < 0 for a, b in directed), (v, directed)
    assert directed and all(n == 1 and directed[b, a] == 1 for (a, b), n in directed.items())
    return len(pieces), len(directed) // 2, sum(p.EdgeDirections is not None for p in pieces)


neck = polygon([(0, 0), (4, 0), (4, 1), (16, 1), (16, 0), (20, 0),
                (20, 4), (16, 4), (16, 3), (4, 3), (4, 4), (0, 4)])
frame = [polygon([(0, 0), (20, 0), (20, 8), (0, 8)]),
         polygon([(3, 1), (3, 7), (17, 7), (17, 1)])]
for angle, scale in [(0, 1), (0.71, 0.3), (-0.38, 35)]:
    result = plan([neck], angle, scale)
    assert result and result[:2] == (3, 2) and result[2] >= 1, result
    result = plan(frame, angle, scale)
    assert result and result[:2] == (8, 8) and result[2] >= 4, result
    result = plan(frame, angle, scale, shared=(1, 2, 3, 4), shared_stations=8)
    assert result and result[:2] == (8, 8) and result[2] >= 4, result

# A tiny split far from the opening cannot set the width of the slot's two long webs.
# A short transverse side cannot qualify as a long shared strip.
trim = polygon([(0, 0), (20, 0), (20, 3), (20, 3.01), (20, 8), (0, 8)])
for angle, scale in [(0, 1), (0.71, 0.3), (-0.38, 35)]:
    result = plan([trim, frame[1]], angle, scale, shared=(1, 5), shared_stations=4)
    assert result and result[:2] == (4, 4) and result[2] >= 2, result

# The two ends of a slot project onto a single wall shared with another face.
# The same two stations must terminate both sides of their respective cuts.
notched = polygon([(0, 0), (14, 0), (14, 6), (10, 6), (10, 1), (4, 1), (4, 6), (0, 6)])
for angle, scale in [(0, 1), (0.71, 0.3), (-0.38, 35)]:
    result = plan([notched], angle, scale, shared=(1,), shared_stations=2)
    assert result and result[:2] == (3, 2) and result[2] >= 1, result

# A round ligament can share a seam with its mapped side or its free side.
# Keep the circular CAD edge and its original vertex in either case.
arc = [(3*math.cos(math.radians(t)), 3*math.sin(math.radians(t))) for t in range(-150, 151, 5)]
rim = [arc, [arc[-1], (-6, 1.5)], [(-6, 1.5), (-6, -1.5)], [(-6, -1.5), arc[0]]]
for shift, seam in [(0, 0), (0.12, math.pi)]:
    bore = [(shift + 2.3*math.cos(seam - t*math.pi/36), 2.3*math.sin(seam - t*math.pi/36)) for t in range(73)]
    result = plan([rim, [bore]], 0.43, 2)
    assert result and result[:2] == (2, 2) and result[2] >= 1, result
    assert plan([rim, [bore]], shared=(5,)) is None


# At a short tangent chord both sides must grade together. Protect fixed
# edges and stations belonging to an interface.
def check_ends(pin=False, cut=False):
    grade = planner.Assembly.GetType("CaeMesh.SubmapRectangles").GetMethod(
        "GradeStripEnds", BindingFlags.Static | BindingFlags.NonPublic)
    xs = [-1.6] + [6.0*i for i in range(11)]
    size = len(xs)
    pts = Array[Array[Double]]([Array[Double]([x, y]) for y in [0.0, 2.5] for x in xs])
    rim = List[Int32]()
    for n in list(range(size)) + list(reversed(range(size, 2*size))):
        rim.Add(n)
    loops = List[List[Int32]]()
    loops.Add(rim)
    incident = Array[List[Int32]]([List[Int32]() for _ in pts])
    cells = []
    for i in range(size - 1):
        cell = [i, i+1, i+1+size, i+size]
        for n in cell:
            incident[n].Add(i)
        cells.append(Array[Int32](cell))
    curves = Dictionary[Int32, Int32]()
    for i in range(2, size-1):
        curves[i] = 1
        if not pin:
            curves[i+size] = 2
    paths = List[Array[Int32]]()
    if cut:
        paths.Add(Array[Int32]([4, 4+size]))
    args = Array[Object]([pts, Array[Array[Int32]](cells), Int32(2*size), incident, loops, curves, paths])
    assert grade.Invoke(None, args) == (not pin and not cut)
    stations = [pts[i][0] for i in range(size)]
    assert stations == [pts[i+size][0] for i in range(size)]
    if pin or cut:
        assert stations == xs
    else:
        lengths = [b-a for a, b in zip(stations, stations[1:])]
        assert min(lengths) > 0 and max(max(a/b, b/a) for a, b in zip(lengths, lengths[1:])) < 2
        assert stations[:2] == xs[:2] and stations[7:] == xs[7:]


check_ends()
check_ends(pin=True)
check_ends(cut=True)

# A narrow neck opens into successively wider shoulders. The last shoulder
# has a chamfer, so ordinary rectangular mapping cannot cover the whole pad.
steps = polygon([(-12, -2), (-8, -2), (-8, 0), (0, 0), (0, -3), (4, -3), (4, -7),
                 (9, -7), (9, -11), (16, -11), (18, -9), (18, 12), (9, 12),
                 (9, 8), (4, 8), (4, 4), (0, 4), (0, 1), (-8, 1), (-8, 3), (-12, 3)])
for angle, scale in [(0, 1), (0.71, 0.3), (-0.38, 35)]:
    result = plan([steps], angle, scale)
    assert result == (7, 6, 6), result

# Perforated steps keep one closed curve per opening. Moving a bore onto the
# segment from vertex 6 to vertex 16 blocks that cut while leaving the others.
def circle(x, y, radius):
    return [[(x + radius*math.cos(t*math.pi/24), y - radius*math.sin(t*math.pi/24)) for t in range(49)]]


for angle, scale in [(0, 1), (0.71, 0.3), (-0.38, 35)]:
    result = plan([steps, circle(14, 0, 1)], angle, scale, intact=[22])
    assert result == (6, 5, 5), result
    result = plan([steps, circle(2, 1, 0.5), circle(14, 0, 1)], angle, scale, intact=[22, 23], shoulder=True)
    assert result == (6, 5, 5), result
    result = plan([steps, circle(4, 2, 0.5), circle(14, 0, 1)], angle, scale, intact=[22, 23], shoulder=False)
    assert result == (5, 4, 4), result

# The two normal cuts should land on the nearby right wall of the plate.
# The opening is only four units high across a six-unit gap. The other
# three walls are too far away to receive the projections.
bridge = [polygon([(0, 0), (100, 0), (100, 100), (0, 100)]),
          polygon([(88, 48), (88, 52), (94, 52), (94, 48)])]
for angle, scale in [(0, 1), (0.71, 0.3), (-0.38, 35)]:
    result = plan(bridge, angle, scale, bridge_ends=(7, 8))
    assert result and result[0] == result[1] and result[2] >= 1, result
    assert plan(bridge, angle, scale, shared=(2,)) is None

# A remote 0.01 trim on a perforated face must not suppress a clear web
# between two unshared shoulders of the same contour.
trimmed = polygon([(0, 0), (4, 0), (4, 1), (16, 1), (16, 0), (20, 0),
                   (20, 2), (20, 2.01), (20, 4), (16, 4), (16, 3), (4, 3), (4, 4), (0, 4)])
# A bore between the long side of an opening and the outer rim should
# stay inside its own pad. A second bore belongs to the free remainder.
slot = [[(32 - math.sin(t*math.pi/48), 25 - math.cos(t*math.pi/48)) for t in range(49)],
        [(32, 26), (44, 26)],
        [(44 + math.sin(t*math.pi/48), 25 + math.cos(t*math.pi/48)) for t in range(49)],
        [(44, 24), (32, 24)]]
plate = polygon([(0, 0), (100, 0), (100, 100), (0, 100)])
for angle, scale in [(0, 1), (0.71, 0.3), (-0.38, 35)]:
    result = plan([trimmed, circle(18, 2, 0.5)], angle, scale, shared=(1,), intact=[15])
    assert result and result[:2] == (3, 2) and result[2] >= 1, result
    perforated = [plate, slot, circle(38, 7, 1.5), circle(70, 65, 3)]
    result = plan(perforated, angle, scale, intact=[9, 10], bridge_ends=(5, 8))
    assert result and result[:2] == (2, 2) and result[2] >= 1, result
    assert plan(perforated, angle, scale, shared=(1,)) is None
    offset = [plate, slot, circle(35, 7, 1.5), circle(70, 65, 3)]
    assert plan(offset, angle, scale) is None
    assert plan(perforated + [circle(38, 17, 1.5)], angle, scale) is None
    blocked = [plate, slot, circle(32, 7, 1.5), circle(70, 65, 3)]
    assert plan(blocked, angle, scale) is None

# A U-shaped opening and a row of separate slots enclose a pad. No individual
# bridge isolates it. The outer two bridges need projected stations on the U.
surround = polygon([(-60, -55), (90, -55), (90, 75), (-60, 75)])
window = polygon([(0, 0), (-2, 0), (-2, 16), (32, 16), (32, 0), (30, 0), (30, 14), (0, 14)])
for count in (1, 2, 3, 5):
    slots = []
    for i in range(count):
        a = 30*i/count + (1.0 if i == 0 else 0.6)
        b = 30*(i+1)/count - 0.8
        slots.append(polygon([(a, 0), (a, 2), (b, 2), (b, 0)]))
    first = 13 + 4*count
    for angle, scale in [(0, 1), (0.71, 0.25), (-0.38, 35)]:
        # All bores stay on the same submapped child, irrespective of how many
        # bridges or projected vertices subdivide its bottom side.
        for centers in [(15,), (8, 22), (6, 15, 24)]:
            layout = [surround, window] + slots + [circle(x, 8, 2) for x in centers]
            bores = list(range(first, first + len(centers)))
            result = plan(layout, angle, scale, island_bores=bores, intact=bores)
            assert result == (count+3, 2*(count+1), count+2), (count, centers, result)
        # A missing end bridge leaves the island attached. A chain alone cannot close a new hole.
        assert plan([surround] + slots, angle, scale) is None

# Classify child rims on the exact intervals already laid on CAD edges and cuts.
get_fixed_directions = planner.GetMethod("GetFixedDirections", BindingFlags.Static | BindingFlags.NonPublic)


def fixed_directions(angles, counts, hole=False, turns=None):
    edge_turns = None if turns is None else Array[Int32](turns)
    args = Array[Object]([Array[Double](angles), edge_turns, Array[Int32](counts), Boolean(hole)])
    directions = get_fixed_directions.Invoke(None, args)
    if directions is None:
        return None
    return [(direction - directions[0]) % 4 for direction in directions]


# A cut can subdivide a straight side. Only the sum of those two counts
# closes the lattice against the opposite edge.
assert fixed_directions([90]*4, [6, 3, 6, 3]) == [0, 1, 2, 3]
assert fixed_directions([90, 180, 90, 90, 90], [2, 4, 3, 6, 3]) == [0, 0, 1, 2, 3]
assert fixed_directions([90]*4, [6, 3, 5, 3]) is None

# At the inside corner of an L the boundary turns right. Around a
# rectangular hole all four corners turn right from the material side.
assert fixed_directions([90, 90, 90, 270, 90, 90], [6, 2, 4, 4, 2, 6]) == [0, 1, 2, 1, 2, 3]
assert fixed_directions([270]*4, [4, 2, 4, 2], hole=True) == [0, 3, 2, 1]
assert fixed_directions([180]*4, [2, 2, 2, 2]) is None


# Two chamfer endpoints can exchange the logical corner without moving the shared cut.
assert fixed_directions([150, 90, 120, 150, 90, 120], [2, 1, 5, 2, 2, 4]) is not None
assert fixed_directions([90, 180, 180, 90], [6, 3, 6, 3], turns=[0, 1, 1, 0]) is None

# Odd-sided junctions can close with one interior fan when each side has
# exactly the intervals needed by its neighbouring spokes.
fan = planner.Assembly.GetType("CaeMesh.PatchFan")
spokes = fan.GetMethod("GetSpokes", BindingFlags.Static | BindingFlags.NonPublic)
for sides in ([5, 5, 6], [7, 4, 6, 8, 5]):
    counts = spokes.Invoke(None, Array[Object]([Array[Int32](sides)]))
    assert counts is not None
    assert [counts[(i-1) % len(sides)] + counts[(i+1) % len(sides)] for i in range(len(sides))] == sides
for sides in ([5, 5, 5], [2, 3, 5]):
    assert spokes.Invoke(None, Array[Object]([Array[Int32](sides)])) is None

# The division solver sees one count per edge, even when two children use it.
regions = planner.Assembly.GetType("CaeMesh.GmshPatchRegions")
optimize_divisions = regions.GetMethod("OptimizeDivisions", BindingFlags.Static | BindingFlags.NonPublic)


def rectangle(face, vertices, edges, mapped=False):
    directions = Array[Int32]([0, 1, 2, 3]) if mapped else None
    return SubmapFace(face, Array[Int32](vertices), Array[Int32](edges), directions, Array[Double]([90]*4), None)


def optimized_counts(children, original, movable, ideal, minimums=None, parent=()):
    counts = Dictionary[Int32, Int32]()
    for edge, count in original.items():
        counts.Add(edge, count)
    adjustable = HashSet[Int32]()
    for edge in movable:
        adjustable.Add(edge)
    length = Func[Int32, Double](lambda edge: float(ideal[edge]))
    floors = Dictionary[Int32, Int32]()
    for edge, count in (minimums or {}).items():
        floors.Add(edge, count)
    args = Array[Object]([Array[SubmapFace](children), counts, adjustable, length, floors, Array[Int32](parent)])
    optimize_divisions.Invoke(None, args)
    return {edge: counts[edge] for edge in original}


# Both rectangles close when the existing shared cut gets one more interval.
children = [rectangle(1, [2, 3, 4, 1], [1, 2, 3, 4]),
            rectangle(2, [3, 2, 5, 6], [1, 5, 6, 7])]
starting = {1: 5, 2: 3, 3: 6, 4: 3, 5: 3, 6: 6, 7: 3}
balanced = starting.copy()
balanced[1] = 6
assert optimized_counts(children, starting, [1], balanced) == balanced
assert optimized_counts(children, starting, [], balanced) == starting
# A coarser cut would close both sides but would violate the specified size.
coarser = dict(starting)
coarser[3] = coarser[6] = 4
assert optimized_counts(children, coarser, [1], coarser, {1: 5}) == coarser
assert optimized_counts(children, coarser, [1], coarser)[1] == 4

# A split piece can have a different count from the original parent edge.
# Protect even parity on the fallback perimeter, including that original edge.
split_counts = dict(starting)
split_counts[6] = 7
split_counts[8] = 4
assert optimized_counts(children, split_counts, [1, 6], split_counts)[6] == 6
parent = [8, 3, 4, 5, 6, 7]
assert optimized_counts(children, split_counts, [1, 6], split_counts, parent=parent) == split_counts

# The opposite shared cuts of a mapped middle rectangle must move together.
children = [rectangle(1, [2, 1, 5, 6], [11, 15, 16, 17]),
            rectangle(2, [1, 2, 3, 4], [11, 12, 13, 14], mapped=True),
            rectangle(3, [4, 3, 7, 8], [13, 18, 19, 20])]
starting = {11: 5, 12: 3, 13: 5, 14: 3, 15: 3, 16: 6, 17: 3, 18: 3, 19: 6, 20: 3}
balanced = starting.copy()
balanced[11] = balanced[13] = 6
assert optimized_counts(children, starting, [11, 13], balanced) == balanced
assert optimized_counts(children, starting, [11], balanced) == starting

# Keeping the other end of the strip at its original division count is
# necessary when one of the neighbours cannot close its second side.
conflict = dict(starting)
conflict[18] = 5
assert optimized_counts(children, conflict, [11, 13], balanced) == conflict

# The slanted shoulder admits a short cut between its existing corners.
# The resulting web has four logical sides, although the cut is too oblique
# for a strict rectangular strip. The bore must stay whole on the far pad.
offset_shoulder = polygon([(0, 0), (7, 0), (7, 2), (22, 2), (22, 0), (32, 0), (32, 2),
                           (44, 2), (45.6, -2), (57, -2), (62, 3), (62, 15), (44, 15),
                           (42.4, 11), (32, 11), (32, 14), (22, 14), (22, 4), (7, 4), (7, 7), (0, 7)])
shoulder_walls = [offset_shoulder[6], offset_shoulder[13]]
split_wall = offset_shoulder[:-1] + [[(0, 7), (0, 3.5)], [(0, 3.5), (0, 0)]]
variants = [(offset_shoulder, 0, 1), (offset_shoulder[5:] + offset_shoulder[:5], 0.71, 0.3),
            (split_wall[12:] + split_wall[:12], -0.38, 35)]
for boundary, angle, scale in variants:
    mapped_rims = []
    bore = len(boundary) + 1
    result = plan([boundary, circle(53, 8, 2)], angle, scale, intact=[bore], mapped_rims=mapped_rims)
    assert result and result[0] <= 5, result
    walls = {boundary.index(wall) + 1 for wall in shoulder_walls}
    assert any(walls <= rim for rim in mapped_rims), (result, mapped_rims)


# Tied assignments of a double chamfer must not shear the rows of a
# long arm. Reversing the unequal side counts should preserve the layout.
plan = planner.GetMethod("FindDirections", BindingFlags.Static | BindingFlags.NonPublic)
angles = Array[Double]([90, 135, 135, 135, 135, 90])
for left, right in [(12, 14), (14, 12)]:
    counts = Array[Int32]([left, 3, 3, 3, right, 4])
    args = Array[Object]([angles, None, counts, Boolean(False), Boolean(True)])
    directions = plan.Invoke(None, args)
    assert [(direction - directions[0]) % 4 for direction in directions] == [0, 0, 1, 2, 2, 3]

print("TEST PASSED")
