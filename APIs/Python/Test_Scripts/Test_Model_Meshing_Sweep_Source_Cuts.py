#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks that the source of a sweep is cut into regions as a plane shell face is, and that the cuts are kept only where they
#give a better mesh:
#
#  - A bracket 10 mm thick with a wedge shaped arm on either side of a rounded corner and three holes R13, meshed with
#    elements of 6.8 mm. The sweep is meshed as it is and once more with the numbers of elements its cuts ask for. The
#    rows then run around the holes, and no node on an edge of the source lies in another number of quads than its angle
#    asks for. Without the cuts 14 of them do.
#  - The same bracket without submapping: the source takes no cuts and the sweep is meshed once.
#  - The same bracket with elements of 7.8 mm, for which the cuts give no better source: the mesh without them is kept.
#
#At most sizes, 5 mm and 8 mm among them, the cleanup of the free mesh alone takes the irregular nodes off the edges, and
#the cuts are not tried.
#
#The output of a mesh is read from its last 500 lines, so only the messages near its end are looked for.
#
#  sweep_source_cuts.brep is written by Models/Generators/Make_Sweep_Source_Cuts.py.
#
#  PrePoMax.com -f sweep_source_cuts.brep -u MM_TON_S_C --script Test_Model_Meshing_Sweep_Source_Cuts.py -g No -x Yes -w <dir>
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
part = [part for part in pmx.model.geometry.parts][0]


def mesh(size, submapped=True):
    """Sweeps the bracket and returns its hexahedra, the quads of its source, the coordinates and the output."""
    items = pmx.model.mesh.setup_items
    names = ["PyTest_Cuts_Size", "PyTest_Cuts_Sweep"]
    items.add_meshing_parameters(names[0], pmx.create.selection_by_ids('geometry', 'parts', 'parts', [part.id]),
                                 relative_size=False, max_size=size, min_size=size / 10, second_order=False)
    items.add_sweep_mesh(names[1], pmx.create.selection_by_ids('geometry', 'geometry', 'parts', [part.id]),
                         algorithm_recombine="QuadDominant", transfinite_submapped=submapped)
    output.Clear()
    try:
        report = pmx.model.mesh.generate([part.name])
    finally:
        items.remove(names)
    check(report[part.name] == "", "meshing the bracket reported: " + report[part.name])
    lines = [str(line) for line in output]
    data = pmx.model.elements.get_data()
    check(all(int(n) == 8 for n in data.node_counts), "the bracket is not made of hexahedra only")
    offsets = [int(i) for i in data.offsets]
    connectivity = [int(i) for i in data.connectivity]
    hexahedra = [connectivity[i:i + 8] for i in offsets[:len(data.ids)]]
    mesh_part = [p for p in pmx.model.parts if p.name == part.name][0]
    xyz = dict(zip([int(i) for i in mesh_part.get_node_ids()], [list(c) for c in mesh_part.get_node_coordinates()]))
    source = [face for h in hexahedra for face in (h[:4], h[4:]) if all(abs(xyz[n][2]) < 1E-6 for n in face)]
    check(len(source) > 0 and len(hexahedra) % len(source) == 0, "the layers of the bracket do not match")
    return hexahedra, source, xyz, lines


def turn(p, a, b):
    """The angle from the side p-a to the side p-b, counterclockwise."""
    return (math.atan2(b[1] - p[1], b[0] - p[0]) - math.atan2(a[1] - p[1], a[0] - p[0])) % (2 * math.pi)


def measure(name, source, xyz):
    """The worst and the mean corner of the quads, and the nodes on the edges in a wrong number of quads."""
    worst, angles, valences, sides = [], {}, {}, {}
    for quad in source:
        area = sum(xyz[a][0] * xyz[b][1] - xyz[b][0] * xyz[a][1] for a, b in zip(quad, quad[1:] + quad[:1]))
        if area < 0: quad = quad[::-1]
        sines = []
        for c in range(4):
            node, after, before = quad[c], quad[(c + 1) % 4], quad[c - 1]
            angle = turn(xyz[node], xyz[after], xyz[before])
            sines.append(math.sin(angle))
            angles[node] = angles.get(node, 0) + angle
            valences[node] = valences.get(node, 0) + 1
            side = (min(node, after), max(node, after))
            sides[side] = sides.get(side, 0) + 1
        worst.append(min(sines))
    edge_nodes = set(n for side, count in sides.items() if count == 1 for n in side)
    broken = 0
    for node in edge_nodes:
        quads = math.degrees(angles[node]) / 90
        if all(max(1, math.floor(quads + 0.5 + shift)) != valences[node] for shift in (-0.1, 0, 0.1)): broken += 1
    mean = sum(worst) / len(worst)
    print("%s: %d quads, worst corner %.3f, mean %.3f, %d of %d edge nodes irregular" %
          (name, len(source), min(worst), mean, broken, len(edge_nodes)))
    return min(worst), mean, broken


COMPARED = "meshing with the cuts of the sweep sources to compare"
KEPT = "the mesh without the cuts is kept"
hexahedra, source, xyz, lines = mesh(6.8, False)
low_free, mean_free, broken_free = measure("bracket without submapping", source, xyz)
check(not any(COMPARED in line for line in lines), "the source was cut without submapping")
check(broken_free > 10, "the free source keeps the rule, so that its cuts are no longer tested")

hexahedra, source, xyz, lines = mesh(6.8)
low, mean, broken = measure("bracket", source, xyz)
print("\n".join(line for line in lines if "Submapping" in line))
check(any("split into" in line and "structured" in line for line in lines), "the source was not split into regions")
check(not any(KEPT in line for line in lines), "the cuts of the source were not kept")
check(broken <= 2, "%d nodes on the edges of the cut source are irregular" % broken)
check(low > 0.65 and mean > 0.9, "the cuts skew the source")

hexahedra, source, xyz, lines = mesh(7.8)
low, mean, broken = measure("bracket with elements of 7.8 mm", source, xyz)
check(any(KEPT in line for line in lines), "the cuts were not tried and refused")
check(low > 0.65 and mean > 0.88, "the source with refused cuts is skewed")
print("TEST PASSED")
