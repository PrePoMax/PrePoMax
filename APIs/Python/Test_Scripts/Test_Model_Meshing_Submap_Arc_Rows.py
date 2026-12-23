#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks the plane shell faces that are laid as one grid turning on a concave arc, with two rows of quads along the arc,
#though their sizes are less even than the grid of another face may be (SubmapFaceDetector.MaxStripSizeRatio). Before
#that they were meshed freely, with tens of irregular nodes.
#
#  - submap_arc_rows.brep: two shell parts, a rectangle of 100 x 50 without the quarter circle of the radius 40 about a
#    corner and its mirror image. The leg left beside the arc is 10 wide, three elements of the size 3.79.
#  - Meshed by the shell item with the quad-dominant recombination each face has quadrilaterals only and one irregular
#    inner node, the one the grid turns at. No node on the edges breaks the rule: the number of quarter turns nearest
#    to the angle and one at least, either number within a tenth of half way between two. The leg is given four elements,
#    two rows and two of the grid behind them, so that no element on an edge holds the irregular node. The worst corner
#    sine is as recorded or better.
#  The model is written by Models/Generators/Make_Submap_Arc_Rows.py.
#
#  PrePoMax.com -f submap_arc_rows.brep -u MM_TON_S_C --script Test_Model_Meshing_Submap_Arc_Rows.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

import math

SIZE = 3.79
MIN_SINE = 0.8


def check(condition, message):
    if not condition:
        raise Exception("TEST FAILED: " + message)


def mesh(part):
    items = pmx.model.mesh.setup_items
    items.add_meshing_parameters("PyTest_Rows_Size", pmx.create.selection_by_ids('geometry', 'parts', 'parts',
                                                                                [part.id]),
                                 relative_size=False, max_size=SIZE, min_size=SIZE / 10)
    items.add_shell_gmsh("PyTest_Rows", pmx.create.selection_by_ids('geometry', 'geometry', 'parts', [part.id]),
                         algorithm_recombine="QuadDominant")
    try:
        report = pmx.model.mesh.generate(part.name)
    finally:
        items.remove(["PyTest_Rows", "PyTest_Rows_Size"])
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
    check(len(parts) == 2, "the model must be two shell parts: " + str(len(parts)))
    for part in parts:
        mesh(part)
        number, triangles, irregular, first, broken, worst = measure(part, int(list(part.get_face_data().geometry_ids)[0]))
        print(part.name, "elements", number, "triangles", triangles, "irregular", irregular, "of them on the first row", first,
              "off the rule", broken, "worst corner sine", round(worst, 3))
        check(number > 0 and triangles == 0, part.name + " has " + str(triangles) + " triangles")
        check(irregular == 1, part.name + " has " + str(irregular) + " irregular inner nodes, not one")
        check(first == 0, part.name + " has an irregular node on an element at its edges")
        check(broken == 0, part.name + " has " + str(broken) + " nodes off the boundary rule")
        check(worst >= MIN_SINE, part.name + " has the worst corner sine " + str(round(worst, 3)))
    print("TEST PASSED")


main()
