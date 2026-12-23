#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks that plates whose sides are not quite parallel are divided into the strips and pads of the plates with parallel
#sides (PatchNeckPartition). Before that a taper of a thousandth of a degree lost all of them.
#
#  - patch_tapers.brep: two perforated plates of patch_profiles.brep, each as it is, with its sides tapered by 0.01 and by
#    0.5 degrees. Meshed by the shell item with the quad-dominant recombination the tapered copies have quadrilaterals
#    only, no more irregular inner nodes and nodes off the boundary rule than the plate with parallel sides, and a worst
#    corner sine no more than a tenth below its one.
#  The model is written by Models/Generators/Make_Patch_Tapers.py.
#
#  PrePoMax.com -f patch_tapers.brep -u MM_TON_S_C --script Test_Model_Meshing_Patch_Tapers.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

import math

SIZE = 7.5
COPIES = 3


def check(condition, message):
    if not condition:
        raise Exception("TEST FAILED: " + message)


def mesh(part):
    items = pmx.model.mesh.setup_items
    items.add_meshing_parameters("PyTest_Tapers_Size", pmx.create.selection_by_ids('geometry', 'parts', 'parts',
                                                                                [part.id]),
                                 relative_size=False, max_size=SIZE, min_size=SIZE / 10)
    items.add_shell_gmsh("PyTest_Tapers", pmx.create.selection_by_ids('geometry', 'geometry', 'parts', [part.id]),
                         algorithm_recombine="QuadDominant")
    try:
        report = pmx.model.mesh.generate(part.name)
    finally:
        items.remove(["PyTest_Tapers", "PyTest_Tapers_Size"])
    check(report[part.name] == "", "meshing " + part.name + " reported: " + report[part.name])


def corner(xyz, before, node, after):
    """The sine and the angle in degrees of an element at a node."""
    u = [xyz[after][d] - xyz[node][d] for d in range(3)]
    v = [xyz[before][d] - xyz[node][d] for d in range(3)]
    cross = [u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0]]
    size = math.sqrt(sum(x * x for x in cross))
    dot = sum(a * b for a, b in zip(u, v))
    return size / math.hypot(size, dot), math.degrees(math.atan2(size, dot))


def allowed(angle):
    quarters = angle / 90.0
    if abs(quarters - math.floor(quarters) - 0.5) < 0.1:
        return (max(1, int(math.floor(quarters))), int(math.ceil(quarters)))
    return (max(1, int(round(quarters))),)


def measure(part, geometry_id):
    meshed = [mesh_part for mesh_part in pmx.model.parts if mesh_part.name == part.name][0]
    xyz = dict(zip([int(i) for i in meshed.get_node_ids()], [list(c) for c in meshed.get_node_coordinates()]))
    data = pmx.model.elements.get_data()
    offsets = [int(i) for i in data.offsets]
    connectivity = [int(i) for i in data.connectivity]
    node_counts = [int(n) for n in data.node_counts]
    index = dict((int(element_id), i) for i, element_id in enumerate(data.ids))
    ids = [int(i) for i in pmx.create.selection_by_ids('femodel', 'elements', 'geometry', [geometry_id]).preview().ids]
    elements = []
    for element_id in ids:
        i = index[element_id]
        elements.append(connectivity[offsets[i]:offsets[i] + (4 if node_counts[i] in (4, 8) else 3)])
    edges = {}
    count = {}
    angle = {}
    worst = 1.0
    for nodes in elements:
        for k in range(len(nodes)):
            edge = frozenset((nodes[k - 1], nodes[k]))
            edges[edge] = edges.get(edge, 0) + 1
            sine, degrees = corner(xyz, nodes[k - 1], nodes[k], nodes[(k + 1) % len(nodes)])
            worst = min(worst, sine)
            count[nodes[k]] = count.get(nodes[k], 0) + 1
            angle[nodes[k]] = angle.get(nodes[k], 0.0) + degrees
    boundary = set(node for edge, number in edges.items() if number == 1 for node in edge)
    irregular = [node for node in count if node not in boundary and count[node] != 4]
    broken = [node for node in boundary if count[node] not in allowed(angle[node])]
    triangles = [nodes for nodes in elements if len(nodes) == 3]
    first = set(node for nodes in elements if any(n in boundary for n in nodes) for node in nodes) & set(irregular)
    return len(elements), len(triangles), len(irregular), len(first), len(broken), worst


def main():
    check(pmx.model.is_open(), "a model must be open")
    parts = list(pmx.model.geometry.parts)
    check(len(parts) == 2 * COPIES, "the model must be six shell parts: " + str(len(parts)))
    results = []
    for part in parts:
        mesh(part)
        results.append(measure(part, int(list(part.get_face_data().geometry_ids)[0])))
        print(part.name, "elements %d triangles %d irregular %d first row %d off the rule %d worst corner sine %.3f" % results[-1])
    for i, part in enumerate(parts):
        number, triangles, irregular, first, broken, worst = results[i]
        straight = results[i - i % COPIES]
        check(number > 0 and triangles == 0, part.name + " has " + str(triangles) + " triangles")
        check(irregular <= straight[2], part.name + " has " + str(irregular) + " irregular inner nodes, not " + str(straight[2]))
        check(broken <= straight[4], part.name + " has " + str(broken) + " nodes off the boundary rule, not " + str(straight[4]))
        check(worst >= 0.9 * straight[5], part.name + " has the worst corner sine " + str(round(worst, 3)))
    print("TEST PASSED")


main()
