#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks the meshes of faces no wider than an element or two whose cuts into patches or regions the mesher refuses:
#
#  - A plane strip 0.8 to 4.2 mm wide between an arc and a polygon, meshed with elements of 2.7 mm. A layout of regions is
#    tried and refused. The numbers of elements made for it leave a poorer free mesh of 59 elements, so the strip is meshed
#    once more without the layout and the better mesh, of 46 elements, is kept.
#  - The chamfer of a half of a hexagonal nut, a strip on a cone, meshed with elements of 3.6 mm. It is too thin for the
#    rows of a transition strip and is laid as a grid between its four corners, the elements of the outer side divided over
#    its edges to face those of the arc. Meshed freely its worst corner is 0.46, the mean 0.70 and one triangle is left;
#    without that division of the outer side the grid leans, its worst corner 0.29.
#  - A bar 0.5 mm thick with a hook at each end, meshed with elements of 1.8 mm. The edges of a profile of such thin walls
#    keep the numbers of elements of their lengths and its ends one element. With an even number on every edge the ends
#    get two, the worst corner is 0.14 and 21 quads have one below 0.7.
#
#  thin_profiles.brep is written by Models/Generators/Make_Thin_Profiles.py: the plane strip about x = 0, the strip on the
#  cone about x = 100 and the bar from x = 200.
#
#  PrePoMax.com -f thin_profiles.brep -u MM_TON_S_C --script Test_Model_Meshing_Thin_Profiles.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

import math
from System.Reflection import BindingFlags
from System.Windows.Forms import Application


def check(condition, message):
    if not condition:
        raise Exception("TEST FAILED: " + message)


main_form = [form for form in Application.OpenForms if form.GetType().Name == "FrmMain"][0]
output = main_form.GetType().GetField("_outputLines", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(main_form)


def find_parts():
    parts = {}
    for part in pmx.model.geometry.parts:
        x = [c[0] for c in part.get_vertex_data().coordinates]
        parts["plane strip" if max(x) < 50 else "cone strip" if max(x) < 150 else "hooked bar"] = part
    check(len(parts) == 3, "the parts of thin_profiles.brep were not all found: " + str(sorted(parts)))
    return parts


def mesh(part, size):
    """Meshes the part and returns its elements as lists of nodes, the coordinates and the output."""
    items = pmx.model.mesh.setup_items
    items.add_meshing_parameters("PyTest_Thin_Size", pmx.create.selection_by_ids('geometry', 'parts', 'parts', [part.id]),
                                 relative_size=False, max_size=size, min_size=size / 10, second_order=False)
    names = ["PyTest_Thin_Size", "PyTest_Thin_Mesh"]
    selection = pmx.create.selection_by_ids('geometry', 'geometry', 'parts', [part.id])
    items.add_shell_gmsh(names[1], selection, algorithm_recombine="QuadDominant")
    output.Clear()
    try:
        report = pmx.model.mesh.generate([part.name])
    finally:
        items.remove(names)
    check(report[part.name] == "", "meshing " + part.name + " reported: " + report[part.name])
    lines = [str(line) for line in output]
    data = pmx.model.elements.get_data()
    offsets = [int(i) for i in data.offsets]
    connectivity = [int(i) for i in data.connectivity]
    counts = [int(n) for n in data.node_counts]
    index = dict((int(element_id), i) for i, element_id in enumerate(data.ids))
    mesh_part = [p for p in pmx.model.parts if p.name == part.name][0]
    xyz = dict(zip([int(i) for i in mesh_part.get_node_ids()], [list(c) for c in mesh_part.get_node_coordinates()]))
    elements = [connectivity[offsets[i]:offsets[i] + counts[i]] for i in [index[int(e)] for e in mesh_part.get_element_ids()]]
    return elements, xyz, lines


def corners(quad, xyz):
    """The scaled Jacobians of the corners of a quad against its mean normal."""
    products = []
    for c in range(4):
        p, a, b = [xyz[quad[(c + k) % 4]] for k in (0, 1, 3)]
        u, v = [[q[i] - p[i] for i in range(3)] for q in (a, b)]
        product = [u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0]]
        products.append([value / (math.sqrt(sum(d * d for d in u)) * math.sqrt(sum(d * d for d in v))) for value in product])
    normal = [sum(product[i] for product in products) for i in range(3)]
    length = math.sqrt(sum(d * d for d in normal))
    return [sum(p * n for p, n in zip(product, normal)) / length for product in products]


def check_quads(name, quads, xyz, low, mean, weak):
    check(all(len(quad) == 4 for quad in quads), "the " + name + " has triangles")
    worst = [min(corners(quad, xyz)) for quad in quads]
    average = sum(worst) / len(worst)
    print("%s: %d quads, worst corner %.3f, mean %.3f, %d below 0.7" %
          (name, len(quads), min(worst), average, sum(1 for value in worst if value < 0.7)))
    check(min(worst) > low, "the worst corner of the %s is %.3f" % (name, min(worst)))
    check(average > mean, "the mean corner of the %s is %.3f" % (name, average))
    check(sum(1 for value in worst if value < 0.7) <= weak, "the %s has too many weak elements" % name)


parts = find_parts()

quads, xyz, lines = mesh(parts["plane strip"], 2.7)
check(any("without the refused cuts" in line for line in lines), "the refused layout of the plane strip was not compared")
check_quads("plane strip", quads, xyz, 0.55, 0.82, 12)

quads, xyz, lines = mesh(parts["cone strip"], 3.6)
check_quads("cone strip", quads, xyz, 0.65, 0.84, 2)

quads, xyz, lines = mesh(parts["hooked bar"], 1.8)
check_quads("hooked bar", quads, xyz, 0.2, 0.86, 10)
print("TEST PASSED")
