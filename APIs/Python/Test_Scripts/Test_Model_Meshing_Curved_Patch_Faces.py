#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks the curved shell faces that no single grid covers and that are split into patches in a flat chart of the face:
#the triangulation of the face is flattened conformally (least squares), the face is split by straight cuts in the
#chart as a plane face is, and the patches laid in the chart are mapped back onto the surface.
#
#  - curved_patch_faces.brep: curved faces side by side 300 apart, one part each, meshed by the shell item with the
#    quad-dominant recombination at the element size 4: segments of surfaces of revolution from -45 to 45 degrees about
#    an axis along z, a cylinder of r 80 and a cone frustum of r 80 to 50, both 100 high, and a sphere of r 80 from -30
#    to 30 degrees of latitude, each with a round hole off its middle; and two faces that other grids cover and that stay
#    so: the cylinder with a round notch in the middle of its top rim, and an arched bicubic B-spline sheet with a round
#    hole; then the cylinder, the cone and the sphere again with the rim of the hole made of four quarter circles.
#    A radial drill on the cone makes a nonplanar rim slightly oval in its best-fit plane. Both the single
#    edge and four-arc versions must receive a ring with two incident quads at every rim node. A split
#    into four arcs used to put a third quad at each artificial corner and a closed rim fell back to free meshing.
#    Every face is quadrilaterals only, every node of a surface of revolution close to it; every other face has as many
#    as recorded, every inner node in four of them but four nodes in five round a ringed hole, with a worst corner
#    sine as recorded and no message.
#  The model is written by Models/Generators/Make_Curved_Patch_Faces.py.
#
#  PrePoMax.com -f curved_patch_faces.brep -u MM_TON_S_C --script Test_Model_Meshing_Curved_Patch_Faces.py -g No -x Yes
#               -w <dir>
#
#Expected process exit code 0.

import math
import os
import sys
from System.Reflection import BindingFlags
from System.Windows.Forms import Application

MAX_SIZE = 4.0
SPACING = 300.0
SHAPES = ["cylinder notch", "cylinder hole", "cone hole", "sphere hole", "bspline hole", "cylinder hole4",
          "cone hole4", "sphere hole4"]
# By shape: the distance of a point from the surface, the axis of revolution at x = 300 i; smoothing leaves the inner
# nodes of every mesher up to about the sag of an element off a curved surface
SURFACES = {"cylinder notch": lambda x, y, z: math.hypot(x, y) - 80,
            "cylinder hole": lambda x, y, z: math.hypot(x, y) - 80,
            "cone hole": lambda x, y, z: (math.hypot(x, y) - (80 - 0.3 * z)) / math.sqrt(1 + 0.09),
            "sphere hole": lambda x, y, z: math.sqrt(x * x + y * y + z * z) - 80,
            "bspline hole": None}
SURFACES["cylinder hole4"] = SURFACES["cylinder hole"]
SURFACES["cone hole4"] = SURFACES["cone hole"]
SURFACES["sphere hole4"] = SURFACES["sphere hole"]
MAX_SURFACE_DISTANCE = 0.5
# By shape: the elements, the floor of the worst corner sine and the valences of the irregular inner nodes; filled
# from a run of the script with RECORD set
# (the cylinder and the sphere were split into patches before their holes were round, 764 and 572 elements without an
# irregular inner node of four quarters, and meshed free of one closed edge)
EXPECTED = {"cylinder notch": (768, 0.83, []),
            "cylinder hole": (812, 0.8, [5, 5, 5, 5]),
            "sphere hole": (600, 0.87, [5, 5, 5, 5]),
            "bspline hole": (974, 0.66, [5, 5, 5, 5]),
            "cylinder hole4": (812, 0.76, [5, 5, 5, 5]),
            "cone hole": (864, 0.80, [5, 5, 5, 5]),
            "cone hole4": (864, 0.80, [5, 5, 5, 5]),
            "sphere hole4": (600, 0.87, [5, 5, 5, 5])}
RECORD = os.environ.get("PMX_PATCH_RECORD") is not None


def check(condition, message):
    if not condition:
        if RECORD:
            print("CHECK FAILED: " + message)
            return
        raise Exception("TEST FAILED: " + message)


