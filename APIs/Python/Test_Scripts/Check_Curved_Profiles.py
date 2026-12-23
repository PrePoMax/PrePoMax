# See Models/Generators/Make_Curved_Round_Profiles.py for the profiles and the drilling directions.

from collections import Counter
import math
import os
from System import Console
from System.IO import StringWriter

# Expected number of patches. The first face is a control with square shoulders.
PROFILES = [0, 8, 6, 6, 8, 6, 6, 6, 6, 7, 9, 8, 8, 8, 8, 10]
PERFORATIONS = [10, 8, 8, 9, 9, 9, 9, 9, 12, 12, 15, 12]
DENSE = [16, 20, 15, 15, 18, 18]
CLUSTERS = [12, 12, 10, 10, 12, 13, 16, 12, 12, 10, 10, 12]
CROWNS = [14, 22, 22, 16, 17, 25, 10, 14, 24, 24, 14, 14]
FORKS = [12, 12, 12, 10, 11, 10, 8, 14, 14, 12, 16, 12]
RIMS = [12, 13, 14, 12, 0, 12, 12, 10, 10, 14, 14, 14]
SADDLES = [12, 12, 12, 12, 14, 14, 16, 16, 28, 28, 21, 21]
WINDOWS = [16, 16, 20, 20, 24, 24, 24, 24, 18, 18, 18, 18]
TORI = [12, 12, 18, 18, 20, 20, 24, 24, 28, 26, 24, 24]
RADIAL = [18, 18, 20, 20, 18, 18, 22, 22, 22, 26, 32, 32]
MANIFOLD = [24, 24, 26, 26, 28, 28, 32, 30, 24, 22, 26, 26]
ROTORS = [24, 24, 33, 33, 27, 27, 42, 42, 35, 35, 49, 49]
IMPELLERS = [27, 27, 30, 30, 24, 24, 36, 35, 24, 24, 46, 42]
LOBES = [16, 16, 20, 20, 25, 18, 36, 42, 48, 48, 72, 72]
FLANGES = [28, 28, 20, 20, 36, 36, 42, 42, 42, 42, 52, 48]
COVERS = [30, 30, 36, 36, 40, 40, 33, 32, 40, 40, 52, 52]
SHIELDS = [51, 49, 46, 40, 58, 56, 65, 63, 70, 70, 78, 78]
JETS = [57, 60, 64, 64, 72, 72, 80, 80, 80, 80, 82, 70]
ARCS = [12, 12, 24, 24, 26, 26, 20, 20, 60, 50, 65, 64]
ECCENTRIC = [16, 16, 31, 31, 42, 42, 37, 36, 65, 65, 75, 75]
BANKS = [27, 27, 36, 36, 32, 32, 45, 45, 48, 48, 62, 62]
ELBOWS = [28, 28, 39, 39, 40, 39, 58, 58, 62, 62, 76, 76]
CLIPPED = [33, 33, 54, 54, 57, 56, 66, 65, 66, 67, 97, 98]
TAPERS = [33, 33, 54, 54, 57, 56, 66, 65, 66, 67, 97, 98]
OPENINGS = [1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 3, 2, 2, 2, 2, 3, 4, 3, 3, 3, 4, 4, 4, 4, 6, 6, 8, 5, 9, 12, 7, 7, 8, 8,
            5, 5, 5, 4, 5, 6, 7, 5, 5, 4, 3, 5, 8, 9, 9, 7, 8, 10, 5, 6, 11, 11, 6, 6,
            4, 4, 4, 3, 3, 2, 2, 4, 4, 3, 5, 2, 4, 3, 4, 5, 4, 5, 5, 3, 3, 4, 4, 4,
            5, 5, 4, 4, 5, 5, 6, 6, 11, 11, 8, 8,
            5, 5, 9, 9, 11, 11, 11, 11, 8, 8, 8, 8,
            5, 5, 8, 8, 6, 6, 13, 13, 11, 11, 11, 11,
            10, 10, 9, 9, 8, 8, 8, 8, 10, 10, 13, 13,
            11, 11, 11, 11, 15, 15, 13, 13, 8, 8, 11, 11,
            9, 9, 12, 12, 10, 10, 19, 19, 15, 15, 22, 22,
            10, 10, 11, 11, 13, 13, 16, 16, 9, 9, 19, 19,
            5, 5, 6, 6, 10, 10, 15, 15, 17, 17, 19, 19,
            9, 9, 6, 6, 13, 13, 15, 15, 17, 17, 19, 19,
            13, 13, 16, 16, 15, 15, 11, 11, 15, 15, 19, 19,
            22, 22, 25, 25, 25, 25, 28, 28, 31, 31, 37, 37,
            25, 25, 25, 25, 28, 28, 31, 31, 31, 31, 37, 37,
            4, 4, 7, 7, 11, 11, 9, 9, 21, 21, 22, 22,
            5, 5, 11, 11, 16, 16, 13, 13, 21, 21, 29, 29,
            10, 10, 13, 13, 12, 12, 15, 15, 17, 17, 20, 20,
            9, 9, 12, 12, 13, 13, 21, 21, 20, 20, 25, 25,
            12, 12, 18, 18, 20, 20, 26, 26, 25, 25, 35, 35,
            12, 12, 18, 18, 20, 20, 26, 26, 25, 25, 35, 35]


