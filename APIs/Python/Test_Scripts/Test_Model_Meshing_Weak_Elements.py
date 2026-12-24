#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks the three steps that remove the weak elements of plane faces, on shells and on the source of a sweep:
#
#  - A bar 150 mm long and about 20 mm wide with four holes R7 to R8 close to its edges, meshed with elements of 5 mm: the
#    walls beside the holes are thinner than one element. The nodes on both sides of such a wall are moved along their edges
#    to face each other before the face is meshed. Without that the worst corner of a quad has a scaled Jacobian of 0.42 and
#    23 quads have one below 0.7.
#  - The same bar swept through 10 mm: the walls of the sweep carry the moved nodes to the target, so every hexahedron keeps
#    the shape of its source quad. Without them the worst corner is 0.32 and 23 quads have one below 0.7.
#  - A ring open at one side with round ends, its own mirror image: the inner nodes around the weak elements are moved to
#    raise them, each together with its image, so the mesh stays mirrored. Without that the worst corner is 0.63.
#  - A ring open at one side with pointed ends: its lens grid leans all the way round, its worst corners 0.54 in the
#    mean, and is given up for the free mesh.
#
#  weak_elements.brep is written by Models/Generators/Make_Weak_Elements.py: the bar as a solid at y = 0, as a face at
#  y = 100, the ring with round ends about x = 300 and the one with pointed ends about x = 400, all in z = 0.
#
#  PrePoMax.com -f weak_elements.brep -u MM_TON_S_C --script Test_Model_Meshing_Weak_Elements.py -g No -x Yes -w <dir>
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
        coordinates = part.get_vertex_data().coordinates
        x, y, z = [[c[i] for c in coordinates] for i in range(3)]
        if max(z) > 1: name = "swept bar"
        elif min(y) > 50: name = "bar"
        else: name = "round ring" if max(x) < 350 else "pointed ring"
        parts[name] = part
    check(len(parts) == 4, "the parts of weak_elements.brep were not all found: " + str(sorted(parts)))
    return parts


def mesh(part, size, sweep=False):
    """Meshes the part and returns its elements as lists of nodes, the coordinates and the output."""
    items = pmx.model.mesh.setup_items
    items.add_meshing_parameters("PyTest_Weak_Size", pmx.create.selection_by_ids('geometry', 'parts', 'parts', [part.id]),
                                 relative_size=False, max_size=size, min_size=size / 10, second_order=False)
    names = ["PyTest_Weak_Size", "PyTest_Weak_Mesh"]
    selection = pmx.create.selection_by_ids('geometry', 'geometry', 'parts', [part.id])
    if sweep: items.add_sweep_mesh(names[1], selection, algorithm_recombine="QuadDominant")
    else: items.add_shell_gmsh(names[1], selection, algorithm_recombine="QuadDominant")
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
    """The scaled Jacobians of the corners of a plane quad, positive for a convex one."""
    values = []
    for c in range(4):
        p, a, b = [xyz[quad[(c + k) % 4]] for k in (0, 1, 3)]
        u, v = (a[0] - p[0], a[1] - p[1]), (b[0] - p[0], b[1] - p[1])
        values.append((u[0] * v[1] - u[1] * v[0]) / (math.hypot(*u) * math.hypot(*v)))
    return values if sum(values) > 0 else [-value for value in values]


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

quads, xyz, lines = mesh(parts["bar"], 5.0)
check_quads("bar", quads, xyz, 0.6, 0.88, 8)

hexahedra, xyz, lines = mesh(parts["swept bar"], 5.0, True)
check(all(len(element) == 8 for element in hexahedra), "the swept bar is not made of hexahedra only")
source = [element[:4] for element in hexahedra if all(abs(xyz[n][2]) < 1E-6 for n in element[:4])]
source += [element[4:] for element in hexahedra if all(abs(xyz[n][2]) < 1E-6 for n in element[4:])]
check(len(source) > 0 and len(hexahedra) % len(source) == 0, "the layers of the swept bar do not match")
check_quads("source of the swept bar", source, xyz, 0.45, 0.86, 17)
for element in hexahedra:
    for near, far in zip(element[:4], element[4:]):
        check(math.hypot(xyz[near][0] - xyz[far][0], xyz[near][1] - xyz[far][1]) < 1E-3, "a sweep line of the bar leans")

quads, xyz, lines = mesh(parts["round ring"], 4.0)
check_quads("round ring", quads, xyz, 0.7, 0.93, 2)
nodes = [xyz[n] for n in set(n for quad in quads for n in quad)]
off = max(min(math.hypot(p[0] - q[0], p[1] + q[1]) for q in nodes) for p in nodes)
print("  a node is up to %.2e mm off the mirror image of another" % off)
check(off < 1E-4, "the mesh of the round ring is not its own mirror image")

quads, xyz, lines = mesh(parts["pointed ring"], 4.0)
check(any("is meshed free - its grid is sheared" in line for line in lines), "the sheared grid was not reported")
check_quads("pointed ring", quads, xyz, 0.6, 0.88, 3)
print("TEST PASSED")