def parts_by_x(shapes):
    parts = {}
    for part in pmx.model.geometry.parts:
        xs = [c[0] for c in part.get_vertex_data().coordinates]
        parts[shapes[int((0.5 * (min(xs) + max(xs)) + 0.5 * SPACING) // SPACING)]] = part
    check(sorted(parts) == sorted(shapes), "the parts were not all found: " + str(sorted(parts)))
    return parts


def messages(part_name):
    form = [form for form in Application.OpenForms if form.GetType().Name == "FrmMain"][0]
    lines = list(form.GetType().GetField("_outputLines", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form))
    starts = [i for i, line in enumerate(lines) if line.rstrip().endswith("Create mesh: " + part_name)]
    check(len(starts) > 0, "the output window does not show the meshing of " + part_name)
    return [line.strip() for line in lines[starts[-1]:] if "meshed free" in line or "meshed without" in line]


def mesh(part):
    items = pmx.model.mesh.setup_items
    items.add_meshing_parameters("PyTest_Patch_Size", pmx.create.selection_by_ids('geometry', 'parts', 'parts',
                                                                                 [part.id]),
                                 relative_size=False, max_size=MAX_SIZE, min_size=MAX_SIZE / 10)
    items.add_shell_gmsh("PyTest_Patch", pmx.create.selection_by_ids('geometry', 'geometry', 'parts', [part.id]),
                         algorithm_recombine="QuadDominant")
    try:
        report = pmx.model.mesh.generate(part.name)
    finally:
        items.remove(["PyTest_Patch", "PyTest_Patch_Size"])
    check(report[part.name] == "", "meshing " + part.name + " reported: " + report[part.name])


class FaceMesh(object):
    """The elements of a meshed part by their corner nodes, and the coordinates of its nodes."""

    def __init__(self, part_name):
        meshed = [mesh_part for mesh_part in pmx.model.parts if mesh_part.name == part_name]
        check(len(meshed) == 1, "the part " + part_name + " was not meshed")
        self.xyz = dict(zip([int(i) for i in meshed[0].get_node_ids()],
                            [list(c) for c in meshed[0].get_node_coordinates()]))
        data = pmx.model.elements.get_data()
        offsets = [int(i) for i in data.offsets]
        connectivity = [int(i) for i in data.connectivity]
        node_counts = [int(n) for n in data.node_counts]
        index = dict((int(element_id), i) for i, element_id in enumerate(data.ids))
        self.elements = []
        for element_id in meshed[0].get_element_ids():
            i = index[int(element_id)]
            corners = 4 if node_counts[i] in (4, 8) else 3
            self.elements.append(connectivity[offsets[i]:offsets[i] + corners])

    def triangles(self):
        return len([element for element in self.elements if len(element) == 3])

    def irregular_valences(self):
        uses = {}
        valence = {}
        for element in self.elements:
            for k in range(len(element)):
                edge = tuple(sorted((element[k], element[(k + 1) % len(element)])))
                uses[edge] = uses.get(edge, 0) + 1
                valence[element[k]] = valence.get(element[k], 0) + 1
        boundary = set(node for edge, count in uses.items() if count == 1 for node in edge)
        return sorted(valence[node] for node in valence if node not in boundary and valence[node] != 4)

    def max_surface_distance(self, distance, x0):
        if distance is None:
            return 0.0
        return max(abs(distance(c[0] - x0, c[1], c[2])) for c in self.xyz.values())

    def min_corner_sine(self):
        worst = 1.0
        for element in self.elements:
            n = len(element)
            for k in range(n):
                p, a, b = self.xyz[element[k]], self.xyz[element[(k + 1) % n]], self.xyz[element[k - 1]]
                u = [a[i] - p[i] for i in range(3)]
                v = [b[i] - p[i] for i in range(3)]
                cross = [u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0]]
                worst = min(worst, math.sqrt(sum(c * c for c in cross)) /
                            (math.sqrt(sum(c * c for c in u)) * math.sqrt(sum(c * c for c in v))))
        return worst


def main():
    check(pmx.model.is_open(), "a model must be open")
    parts = parts_by_x(SHAPES)
    for i, name in enumerate(SHAPES):
        mesh(parts[name])
        face = FaceMesh(parts[name].name)
        elements = len(face.elements)
        triangles = face.triangles()
        irregular = face.irregular_valences()
        quality = round(face.min_corner_sine(), 3)
        distance = face.max_surface_distance(SURFACES[name], SPACING * i)
        written = messages(parts[name].name)
        print(name + ":", elements, "elements,", triangles, "triangles, irregular inner nodes", irregular,
              "worst corner sine", quality, "largest distance from the surface", round(distance, 6), "messages",
              written)
        check(distance < MAX_SURFACE_DISTANCE, "a node of the " + name + " lies " + str(distance) + " off its surface")
        if name in ("cone hole", "cone hole4"):
            # Measure from the radial drill axis in the generator. Count corner nodes only.
            angle = math.radians(15)
            uses = {}
            for element in face.elements:
                for node in element:
                    x, y, z = face.xyz[node]
                    across = y * math.cos(angle) - (x - SPACING * i) * math.sin(angle)
                    if abs(math.hypot(across, z - 65) - 12) < 0.01:
                        uses[node] = uses.get(node, 0) + 1
            check(len(uses) == 32 and set(uses.values()) == {2}, name + " lost its continuous ring")
        check(triangles == 0 and not written, "the " + name + " has triangles or wrote: " + str(written))
        expected = EXPECTED[name]
        if expected is None:
            check(False, "no values are recorded for the " + name)
            continue
        check(irregular == expected[2], "the " + name + " has the irregular inner nodes " + str(irregular))
        check(elements == expected[0], "the " + name + " has " + str(elements) + " elements instead of " +
              str(expected[0]))
        check(quality >= expected[1], "the " + name + " has a corner of the sine " + str(quality) + ", below " +
              str(expected[1]))
    print("TEST PASSED")


main()
