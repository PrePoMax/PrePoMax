#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
# Three perforated pads with shared cuts. Mirror placement and second-order export must use
# only the original CAD entities once the three temporary mapping surfaces have been removed.
#
# PrePoMax.com -f patch_necks.brep -u MM_TON_S_C --script Test_Model_Meshing_Patch_Necks.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

from collections import Counter

part, = list(pmx.model.geometry.parts)
ids = [part.id]
items = pmx.model.mesh.setup_items
items.add_meshing_parameters("Size", pmx.create.selection_by_ids('geometry', 'parts', 'parts', ids),
                             relative_size=False, max_size=5, min_size=0.5)
items.add_shell_gmsh("Shell", pmx.create.selection_by_ids('geometry', 'geometry', 'parts', ids),
                     algorithm_recombine="QuadDominant")
report = pmx.model.mesh.generate(part.name)
assert not report[part.name], report[part.name]
data = pmx.model.elements.get_data()
connectivity = list(map(int, data.connectivity))
edges = Counter()
incidence = Counter()
midpoints = {}
for offset, count in zip(data.offsets, data.node_counts):
    assert count == 8
    start = int(offset)
    cell = connectivity[start:start+8]
    assert len(set(cell)) == 8
    incidence.update(cell[:4])
    for i in range(4):
        edge = tuple(sorted((cell[i], cell[(i+1) % 4])))
        edges[edge] += 1
        assert midpoints.setdefault(edge, cell[i+4]) == cell[i+4]
boundary = {n for edge, count in edges.items() if count == 1 for n in edge}
assert max(edges.values()) == 2
assert len(incidence) - len(edges) + len(data.ids) == 1 - 48
# The four ordinary transitions per bore survive the two shared cuts.
irregular = [n for n, valence in incidence.items() if n not in boundary and valence != 4]
assert len(irregular) == 4 * 48, len(irregular)
print("TEST PASSED")
