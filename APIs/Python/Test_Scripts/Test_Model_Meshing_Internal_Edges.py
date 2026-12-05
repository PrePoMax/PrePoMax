#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks the structured grids of shell faces with an edge lying inside them, such as the edge a rib stands on. The grid
#is laid between the boundary loops of the face as if the edge were not there, and the line of the grid nearest to the
#edge then becomes the edge: its nodes are the nodes of the edge, and the other inner nodes are smoothed around them.
#An edge inside takes elements as long as those on the boundary of its face are in the mean, one at least, so that the
#line it follows carries as many. A face whose grid has no such line, or is poor along it, is meshed free.
#
#  - internal_edges.brep: plane faces side by side, one part each, meshed by the shell item with the quad-dominant
#    recombination at the element size 10:
#      a plate 100 x 40 with an edge 12 long that leaves a side at a right angle,
#      the plate with an edge 40 long that touches no side,
#      the plate with a rib 40 x 15 standing on such a line,
#      the plate with an edge that leaves a side at 45 degrees,
#      an L of the legs 100 x 40 and 40 x 100 with an edge 12 long that leaves a side,
#      an annulus of r 30 and r 15 with an edge 8 long that leaves the outer circle towards the centre,
#      the plate with an edge 12 long that leaves a side and one 20 long that goes on from its end along the side,
#      a triangle with an edge 12 long that leaves the middle of a side.
#    Every face but the one with the edge at 45 degrees is quadrilaterals only, as many as recorded, with the inner
#    nodes in as many elements as its grid has them - four each on the plates, the L and the annulus, three at the one
#    node where the three blocks of the triangle meet - and a worst corner sine as recorded; the edges inside carry
#    the recorded numbers of elements, and the meshing writes no message. The grid of the plate has no line at 45
#    degrees: that face is meshed free, quadrilaterals only, with the message that says so.
#  The model is written by Models/Generators/Make_Internal_Edges.py.
#
#  PrePoMax.com -f internal_edges.brep -u MM_TON_S_C --script Test_Model_Meshing_Internal_Edges.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

import math
import os
import sys
from System.Reflection import BindingFlags
from System.Windows.Forms import Application

MAX_SIZE = 10.0
SPACING = 150.0
SHAPES = ["stub", "floating", "rib", "slanted", "L", "annulus", "bent", "triangle"]
# By shape: the elements, the inner nodes that are not in four elements, the floor of the worst corner sine and the
# numbers of elements of the edges inside by their lengths; None for the face that is meshed free
EXPECTED = {"stub": (44, 0, 0.9, {12.0: 1}),
            "floating": (40, 0, 0.99, {40.0: 4}),
            "rib": (48, None, 0.99, {40.0: 4}),
            "slanted": None,
            "L": (68, 0, 0.9, {12.0: 1}),
            "annulus": (72, 0, 0.9, {8.0: 1}),
            "bent": (44, 0, 0.9, {12.0: 1, 20.0: 2}),
            "triangle": (84, 1, 0.7, {12.0: 1})}
FREE_MESSAGE = "is meshed free - no line of its grid runs along Edge"


def check(condition, message):
    if not condition:
        raise Exception("TEST FAILED: " + message)


def parts_by_x():
    parts = {}
    for part in pmx.model.geometry.parts:
        xs = [c[0] for c in part.get_vertex_data().coordinates]
        parts[SHAPES[int(round(min(xs) / SPACING))]] = part
    check(sorted(parts) == sorted(SHAPES), "the parts were not all found: " + str(sorted(parts)))
    return parts


def messages(part_name):
    """The lines the last meshing of the part wrote to the output window about a face meshed free."""
    form = [form for form in Application.OpenForms if form.GetType().Name == "FrmMain"][0]
    lines = list(form.GetType().GetField("_outputLines", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form))
    starts = [i for i, line in enumerate(lines) if line.rstrip().endswith("Create mesh: " + part_name)]
    check(len(starts) > 0, "the output window does not show the meshing of " + part_name)
    return [line.strip() for line in lines[starts[-1]:] if "meshed free" in line or "meshed without" in line]


def mesh(part):
    items = pmx.model.mesh.setup_items
    items.add_meshing_parameters("PyTest_Inside_Size", pmx.create.selection_by_ids('geometry', 'parts', 'parts',
                                                                                   [part.id]),
                                 relative_size=False, max_size=MAX_SIZE, min_size=MAX_SIZE / 10)
    items.add_shell_gmsh("PyTest_Inside", pmx.create.selection_by_ids('geometry', 'geometry', 'parts', [part.id]),
                         algorithm_recombine="QuadDominant")
    try:
        report = pmx.model.mesh.generate(part.name)
    finally:
        items.remove(["PyTest_Inside", "PyTest_Inside_Size"])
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

    def irregular_inner_nodes(self):
        uses = {}
        valence = {}
        for element in self.elements:
            for k in range(len(element)):
                edge = tuple(sorted((element[k], element[(k + 1) % len(element)])))
                uses[edge] = uses.get(edge, 0) + 1
                valence[element[k]] = valence.get(element[k], 0) + 1
        boundary = set(node for edge, count in uses.items() if count == 1 for node in edge)
        return len([node for node in valence if node not in boundary and valence[node] != 4])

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


def edge_elements(part, length):
    """The elements on the one edge of the part of the given length that lies in z = 0 and off the outline."""
    data = part.get_edge_data()
    found = [int(geometry_id) for geometry_id, edge_length in zip(data.geometry_ids, data.lengths)
             if abs(float(edge_length) - length) < 1E-3]
    check(len(found) >= 1, part.name + " has no edge of the length " + str(length))
    return [pmx.create.selection_by_ids('femodel', 'nodes', 'geometry', [geometry_id]).preview().count // 2
            for geometry_id in found]


def main():
    check(pmx.model.is_open(), "a model must be open")
    parts = parts_by_x()
    for shape in SHAPES:
        part = parts[shape]
        mesh(part)
        face = FaceMesh(part.name)
        written = messages(part.name)
        quality = face.min_corner_sine()
        expected = EXPECTED[shape]
        print(shape + ":", len(face.elements), "elements,", face.triangles(), "triangles, irregular inner nodes",
              face.irregular_inner_nodes(), "worst corner sine", round(quality, 3), "messages", written)
        check(face.triangles() == 0, "the " + shape + " has " + str(face.triangles()) + " triangles")
        if expected is None:
            check(len(written) == 1 and FREE_MESSAGE in written[0],
                  "the " + shape + " must be meshed free with a message: " + str(written))
            continue
        num_of_elements, num_of_irregular, floor, edges = expected
        check(len(written) == 0, "meshing the " + shape + " wrote: " + str(written))
        check(len(face.elements) == num_of_elements, "the " + shape + " has " + str(len(face.elements)) +
              " elements instead of " + str(num_of_elements))
        if num_of_irregular is not None:
            check(face.irregular_inner_nodes() == num_of_irregular, "the " + shape + " has " +
                  str(face.irregular_inner_nodes()) + " inner nodes that are not in four elements instead of " +
                  str(num_of_irregular))
        check(quality >= floor, "the " + shape + " has a corner of the sine " + str(quality) + ", below " + str(floor))
        for length in sorted(edges):
            counts = edge_elements(part, length)
            print("   edge of the length", length, "carries", counts)
            check(edges[length] in counts, "the edge of the length " + str(length) + " inside the " + shape +
                  " carries " + str(counts) + " elements instead of " + str(edges[length]))
    print("TEST PASSED")


main()
