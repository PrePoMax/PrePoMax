#PrePoMax Python Script
# PrePoMax.com -f developable_webs.brep -u MM_TON_S_C --script Test_Model_Meshing_Developable_Webs.py -g No -x Yes -w <dir>
#Expected process exit code 0.
#
# Panels from Make_Curved_Shoulders.write_face at x = 0, 300, 600. The cylinder and first cone
# have staggered windows (-38, -6, 9, 83), (1, 39, 14, 92). The second cone has (-34, 29, 9, 69).
# The old chart could have good angles and still compress a row by a factor of 18 or more.
import math
from collections import Counter

items = pmx.model.mesh.setup_items
parts = sorted(pmx.model.geometry.parts, key=lambda p: p.get_bounding_box()[0])
assert len(parts) == 3
for index, part in enumerate(parts):
    items.add_meshing_parameters("Size", pmx.create.selection_by_ids("geometry", "parts", "parts", [part.id]),
                                 relative_size=False, max_size=4)
    items.add_shell_gmsh("Shell", pmx.create.selection_by_ids("geometry", "geometry", "parts", [part.id]),
                         algorithm_recombine="QuadDominant")
    report = pmx.model.mesh.generate(part.name)
    assert not report[part.name], report[part.name]
    mesh = next(p for p in pmx.model.parts if p.name == part.name)
    xyz = dict(zip(map(int, mesh.get_node_ids()), map(list, mesh.get_node_coordinates())))
    data = pmx.model.elements.get_data()
    rows = {int(e): i for i, e in enumerate(data.ids)}
    conn = data.connectivity
    incidence, edges = Counter(), Counter()
    midsides = {}
    opposite = {}
    worst = 1.0
    elements = list(mesh.get_element_ids())
    for element in elements:
        row = rows[int(element)]
        assert int(data.node_counts[row]) == 8
        start = int(data.offsets[row])
        cell = [int(conn[start+i]) for i in range(8)]
        incidence.update(cell[:4])
        lengths = []
        for i in range(4):
            a, b = cell[i], cell[(i+1) % 4]
            edge = tuple(sorted((a, b)))
            edges[edge] += 1
            opposite.setdefault(a, {})[b] = cell[(i-1) % 4]
            assert midsides.setdefault(edge, cell[i+4]) == cell[i+4]
            lengths.append(math.dist(xyz[a], xyz[b]))
        worst = max(worst, max(lengths)/min(lengths))
    boundary = {n for edge, count in edges.items() if count == 1 for n in edge}
    assert max(edges.values()) == 2 and all(count == 4 for n, count in incidence.items() if n not in boundary)
    assert len(incidence) - len(edges) + len(elements) == (0 if index == 2 else -1)
    for n in incidence:
        x, y, z = xyz[n]
        r = 80 - (0.3*z if index else 0)
        assert abs(math.hypot(x - 300*index, y) - r) < 0.01
    print(part.name, len(elements), "quads, maximum edge ratio", worst)
    assert worst < (3 if index else 1.55), (index, worst)
    # Compare consecutive lengths along each regular row in physical space.
    # A staggered opening can produce rectangular cells and still have a 2.5x step.
    for n, around in opposite.items():
        if n in boundary:
            continue
        for a, side in around.items():
            b = around[side]
            first, second = math.dist(xyz[n], xyz[a]), math.dist(xyz[n], xyz[b])
            assert max(first, second) <= 2 * min(first, second), (index, n, first, second)
    items.remove(["Shell", "Size"])
print("TEST PASSED")