def bernstein(t):
    return [(1-t)**3, 3*t*(1-t)**2, 3*t*t*(1-t), t**3]


def residual(index, point):
    x, y, z = point
    offset = index
    for group in (PROFILES, PERFORATIONS, DENSE, CLUSTERS, CROWNS, FORKS, RIMS, SADDLES, WINDOWS, TORI, RADIAL, MANIFOLD,
                  ROTORS, IMPELLERS, LOBES, FLANGES, COVERS, SHIELDS, JETS, ARCS, ECCENTRIC, BANKS, ELBOWS, CLIPPED):
        if offset < len(group):
            break
        offset -= len(group)
    x -= 300 * offset
    if 274 <= index < 298:
        slope = 0.68 if index % 2 else 0.30
        return (math.hypot(x, y) - (57 + (40-z)*slope)) / math.hypot(1, slope)
    if 118 <= index < 130 or 154 <= index < 178 or 202 <= index < 214 or 238 <= index < 250:
        return math.hypot(x, y, z) - 60 if index % 2 else math.hypot(x, y) - 46
    if 106 <= index < 118 or 130 <= index < 142 or 178 <= index < 190 or 214 <= index < 238 or 262 <= index < 274:
        return math.hypot(math.hypot(x, y) - 120, z) - 46
    if index in (0, 1, 2, 6, 9, 11, 14, 16, 18, 20, 23, 24, 26, 28, 30, 32, 34, 37, 40, 42, 44, 46, 50, 52, 55,
                 58, 61, 64, 67, 74, 77, 79, 94, 98, 101, 102):
        return math.hypot(x, y) - 80
    if index == 5 or 70 <= index <= 73:
        return math.hypot(x, y) - (80 - 0.3*z)
    if index in (3, 8, 13, 17, 21, 25, 29, 33, 35, 39, 43, 47, 49, 54, 57, 59, 62, 65, 68, 76, 78, 80, 95, 97, 99, 103, 105):
        return math.sqrt(x*x + y*y + z*z) - 80
    heights = [(0, 14, 16, 2), (23, 46, 49, 21), (25, 49, 42, 18), (3, 15, 12, 0)]
    if 82 <= index < 94 or 142 <= index < 154 or 190 <= index < 202 or 250 <= index < 262:
        if index % 2 == 0:
            heights = [[(34 + 14 * (i-1.5) * (j-1.5))/0.85 for j in range(4)] for i in range(4)]
        else:
            heights = [(15, 20, 20, 15), (88, 52, 48, 80), (-12, 24, 28, -8), (57, 48, 52, 60)]
    u, v = bernstein(x/130), bernstein(y/100)
    return z - 0.85 * sum(u[i]*v[j]*heights[i][j] for i in range(4) for j in range(4))


# Derivatives of the eight-node serendipity shape functions at the corners,
# edge midpoints, centre and the four 2-by-2 Gauss points.
def derivatives(r, s):
    dr, ds = [], []
    for a, b in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
        dr.append(0.25*a*(1+b*s)*(2*a*r+b*s))
        ds.append(0.25*b*(1+a*r)*(a*r+2*b*s))
    dr.extend((-r*(1-s), 0.5*(1-s*s), -r*(1+s), -0.5*(1-s*s)))
    ds.extend((-0.5*(1-r*r), -s*(1+r), 0.5*(1-r*r), -s*(1-r)))
    return dr, ds


GAUSS = 1/math.sqrt(3)
SAMPLES = [derivatives(r, s) for coords in ((-1, 0, 1), (-GAUSS, GAUSS)) for r in coords for s in coords]


