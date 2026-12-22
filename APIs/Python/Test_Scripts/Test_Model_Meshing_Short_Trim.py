#PrePoMax Python Script
#  PrePoMax.com -f short_trim.brep -u MM_TON_S_C --script Test_Model_Meshing_Short_Trim.py -g No -x Yes -w <dir>
#Expected process exit code 0.
# A 0.001 mm trim on the right face meets an edge shared with a rectangular face.
# The shared edge needs grading near the trim even though the rectangle alone would map uniformly.
# Geometry generator: Models/Generators/Make_Short_Trim.py
from collections import Counter

part = list(pmx.model.geometry.parts)[0]
assert part.get_face_data().count == 2
items = pmx.model.mesh.setup_items
region = pmx.create.selection_by_ids("geometry", "parts", "parts", [part.id])
target = items.add_meshing_parameters("Size", region, relative_size=False, max_size=0.6)
minimum = target.get_settings()["min_size"]
assert abs(minimum - 0.0005) < 1E-9, minimum
selection = pmx.create.selection_by_ids("geometry", "geometry", "parts", [part.id])
items.add_shell_gmsh("Shell", selection, algorithm_recombine="QuadDominant")
report = pmx.model.mesh.generate(part.name)
assert not report[part.name], report[part.name]
mesh = pmx.model.parts[part.name]
xyz = dict(zip(mesh.get_node_ids(), mesh.get_node_coordinates()))
data = pmx.model.elements.get_data()
shared = Counter()
for i, count in enumerate(data.node_counts):
    assert count in (6, 8)
    start = int(data.offsets[i])
    n = int(count) // 2
    for j in range(n):
        a = int(data.connectivity[start + j])
        b = int(data.connectivity[start + (j + 1) % n])
        if abs(xyz[a][0]) < 1E-8 and abs(xyz[b][0]) < 1E-8:
            shared[min(a, b), max(a, b), int(data.connectivity[start + n + j])] += 1
assert shared and set(shared.values()) == {2}, shared
lengths = [abs(xyz[a][1] - xyz[b][1]) for a, b, mid in shared]
print("Shared intervals", sorted(lengths))
assert abs(sum(lengths) - 6) < 1E-6 and 0 < min(lengths) < 0.005
items.replace_meshing_parameters("Size", min_size=0.06)
assert abs(items["Size"].get_settings()["min_size"] - 0.06) < 1E-9
print("TEST PASSED")

