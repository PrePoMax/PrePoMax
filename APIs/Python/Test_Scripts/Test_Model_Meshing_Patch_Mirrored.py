#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks that the shell mesh of a part with a mirror plane is mirrored when its faces are split into patches.
#
#  - patch_mirrored.brep, a plate that is its own mirror image across y = 50: it is cut square to its mirror line instead of
#    along it (PatchPartition.GetCutsAcross). Before that the cuts of its patches were not mirrored.
#  - patch_shared_edges.brep, the faces of a block and of two bars that cross in it, mirrored across z = 0.15: faces 2 and
#    16, the block around the bars at both ends, are laid as a grid with a rest that is meshed freely, on edges they share
#    with two more faces, and the mesh of one is the mirror image of that of the other (GmshMirrorNodes.CopyMeshes). Before
#    that both were meshed freely, with 46 irregular inner nodes, 14 of them on elements at the edges.
#    The faces have quadrilaterals only, no more irregular inner nodes than recorded and none of them on an element at the
#    edges. No more nodes on the edges than recorded break the rule: the number of quarter turns nearest to the angle and
#    one at least, either number within a tenth of half way between two. The worst corner sine is as recorded or better.
#    What the user sets goes before the mirror image: with face 2 set free, face 2 is meshed freely and face 16 is not.
#    Before that face 2 got the mesh of face 16. With face 9 set transfinite and different numbers of elements set on two
#    opposite sides of it, the part is refused with a message that names the sides, as without a face laid in part.
#  The models are written by Models/Generators/Make_Patch_Mirrored.py and Make_Patch_Shared_Edges.py.
#
#  PrePoMax.com -f patch_mirrored.brep -u MM_TON_S_C --script Test_Model_Meshing_Patch_Mirrored.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

import math
import os

MODELS = os.path.join(os.path.dirname(os.path.abspath(__file__)), "Models")
# Model, element size, the axis across the mirror plane and its place, face: irregular nodes, nodes off the rule, corner sine
CASES = [("patch_mirrored.brep", 4.47, 1, 50.0, {1: (0, 2, 0.5)}),
         ("patch_shared_edges.brep", 0.0379, 2, 0.15, {2: (12, 0, 0.6), 16: (12, 0, 0.6)})]


def check(condition, message):
    if not condition:
        raise Exception("TEST FAILED: " + message)


def mesh(part, size):
    items = pmx.model.mesh.setup_items
    items.add_meshing_parameters("PyTest_Mirrored_Size", pmx.create.selection_by_ids('geometry', 'parts', 'parts',
                                                                                [part.id]),
                                 relative_size=False, max_size=size, min_size=size / 10)
    items.add_shell_gmsh("PyTest_Mirrored", pmx.create.selection_by_ids('geometry', 'geometry', 'parts', [part.id]),
                         algorithm_recombine="QuadDominant")
    try:
        report = pmx.model.mesh.generate(part.name)
    finally:
        items.remove(["PyTest_Mirrored", "PyTest_Mirrored_Size"])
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


def check_mirrored(part, axis, place, size):
    meshed = [mesh_part for mesh_part in pmx.model.parts if mesh_part.name == part.name][0]
    cells = {}
    nodes = [[float(x) for x in c] for c in meshed.get_node_coordinates()]
    for c in nodes:
        cells.setdefault(tuple(int(math.floor(x / size)) for x in c), []).append(c)
    missing = 0
    for c in nodes:
        image = list(c)
        image[axis] = 2 * place - c[axis]
        cell = [int(math.floor(x / size)) for x in image]
        near = [other for i in (-1, 0, 1) for j in (-1, 0, 1) for k in (-1, 0, 1)
                for other in cells.get((cell[0] + i, cell[1] + j, cell[2] + k), [])]
        if not any(math.dist(image, other) < 1E-3 * size for other in near): missing += 1
    print("nodes", len(nodes), "without a mirror image", missing)
    check(missing == 0, str(missing) + " nodes have no mirror image")


def check_settings(part, size, geometry_ids):
    items = pmx.model.mesh.setup_items

    def count(face):
        return len(list(pmx.create.selection_by_ids('femodel', 'elements', 'geometry', [geometry_ids[face]]).preview().ids))

    def select(kind, ids):
        return pmx.create.selection_by_ids('geometry', 'geometry', kind, {part.id: ids})

    laid = (count(2), count(16))
    items.add_face_meshing("PyTest_Mirrored_Face", select('surfaces', [2]), mesh_type="Free")
    mesh(part, size)
    free = (count(2), count(16))
    print("elements of faces 2 and 16", laid, "with face 2 set free", free)
    check(laid[0] == laid[1], "faces 2 and 16 have different meshes")
    check(free[0] != laid[0], "face 2 set free has the mesh of its mirror image")
    check(free[1] == laid[1], "face 16 lost its patches with face 2 set free")
    items.replace_face_meshing("PyTest_Mirrored_Face", selection=select('surfaces', [9]), mesh_type="Transfinite")
    items.add_local_mesh_size("PyTest_Mirrored_Side_1", select('edges', [23]), number_of_elements=8)
    items.add_local_mesh_size("PyTest_Mirrored_Side_2", select('edges', [25]), number_of_elements=13)
    try:
        mesh(part, size)
        reason = ""
    except Exception as ex:
        reason = str(ex)
    items.remove(["PyTest_Mirrored_Face", "PyTest_Mirrored_Side_1", "PyTest_Mirrored_Side_2"])
    print("refused:", " ".join(reason.split())[:200])
    check("opposite sides" in reason, "unequal sides of face 9 were not refused by their sides: " + reason)


def main():
    check(pmx.model.is_open(), "a model must be open")
    meshed_parts = []
    for name, size, axis, place, faces in CASES:
        if meshed_parts: pmx.import_file(os.path.join(MODELS, name))
        part = [part for part in pmx.model.geometry.parts if part.name not in meshed_parts][0]
        meshed_parts.append(part.name)
        face_data = part.get_face_data()
        geometry_ids = dict((int(i), int(g)) for i, g in zip(face_data.ids, face_data.geometry_ids))
        mesh(part, size)
        for face, (max_irregular, max_broken, min_sine) in faces.items():
            number, triangles, irregular, first, broken, worst = measure(part, geometry_ids[face])
            text = name + " face " + str(face)
            print(text, "elements", number, "triangles", triangles, "irregular", irregular, "of them on the first row", first,
                  "off the rule", broken, "worst corner sine", round(worst, 3))
            check(number > 0 and triangles == 0, text + " has " + str(triangles) + " triangles")
            check(irregular <= max_irregular, text + " has " + str(irregular) + " irregular inner nodes")
            check(first == 0, text + " has an irregular node on an element at its edges")
            check(broken <= max_broken, text + " has " + str(broken) + " nodes off the boundary rule")
            check(worst >= min_sine, text + " has the worst corner sine " + str(round(worst, 3)))
        check_mirrored(part, axis, place, size)
    check_settings(part, size, geometry_ids)
    print("TEST PASSED")


main()
