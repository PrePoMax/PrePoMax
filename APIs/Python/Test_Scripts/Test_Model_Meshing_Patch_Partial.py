#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks the plane shell face whose larger part is laid as a grid and whose rest, which no grid covers, is meshed freely
#(PatchPartition.PartitionPartly), joined into one mesh. Before that the whole face was meshed freely.
#
#  - quad_dominant_leftovers.brep, its first shell part, meshed by the shell item with the quad-dominant recombination:
#      face 2, a rectangle with a notch and an arc across its end, with a corner of 50 degrees between the two. A cut
#      from the inner corner of the notch to the arc leaves the corner to the free mesh.
#    The face has quadrilaterals only and no more irregular inner nodes than recorded (the free mesh had 71), none of
#    them on an element at its edges. No node on the edges breaks the rule: the number of quarter turns nearest to the
#    angle and one at least, either number within a tenth of half way between two. The worst corner sine is as recorded
#    or better.
#  The model is written by Models/Generators/Make_Quad_Dominant_Leftovers.py.
#
#  PrePoMax.com -f quad_dominant_leftovers.brep -u MM_TON_S_C --script Test_Model_Meshing_Patch_Partial.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

import math

SIZE = 0.0372
FACE = 2
MAX_IRREGULAR = 10
MIN_SINE = 0.6


def check(condition, message):
    if not condition:
        raise Exception("TEST FAILED: " + message)


def mesh(part):
    items = pmx.model.mesh.setup_items
    items.add_meshing_parameters("PyTest_Partial_Size", pmx.create.selection_by_ids('geometry', 'parts', 'parts',
                                                                                [part.id]),
                                 relative_size=False, max_size=SIZE, min_size=SIZE / 10)
    items.add_shell_gmsh("PyTest_Partial", pmx.create.selection_by_ids('geometry', 'geometry', 'parts', [part.id]),
                         algorithm_recombine="QuadDominant")
    try:
        report = pmx.model.mesh.generate(part.name)
    finally:
        items.remove(["PyTest_Partial", "PyTest_Partial_Size"])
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
    part = list(pmx.model.geometry.parts)[0]
    face_data = part.get_face_data()
    geometry_ids = dict((int(i), int(g)) for i, g in zip(face_data.ids, face_data.geometry_ids))
    mesh(part)
    number, triangles, irregular, first, broken, worst = measure(part, geometry_ids[FACE])
    print("face", FACE, "elements", number, "triangles", triangles, "irregular", irregular, "of them on the first row", first,
          "off the rule", broken, "worst corner sine", round(worst, 3))
    check(number > 0 and triangles == 0, "the face has " + str(triangles) + " triangles")
    check(irregular <= MAX_IRREGULAR, "the face has " + str(irregular) + " irregular inner nodes")
    check(first == 0, "the face has an irregular node on an element at its edges")
    check(broken == 0, "the face has " + str(broken) + " nodes off the boundary rule")
    check(worst >= MIN_SINE, "the face has the worst corner sine " + str(round(worst, 3)))
    print("TEST PASSED")


main()