def check_quadratic(cell, xyz, normal):
    axes = list(zip(*(xyz[n] for n in cell)))
    for dr, ds in SAMPLES:
        u = [sum(a*b for a, b in zip(row, dr)) for row in axes]
        v = [sum(a*b for a, b in zip(row, ds)) for row in axes]
        jacobian = sum((u[k-2]*v[k-1] - u[k-1]*v[k-2])*normal[k] for k in range(3))
        assert jacobian > 0, (cell, jacobian)


def boundary_spacing(edges, xyz):
    lengths = {}
    for (a, b), count in edges.items():
        if count == 1:
            length = math.dist(xyz[a], xyz[b])
            lengths.setdefault(a, []).append(length)
            lengths.setdefault(b, []).append(length)
    jumps = sum(max(row) > 2 * min(row) for row in lengths.values())
    return jumps, len(lengths)


def boundary_deviation(edges, xyz):
    # At regular boundary nodes compare the inward edge with the bisector of the two boundary segments.
    boundary = {}
    interior = {}
    for (a, b), count in edges.items():
        neighbours = boundary if count == 1 else interior
        neighbours.setdefault(a, []).append(b)
        neighbours.setdefault(b, []).append(a)
    angles = []
    for b, ends in boundary.items():
        if len(ends) != 2 or len(interior.get(b, [])) != 1:
            continue
        def unit(i):
            v = [x-y for x, y in zip(xyz[i], xyz[b])]
            return [x/math.hypot(*v) for x in v]
        a, c = map(unit, ends)
        if sum(x*y for x, y in zip(a, c)) > -math.cos(math.radians(30)):
            continue
        tangent = [x-y for x, y in zip(a, c)]
        inward = unit(interior[b][0])
        cosine = sum(x*y for x, y in zip(inward, tangent)) / math.hypot(*tangent)
        angles.append(math.degrees(math.asin(min(1, abs(cosine)))))
    assert angles
    return sorted(angles)[int(0.95 * (len(angles)-1))]


def sharp_turns(cells, xyz):
    # Follow the two opposite edge pairs at each regular interior node. Project onto
    # the local tangent plane so the shell curvature does not count as a row kink.
    around = {}
    for q in cells:
        for i, b in enumerate(q):
            around.setdefault(b, {})[q[(i+1) % 4]] = q[i-1]
    result = 0
    for b, adjacent in around.items():
        if len(adjacent) != 4 or set(adjacent) != set(adjacent.values()):
            continue
        vectors = {a: [x-y for x, y in zip(xyz[a], xyz[b])] for a in adjacent}
        normal = [0.0, 0.0, 0.0]
        for a, c in adjacent.items():
            u, v = vectors[a], vectors[c]
            for k in range(3):
                normal[k] += u[k-2]*v[k-1] - u[k-1]*v[k-2]
        normal = [x/math.hypot(*normal) for x in normal]
        for a, u in vectors.items():
            along = sum(x*y for x, y in zip(u, normal))
            vectors[a] = [x-along*y for x, y in zip(u, normal)]
        for a in adjacent:
            c = adjacent[adjacent[a]]
            if a < c:
                u, v = vectors[a], vectors[c]
                cosine = -sum(x*y for x, y in zip(u, v)) / (math.hypot(*u)*math.hypot(*v))
                if cosine < math.cos(math.radians(30)):
                    result += 1
    return result


