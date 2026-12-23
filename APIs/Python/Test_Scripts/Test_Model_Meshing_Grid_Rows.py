#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks that a plane shell face laid as a grid gets two rows along its edges where the grid turns at them
#(GmshBoundaryRows.KeepBetterLayout), so that no irregular node lies on an element at its edges, and keeps its grid when the
#rows would add more irregular inner nodes than they put nodes at the edges right. Before that only edges of the elements of
#such a face were turned.
#
#  - quad_dominant_faces.brep, its sixth shell part, meshed by the shell item with the quad-dominant recombination: a
#    submapped face with four nodes off the rule on its edges and four irregular nodes beside them before, and none now.
#  - patch_profiles.brep, its first shell part, a submapped face with two irregular nodes beside its edges and six in all:
#    the rows would leave 26 inside, so the grid stays.
#    The faces have quadrilaterals only and no more irregular inner nodes than recorded. No node on the edges breaks the
#    rule: the number of quarter turns nearest to the angle and one at least, either number within a tenth of half way
#    between two. The worst corner sine is as recorded or better.
#  The models are written by Models/Generators/Make_Quad_Dominant_Faces.py and Make_Patch_Profiles.py.
#
#  PrePoMax.com -f quad_dominant_faces.brep -u MM_TON_S_C --script Test_Model_Meshing_Grid_Rows.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

import math
import os

MODELS = os.path.join(os.path.dirname(os.path.abspath(__file__)), "Models")
# Index of the part, element size, irregular nodes, those of them on elements at the edges, worst corner sine
FACES = [(5, 2.12, 14, 0, 0.6)]
PROFILES = [(0, 5.62, 6, 2, 0.8)]


def check(condition, message):
    if not condition:
        raise Exception("TEST FAILED: " + message)


def mesh(part, size):
    items = pmx.model.mesh.setup_items
    items.add_meshing_parameters("PyTest_GridRows_Size", pmx.create.selection_by_ids('geometry', 'parts', 'parts',
                                                                                [part.id]),
                                 relative_size=False, max_size=size, min_size=size / 10)
    items.add_shell_gmsh("PyTest_GridRows", pmx.create.selection_by_ids('geometry', 'geometry', 'parts', [part.id]),
                         algorithm_recombine="QuadDominant")
    try:
        report = pmx.model.mesh.generate(part.name)
    finally:
        items.remove(["PyTest_GridRows", "PyTest_GridRows_Size"])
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


def check_faces(parts, faces):
    for index, size, max_irregular, max_first, min_sine in faces:
        part = parts[index]
        mesh(part, size)
        number, triangles, irregular, first, broken, worst = measure(part, int(part.get_face_data().geometry_ids[0]))
        print(part.name, "elements", number, "triangles", triangles, "irregular", irregular, "of them on the first row", first,
              "off the rule", broken, "worst corner sine", round(worst, 3))
        check(number > 0 and triangles == 0, part.name + " has " + str(triangles) + " triangles")
        check(irregular <= max_irregular, part.name + " has " + str(irregular) + " irregular inner nodes")
        check(first <= max_first, part.name + " has " + str(first) + " irregular nodes on elements at its edges")
        check(broken == 0, part.name + " has " + str(broken) + " nodes off the boundary rule")
        check(worst >= min_sine, part.name + " has the worst corner sine " + str(round(worst, 3)))


def main():
    check(pmx.model.is_open(), "a model must be open")
    parts = list(pmx.model.geometry.parts)
    check_faces(parts, FACES)
    names = [part.name for part in parts]
    pmx.import_file(os.path.join(MODELS, "patch_profiles.brep"))
    check_faces([part for part in pmx.model.geometry.parts if part.name not in names], PROFILES)
    print("TEST PASSED")


main()
