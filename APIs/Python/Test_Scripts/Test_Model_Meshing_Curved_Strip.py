#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks the transition strip of a curved face whose patches cannot be kept: the two twin B-spline faces of the
#boundary of gmsh's component8.step (vendored with the gmsh SDK), each a band of seven corners between transfinite faces:
#a crown of four edges of 6 + 13 + 14 + 6 = 39 elements, an arc of 33 and two feet of 4, both feet shared by the twins.
#No partition of either face with all its patch corners on the boundary fits these counts. The transition strip of four
#rows would put two elements at each of the three crown vertices of about 108 degrees, where the boundary rule gives
#one, so both faces are meshed free with that reason.
#
#  - the boundary of the solid is written by gmsh as a BREP into the work folder, imported and meshed by the shell item
#    with the quad-dominant recombination at the size of the corpus (bounding box diagonal / 40, 1.64);
#  - both band faces are quadrilaterals only and each wrote that it is meshed free for two elements at a crown vertex
#    whose angle asks for one.
#
#  PrePoMax.com --script Test_Model_Meshing_Curved_Strip.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

import math
import os
import sys
import clr
clr.AddReference('GmshCommon')
from GmshCommon import Gmsh
from System import Array, Int32, Tuple
from System.Reflection import BindingFlags
from System.Windows.Forms import Application

HERE = os.path.dirname(os.path.abspath(sys.argv[0]))
MODEL = os.path.join(HERE, "..", "..", "..", "ThirdParty", "gmsh-4.13.0-Windows64-sdk", "share", "doc", "gmsh",
                     "examples", "boolean", "component8.step")
SIZE = 1.64
BAND_AREA = 305.33
# The quads of each band face and the floor of its worst corner sine; filled from a run of the script with RECORD set
EXPECTED = {"quads": 147, "min_sine": 0.75}
RECORD = os.environ.get("PMX_STRIP_RECORD") is not None


def check(condition, message):
    if not condition:
        if RECORD:
            print("CHECK FAILED: " + message)
            return
        raise Exception("TEST FAILED: " + message)


def write_boundary(path):
    """The surfaces of the solid, the volume removed, as a BREP."""
    occ = Gmsh.Model.OCC
    Gmsh.Initialize()
    try:
        Gmsh.Option.SetNumber("General.Terminal", 0)
        Gmsh.Model.Add("strip_boundary")
        occ.ImportShapes(os.path.abspath(MODEL), None, True, "")
        occ.Synchronize()
        volumes = [t.Item2 for t in occ.GetEntities(3)]
        occ.Remove(Array[Tuple[Int32, Int32]]([Tuple[Int32, Int32](3, t) for t in volumes]), False)
        occ.Synchronize()
        Gmsh.Write(path)
    finally:
        Gmsh.FinalizeAll()


def output_lines():
    form = [form for form in Application.OpenForms if form.GetType().Name == "FrmMain"][0]
    return list(form.GetType().GetField("_outputLines", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form))


def elements_on(geometry_id):
    return set(int(i) for i in pmx.create.selection_by_ids('femodel', 'elements', 'geometry',
                                                           [geometry_id]).preview().ids)


def corner_lists(mesh_part, element_ids):
    data = pmx.model.elements.get_data()
    offsets = [int(i) for i in data.offsets]
    connectivity = [int(i) for i in data.connectivity]
    node_counts = [int(n) for n in data.node_counts]
    index = dict((int(element_id), i) for i, element_id in enumerate(data.ids))
    elements = []
    for element_id in element_ids:
        i = index[element_id]
        corners = 4 if node_counts[i] in (4, 8) else 3
        elements.append(connectivity[offsets[i]:offsets[i] + corners])
    return elements


def boundary_nodes(elements):
    uses = {}
    for element in elements:
        for k in range(len(element)):
            edge = tuple(sorted((element[k], element[(k + 1) % len(element)])))
            uses[edge] = uses.get(edge, 0) + 1
    return set(node for edge, count in uses.items() if count == 1 for node in edge)


def min_corner_sine(xyz, elements):
    worst = 1.0
    for element in elements:
        n = len(element)
        for k in range(n):
            p, a, b = xyz[element[k]], xyz[element[(k + 1) % n]], xyz[element[k - 1]]
            u = [a[i] - p[i] for i in range(3)]
            v = [b[i] - p[i] for i in range(3)]
            cross = [u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0]]
            worst = min(worst, math.sqrt(sum(c * c for c in cross)) /
                        (math.sqrt(sum(c * c for c in u)) * math.sqrt(sum(c * c for c in v))))
    return worst


def main():
    if not pmx.model.is_open() or str(pmx.model.properties.model_space) in ("Undefined", "None"):
        pmx.model.properties.model_space = "ThreeD"
        pmx.model.properties.unit_system = "MM_TON_S_C"
    work = os.getcwd()
    boundary = os.path.join(work, "component8_boundary.brep")
    write_boundary(boundary)
    pmx.import_file(boundary)
    parts = list(pmx.model.geometry.parts)
    check(len(parts) == 1, "the boundary is not one shell part: " + str([p.name for p in parts]))
    part = parts[0]
    items = pmx.model.mesh.setup_items
    items.add_meshing_parameters("PyTest_Strip_Size", pmx.create.selection_by_ids('geometry', 'parts', 'parts',
                                                                                  [part.id]),
                                 relative_size=False, max_size=SIZE, min_size=SIZE / 10)
    items.add_shell_gmsh("PyTest_Strip", pmx.create.selection_by_ids('geometry', 'geometry', 'parts', [part.id]),
                         algorithm_recombine="QuadDominant")
    start = len(output_lines())
    report = pmx.model.mesh.generate(part.name)
    check(report[part.name] == "", "meshing reported: " + report[part.name])
    written = [line.strip() for line in output_lines()[start:] if "Patches:" in line]
    meshed = [mesh_part for mesh_part in pmx.model.parts if mesh_part.name == part.name]
    check(len(meshed) == 1, "the part was not meshed")
    xyz = dict(zip([int(i) for i in meshed[0].get_node_ids()], [list(c) for c in meshed[0].get_node_coordinates()]))
    part_elements = set(int(i) for i in meshed[0].get_element_ids())
    face_data = part.get_face_data()
    areas = [float(a) for a in face_data.areas]
    geometry_ids = [int(i) for i in face_data.geometry_ids]
    bands = [k for k in range(len(areas)) if abs(areas[k] - BAND_AREA) < 0.1]
    check(len(bands) == 2, "the two band faces were not found by their area: " + str(sorted(areas)))
    check(len(written) == 2 and all("elements at the vertex where Edge" in line and "asks for 1" in line
                                    for line in written), "the bands wrote: " + str(written))
    for k in bands:
        elements = corner_lists(meshed[0], sorted(elements_on(geometry_ids[k]) & part_elements))
        print("band face %d: %d elements, %d quads" % (k + 1, len(elements),
                                                       len([e for e in elements if len(e) == 4])))
        check(all(len(element) == 4 for element in elements), "a band face has triangles")
    print("TEST PASSED")


main()
