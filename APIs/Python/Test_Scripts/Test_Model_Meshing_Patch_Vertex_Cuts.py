#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks the plane shell faces that are split into patches by cuts from their vertices: square onto a wall opposite, or
#to another vertex. A cut starts and ends only at a vertex that the rule of the boundary nodes gives two elements or
#more. Before these cuts no plan covered the faces and they were meshed freely.
#
#  - patch_corners.brep, meshed as one shell by the shell item with the quad-dominant recombination:
#      face 31, a strip that bends at a vertex of 152 degrees, of six edges;
#      face 38, the web of a bracket, ten edges round a hole of four arcs.
#    Each is split into patches and laid with quadrilaterals only. Every inner node lies in four of them, and no more
#    nodes on the edges than recorded break the rule: the number of quarter turns nearest to the angle and one at
#    least, either number within a tenth of half way between two. The worst corner sine is as recorded or better.
#  The model is written by Models/Generators/Make_Patch_Corners.py.
#
#  PrePoMax.com -f patch_corners.brep -u MM_TON_S_C --script Test_Model_Meshing_Patch_Vertex_Cuts.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

import math
import clr
clr.AddReference('CaeMesh')
from CaeMesh import PatchFaceDetector
from System import Int32
from System.Collections.Generic import List
from System.Reflection import BindingFlags
from System.Windows.Forms import Application

SIZE = 2.63
# Face, nodes off the rule at most, worst corner sine at least. The free meshes had 1 and 6 such nodes.
FACES = [(31, 0, 0.75), (38, 2, 0.65)]


def check(condition, message):
    if not condition:
        raise Exception("TEST FAILED: " + message)


def detected_faces(part, face_ids):
    form = [form for form in Application.OpenForms if form.GetType().Name == "FrmMain"][0]
    controller = form.GetType().GetField("_controller", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form)
    geometry = controller.Model.Geometry
    ids = List[Int32]()
    for face_id in face_ids:
        ids.Add(face_id - 1)
    return list(PatchFaceDetector.Detect(geometry, geometry.Parts[part.name], ids))


def mesh(part):
    items = pmx.model.mesh.setup_items
    items.add_meshing_parameters("PyTest_Vertex_Size", pmx.create.selection_by_ids('geometry', 'parts', 'parts',
                                                                                  [part.id]),
                                 relative_size=False, max_size=SIZE, min_size=SIZE / 10)
    items.add_shell_gmsh("PyTest_Vertex", pmx.create.selection_by_ids('geometry', 'geometry', 'parts', [part.id]),
                         algorithm_recombine="QuadDominant")
    report = pmx.model.mesh.generate(part.name)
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
    return len(elements), len(triangles), len(irregular), len(broken), worst


def main():
    check(pmx.model.is_open(), "a model must be open")
    part = list(pmx.model.geometry.parts)[0]
    face_data = part.get_face_data()
    geometry_ids = dict((int(i), int(g)) for i, g in zip(face_data.ids, face_data.geometry_ids))
    detected = detected_faces(part, [face for face, _, _ in FACES])
    check(len(detected) == len(FACES), "faces split into patches: " + str(len(detected)) + " of " + str(len(FACES)))
    mesh(part)
    for face, max_broken, min_sine in FACES:
        number, triangles, irregular, broken, worst = measure(part, geometry_ids[face])
        print("face", face, "elements", number, "triangles", triangles, "irregular", irregular, "off the rule", broken,
              "worst corner sine", round(worst, 3))
        check(number > 0 and triangles == 0, "face " + str(face) + " has " + str(triangles) + " triangles")
        check(irregular == 0, "face " + str(face) + " has " + str(irregular) + " irregular inner nodes")
        check(broken <= max_broken, "face " + str(face) + " has " + str(broken) + " nodes off the boundary rule")
        check(worst >= min_sine, "face " + str(face) + " has the worst corner sine " + str(round(worst, 3)))
    print("TEST PASSED")


main()