def check_grid(pmx, index, part, size):
    mesh = next(p for p in pmx.model.parts if p.name == part.name)
    xyz = dict(zip(map(int, mesh.get_node_ids()), map(list, mesh.get_node_coordinates())))
    data = pmx.model.elements.get_data()
    rows = {int(e): i for i, e in enumerate(data.ids)}
    conn = data.connectivity
    edges, incidence = Counter(), Counter()
    midsides = {}
    worst_cosine = 0.0
    skewed = 0
    worst_ratio = 1.0
    # Four-mm cases with abrupt turns between cut lines or at the next row.
    turn_limits = {83: 110, 107: 38, 112: 138, 115: 99, 117: 60, 120: 92}
    inspect_turns = size == 4 and index in turn_limits
    cells = []
    elements = list(mesh.get_element_ids())
    for element in elements:
        row = rows[int(element)]
        assert int(data.node_counts[row]) == 8
        start = int(data.offsets[row])
        cell = [int(conn[start+i]) for i in range(8)]
        assert len(set(cell)) == 8
        incidence.update(cell[:4])
        if inspect_turns:
            cells.append(cell[:4])
        lengths = []
        normals = []
        for i in range(4):
            edge = tuple(sorted((cell[i], cell[(i+1) % 4])))
            edges[edge] += 1
            assert midsides.setdefault(edge, cell[4+i]) == cell[4+i]
            p, a, b = xyz[cell[i]], xyz[cell[(i+1) % 4]], xyz[cell[(i-1) % 4]]
            u, v = [a[j]-p[j] for j in range(3)], [b[j]-p[j] for j in range(3)]
            normals.append([u[k-2]*v[k-1] - u[k-1]*v[k-2] for k in range(3)])
            lengths.append(math.hypot(*u))
            cosine = abs(sum(x*y for x, y in zip(u, v))) / (math.hypot(*u)*math.hypot(*v))
            worst_cosine = max(worst_cosine, cosine)
            if cosine > 0.6:
                skewed += 1
        normal = [sum(c) for c in zip(*normals)]
        assert all(sum(a*b for a, b in zip(n, normal)) > 0 for n in normals), (index, size, element)
        check_quadratic(cell, xyz, normal)
        worst_ratio = max(worst_ratio, max(lengths)/min(lengths))
    if inspect_turns:
        turns = sharp_turns(cells, xyz)
        assert turns <= turn_limits[index], (index, size, turns)
    assert max(edges.values()) == 2
    assert len(incidence) - len(edges) + len(elements) == 1 - OPENINGS[index]
    boundary = {n for edge, count in edges.items() if count == 1 for n in edge}
    irregular = [count for n, count in incidence.items() if n not in boundary and count != 4]
    # Each U-shaped notch adds two convex corners to the smooth perimeter.
    notches = 1 if index in (11, 12, 13) else 0
    if 58 <= index < 70:
        notches = 1 if index < 64 else 2 if index < 69 else 3
    if 70 <= index < 82:
        notches = (1, 1, 2, 0, 0, 0, 0, 0, 0, 2, 2, 2)[index-70]
    if 82 <= index < 94:
        notches = 2 if index in (84, 85) else 3 if index in (92, 93) else 0
    if index in (110, 111, 114, 115, 124, 125, 126, 127, 138, 139, 140, 141):
        notches = 2
    if index in (162, 163):
        notches = 4
    if 166 <= index < 178:
        notches = 4 + (index - 166) // 2
    if 178 <= index < 190:
        notches = 4 + (index - 178) // 2
    if 190 <= index < 202:
        notches = (0, 0, 2, 4, 4, 4)[(index-190)//2]
    if 214 <= index < 226:
        notches = (0, 8, 9, 0, 10, 0)[(index-214)//2]
    if 236 <= index < 238:
        notches = 6
    if 246 <= index < 250:
        notches = 8
    if 250 <= index < 262:
        notches = (0, 2, 0, 2, 2, 4)[(index-250)//2]
    if 262 <= index < 274:
        notches = (2, 4, 2, 2, 4, 4)[(index-262)//2]
    if 274 <= index < 298:
        notches = 4 if (index-274) % 12 in (2, 3) else 2
    corners = 4 if 74 <= index < 82 else 0
    expected = 4 * (OPENINGS[index] - 1) + 2 * notches + corners
    # Each flared sector adds exactly one 3/5 pair. Keep the topological charge, the
    # number of transitions and the uninterrupted first row as separate invariants.
    pairs = {11: 2, 12: 2, 13: 2, 15: 4, 17: 2, 18: 2, 19: 2, 28: 4,
             34: 2, 35: 2, 37: 4, 38: 4, 39: 4, 40: 4, 43: 1, 45: 1,
             50: 2, 56: 1, 57: 1, 61: 2, 67: 2, 69: 2, 96: 2, 100: 2,
             102: 2, 103: 1, 104: 2}.get(index, 0)
    if 82 <= index < 94:
        # Two transitions per microscopic trim, in addition to those in the flared sectors.
        pairs = (4, 4, 4, 4, 2, 2, 2, 2, 2, 2, 8, 8)[index-82]
    if 106 <= index < 118:
        # A trim can cross the refinement threshold as the background pitch changes.
        trims = {3: (0, 0, 0, 0, 0, 1, 2, 2, 1, 1, 1, 0),
                 4: (0, 1, 0, 0, 0, 1, 2, 2, 1, 1, 1, 0),
                 5: (1, 2, 0, 1, 0, 2, 2, 2, 1, 1, 1, 0)}
        pairs = 2 * trims[size][index-106]
    if index in (126, 128):
        pairs = 4
    if index == 127 and size == 5:
        pairs = 8
    if 130 <= index < 142:
        # Splitting a six-way junction off-centre adds one additional 3/5 pair.
        transitions = {3: (4, 0, 8, 0, 16, 0, 8, 0, 0, 0, 8, 4),
                       4: (4, 0, 8, 0, 17, 8, 8, 0, 0, 0, 8, 6),
                       5: (4, 0, 8, 10, 17, 8, 8, 0, 0, 2, 8, 6)}
        pairs = transitions[size][index-130]
    if 142 <= index < 154:
        # Count independent transitions on both ends of a shared arc.
        transitions = {3: (2, 2, 3, 4, 2, 2, 4, 4, 10, 10, 0, 0),
                       4: (2, 2, 3, 4, 2, 2, 4, 4, 10, 10, 0, 0),
                       5: (2, 2, 3, 4, 2, 2, 4, 4, 10, 12, 0, 0)}
        pairs = transitions[size][index-142]
    if 142 <= index < 166:
        # Count large pitch changes across CAD splits as well as within a curve.
        jumps, total = boundary_spacing(edges, xyz)
        assert jumps <= 0.05 * total, (index, size, jumps, total)
    if 154 <= index < 166:
        pairs = (0, 2, 0, 0, 0 if size == 3 else 4, 4, 0 if size == 3 else 2, 0, 0, 0, 8, 4)[index-154]
    if 166 <= index < 178:
        pairs = (0, 0, 0, 0, 0, 4, 3, 7, 0, 0, 1, 1)[index-166]
    if 178 <= index < 190:
        # A microscopic trim can need a graded band. Bound the transitions independently
        # of the pairing check so that a six-way junction can never replace two fives.
        pairs = irregular.count(3)
        assert pairs <= (0, 0, 0, 6, 6, 0, 3, 8, 4, 6, 8, 10)[index-178], (index, size, pairs)
    if 190 <= index < 202:
        pairs = irregular.count(3)
        assert pairs <= (10 if index < 194 else 4), (index, size, pairs)
    if 202 <= index < 214:
        pairs = irregular.count(3)
        assert pairs <= 12, (index, size, pairs)
    if 214 <= index < 226:
        pairs = irregular.count(3)
        assert pairs <= 24, (index, size, pairs)
    if 226 <= index < 238:
        pairs = irregular.count(3)
        assert pairs <= (0, 0, 2, 4, 0, 4, 6, 6, 12, 12, 12, 10)[index-226], (index, size, pairs)
    if 238 <= index < 250:
        pairs = irregular.count(3)
        assert pairs <= (0, 0, 6, 6, 0, 0, 0, 0, 0, 0, 0, 0)[index-238], (index, size, pairs)
    if 250 <= index < 262:
        pairs = irregular.count(3)
        assert pairs <= (6, 8, 8, 6, 10, 16)[(index-250)//2], (index, size, pairs)
    if 262 <= index < 274:
        pairs = irregular.count(3)
        assert pairs <= 16, (index, size, pairs)
    if 274 <= index < 298:
        pairs = irregular.count(3)
        assert pairs <= 16, (index, size, pairs)
    assert Counter(irregular) == Counter([3] * pairs + [5] * (expected + pairs)), (index, size, irregular)
    first_row = {n for edge in edges if boundary.intersection(edge) for n in edge} - boundary
    if index in (196, 197):
        # The central bore and its two flanking windows share very narrow ligaments.
        assert sum(incidence[n] != 4 for n in first_row) <= 16, (index, size)
    elif 214 <= index < 226 and notches > 0:
        assert sum(incidence[n] != 4 for n in first_row) <= 10 * notches, (index, size)
    elif 226 <= index < 238:
        # The small bore and the slot tip can share a ligament narrower than one nominal interval.
        limit = (0, 0, 28, 32, 16, 24, 0, 0, 0, 0, 48, 48)[index-226]
        assert sum(incidence[n] != 4 for n in first_row) <= limit, (index, size, sum(incidence[n] != 4 for n in first_row))
    elif 258 <= index < 260:
        # The central fastener lies in the narrow gap between opposing curved slots.
        assert sum(incidence[n] != 4 for n in first_row) <= 10, (index, size)
    elif 262 <= index < 274:
        limit = (12, 32, 12, 12, 48, 0)[(index-262)//2]
        assert sum(incidence[n] != 4 for n in first_row) <= limit, (index, size)
    elif 274 <= index < 298:
        limit = (0, 40, 0, 0, 0, 4)[((index-274) % 12)//2]
        assert sum(incidence[n] != 4 for n in first_row) <= limit, (index, size)
    elif 246 <= index < 248:
        # The outer bolt holes and scallops compete for the same narrow ligament.
        assert sum(incidence[n] != 4 for n in first_row) <= 32, (index, size)
    elif 178 <= index < 190:
        assert sum(incidence[n] != 4 for n in first_row) <= (0, 0, 4, 4, 0, 0, 36, 40, 0, 0, 52, 52)[index-178], (index, size)
    elif 172 <= index < 178:
        # In a narrow ligament the fan may meet the rim after one row. Retain all other incidence checks.
        assert sum(incidence[n] != 4 for n in first_row) <= (60, 44, 64, 64, 82, 82)[index-172], (index, size)
    else:
        assert all(incidence[n] == 4 for n in first_row), (index, size, "irregular node next to boundary")
    error = max(abs(residual(index, xyz[node])) for node in incidence)
    print(part.name, size, len(elements), "quads, worst angle deviation", math.degrees(math.asin(worst_cosine)),
          "worst edge ratio", worst_ratio, "corner node surface error", error)
    assert error < 0.01 and worst_cosine < 0.80, (index, size, error, worst_cosine)
    assert worst_ratio < 5, (index, size, worst_ratio)
    if 82 <= index < 94:
        deviation = boundary_deviation(edges, xyz)
        assert deviation < (21 if size == 4 else 26), (index, size, deviation)
        assert worst_ratio < 3.5 and worst_cosine < (0.68 if size == 4 else 0.74), (index, size, worst_ratio, worst_cosine)
        if index not in (86, 87):
            # Preserve the two fixed CAD vertices and resolve the intervening edge with a local grade.
            shortest = min(math.dist(xyz[a], xyz[b]) for (a, b), count in edges.items() if count == 1)
            assert 0.00001 < shortest < 0.0001, (index, size, shortest)
        return
    if 106 <= index < 118:
        deviation = boundary_deviation(edges, xyz)
        assert deviation < (19 if size == 4 else 25), (index, size, deviation)
        assert worst_ratio < 3.5 and worst_cosine < (0.70 if size == 4 else 0.76), (index, size, worst_ratio, worst_cosine)
        return
    if 118 <= index < 130:
        deviation = boundary_deviation(edges, xyz)
        if index == 127 and size == 4:
            # Fitting the parallel slots must not concentrate the skew in the web above them.
            assert worst_cosine < 0.605 and deviation < 11, (index, size, deviation, worst_cosine)
        if index in (122, 123):
            # Two tilted slots flank the central pair of bores. Keep the clustered layout.
            assert deviation < 19 and worst_cosine < 0.63 and worst_ratio < 3.3, (index, size, deviation, worst_cosine, worst_ratio)
        assert deviation < (23 if size == 4 else 31), (index, size, deviation)
        assert worst_ratio < (3.5 if size == 4 else 4) and worst_cosine < 0.76, (index, size, worst_ratio, worst_cosine)
        return
    if 130 <= index < 142:
        deviation = boundary_deviation(edges, xyz)
        assert deviation < 26, (index, size, deviation)
        if index == 135 and size == 3:
            assert deviation < 16 and skewed < 0.025 * 4 * len(elements), (deviation, skewed)
        assert worst_ratio < 3.5 and worst_cosine < (0.72 if size == 4 else 0.75), (index, size, worst_ratio, worst_cosine)
        return
    if 142 <= index < 154:
        deviation = boundary_deviation(edges, xyz)
        # A good minimum alone can hide a wide band of skewed cells.
        assert skewed < 0.055 * 4 * len(elements), (index, size, skewed, len(elements))
        assert deviation < 28, (index, size, deviation)
        assert worst_ratio < 3.5 and worst_cosine < 0.74, (index, size, worst_ratio, worst_cosine)
        return
    if 154 <= index < 166:
        deviation = boundary_deviation(edges, xyz)
        assert deviation < (23 if size == 4 else 29), (index, size, deviation)
        assert worst_ratio < (3.5 if size == 4 else 4) and worst_cosine < 0.74, (index, size, worst_ratio, worst_cosine)
        return
    if 166 <= index < 178:
        deviation = boundary_deviation(edges, xyz)
        assert deviation < (37 if index == 176 else 25), (index, size, deviation)
        if index in (166, 167):
            assert worst_cosine < 0.56 and deviation < (9 if index == 167 else 8), (index, size, worst_cosine, deviation)
        assert worst_ratio < 3.5 and worst_cosine < (0.76 if index >= 176 else 0.73), (index, size, worst_ratio, worst_cosine)
        return
    if 178 <= index < 190:
        deviation = boundary_deviation(edges, xyz)
        assert worst_ratio < 3.5 and worst_cosine < 0.76, (index, size, worst_ratio, worst_cosine)
        assert deviation < 24, (index, size, deviation)
        if index <= 183 and size == 4:
            assert worst_cosine < 0.61 and deviation < 15, (index, size, worst_cosine, deviation)
        return
    if 190 <= index < 202:
        deviation = boundary_deviation(edges, xyz)
        assert worst_ratio < 3.5 and worst_cosine < 0.76, (index, size, worst_ratio, worst_cosine)
        assert deviation < 17, (index, size, deviation)
        if index in (190, 191, 192, 200) and size == 4:
            assert deviation < 12 and worst_cosine < 0.63, (index, size, deviation, worst_cosine)
        return
    if 202 <= index < 214:
        deviation = boundary_deviation(edges, xyz)
        assert worst_ratio < 3.5 and worst_cosine < 0.73, (index, size, worst_ratio, worst_cosine)
        assert deviation < 17 and skewed < 0.05 * 4 * len(elements), (index, size, deviation, skewed)
        return
    if 214 <= index < 226:
        deviation = boundary_deviation(edges, xyz)
        assert worst_ratio < 3.5 and worst_cosine < 0.75, (index, size, worst_ratio, worst_cosine)
        assert deviation < 20 and skewed < 0.05 * 4 * len(elements), (index, size, deviation, skewed)
        return
    if 226 <= index < 238:
        deviation = boundary_deviation(edges, xyz)
        limit = (19, 13, 17, 20, 30, 30, 25, 20, 18, 19, 20, 18)[index-226]
        assert worst_ratio < 3.5 and worst_cosine < 0.76, (index, size, worst_ratio, worst_cosine)
        assert deviation < limit and skewed < 0.10 * 4 * len(elements), (index, size, deviation, skewed)
        return
    if 238 <= index < 250:
        deviation = boundary_deviation(edges, xyz)
        limit = (14, 14, 13, 13, 9, 9, 15, 18, 18, 18, 20, 15)[index-238]
        assert worst_ratio < 3.5 and worst_cosine < 0.76, (index, size, worst_ratio, worst_cosine)
        assert deviation < limit and skewed < 0.10 * 4 * len(elements), (index, size, deviation, skewed)
        return
    if 250 <= index < 262:
        deviation = boundary_deviation(edges, xyz)
        shortest = min(math.dist(xyz[a], xyz[b]) for (a, b), count in edges.items() if count == 1)
        assert 0.00001 < shortest < 0.0001, (index, size, shortest)
        assert worst_ratio < 3.5 and worst_cosine < 0.76, (index, size, worst_ratio, worst_cosine)
        assert deviation < 19 and skewed < 0.1 * 4 * len(elements), (index, size, deviation, skewed)
        return
    if 262 <= index < 274:
        deviation = boundary_deviation(edges, xyz)
        assert worst_ratio < 3.5 and worst_cosine < 0.76, (index, size, worst_ratio, worst_cosine)
        assert deviation < 22 and skewed < 0.1 * 4 * len(elements), (index, size, deviation, skewed)
        return
    if 274 <= index < 298:
        deviation = boundary_deviation(edges, xyz)
        assert worst_ratio < 3.5 and worst_cosine < 0.76, (index, size, worst_ratio, worst_cosine)
        assert deviation < 22 and skewed < 0.1 * 4 * len(elements), (index, size, deviation, skewed)
        return
    if 94 <= index < 106:
        deviation = boundary_deviation(edges, xyz)
        assert deviation < (19 if size == 4 else 29), (index, size, deviation)
        assert worst_ratio < 3.5 and worst_cosine < 0.66, (index, size, worst_ratio, worst_cosine)
        return
    if size == 4:
        deviation = boundary_deviation(edges, xyz)
        if index >= 70:
            assert deviation < (13 if index >= 77 else 22), (index, size, deviation)
            assert worst_ratio < 3.3 and worst_cosine < 0.7, (index, worst_ratio, worst_cosine)
            return
        if index >= 58:
            assert deviation < 24 and worst_ratio < 4.1 and worst_cosine < 0.65, (index, deviation, worst_ratio, worst_cosine)
            return
        if index >= 46:
            # The B-spline trims include a 0.039 mm segment between fixed vertices.
            assert deviation < (32 if index == 56 else 29 if index == 48 else 26), (index, size, deviation)
            assert worst_ratio < 4.4 and worst_cosine < 0.74, (index, worst_ratio, worst_cosine)
            return
        if index >= 34:
            assert deviation < (28 if index in (40, 44) else 21), (index, size, deviation)
            assert worst_ratio < 4.2 and worst_cosine < 0.72, (index, worst_ratio, worst_cosine)
            if index in (34, 35, 36, 37):
                assert worst_cosine < (0.63 if index == 34 else 0.59) and deviation < 13, (index, worst_cosine, deviation)
            return
        assert deviation < 23, (index, size, deviation)
        assert worst_ratio < 3.6 and worst_cosine < 0.73, (index, worst_ratio, worst_cosine)
        if index in (11, 12, 13, 17, 18, 19):
            assert deviation < 15 and worst_cosine < 0.67, (index, deviation, worst_cosine)
        if index in (24, 25):
            assert deviation < 5 and worst_cosine < 0.6, (index, deviation, worst_cosine)


def run(pmx, parts, patches, first):
    items = pmx.model.mesh.setup_items
    assert len(parts) == len(patches)
    for i, part in enumerate(sorted(parts, key=lambda p: p.get_bounding_box()[0])):
        index = first + i
        sample_sizes = (2, 6, 11, 17, 18, 20, 23, 34, 35, 36, 37, 39, 40, 43, 44, 46, 52, 53, 56, 58, 62, 64, 67, 68, 69,
                        70, 71, 72, 75, 76, 77, 78, 79, 80, 81)
        for size in ((4, 3, 5) if index >= 82 or index in sample_sizes else (4,)):
            items.add_meshing_parameters("Size", pmx.create.selection_by_ids("geometry", "parts", "parts", [part.id]),
                                         relative_size=False, max_size=size, min_size=size/10)
            items.add_shell_gmsh("Shell", pmx.create.selection_by_ids("geometry", "geometry", "parts", [part.id]),
                                 algorithm_recombine="QuadDominant")
            # A single Gmsh run can exceed the 500 lines kept by the output pane.
            # Capture just this call, then replay it to the runner even on failure.
            previous = Console.Out
            capture = StringWriter()
            try:
                Console.SetOut(capture)
                report = pmx.model.mesh.generate(part.name)
            finally:
                Console.SetOut(previous)
                text = capture.ToString()
                capture.Dispose()
                previous.Write(text)
            assert not report[part.name], report[part.name]
            lines = text.splitlines()
            assert any(line.rstrip().endswith("Create mesh: " + part.name) for line in lines), (part.name, size)
            if patches[i]:
                expected = "split into " + str(patches[i]) + " curved patches."
                messages = [line.strip() for line in lines if "curved patches" in line or "meshed free" in line]
                assert any(expected in line for line in messages), (part.name, size, expected, messages)
            check_grid(pmx, index, part, size)
            items.remove(["Shell", "Size"])


def check_profiles(pmx, directory, start, end):
    # Keep global indices stable when the regression is run as separate batches.
    models = [
        ("round_profiles", PROFILES), ("perforations", PERFORATIONS), ("dense_arrays", DENSE),
        ("clusters", CLUSTERS), ("crowns", CROWNS), ("forks", FORKS),
        ("rims", RIMS), ("saddles", SADDLES), ("windows", WINDOWS),
        ("tori", TORI), ("radial", RADIAL), ("manifold", MANIFOLD),
        ("rotors", ROTORS), ("impellers", IMPELLERS), ("lobes", LOBES),
        ("flanges", FLANGES), ("covers", COVERS), ("shields", SHIELDS),
        ("jets", JETS), ("arcs", ARCS), ("eccentric", ECCENTRIC), ("banks", BANKS), ("elbows", ELBOWS),
        ("clipped", CLIPPED), ("tapers", TAPERS),
    ]
    first = 0
    started = False
    for name, patches in models:
        if name == start:
            parts = list(pmx.model.geometry.parts)
            started = True
        elif started:
            known = {part.name for part in pmx.model.geometry.parts}
            pmx.import_file(os.path.join(directory, "Models", "curved_" + name + ".brep"))
            parts = [part for part in pmx.model.geometry.parts if part.name not in known]
        if started:
            run(pmx, parts, patches, first)
            if name == end:
                return
        first += len(patches)
    raise ValueError((start, end))
