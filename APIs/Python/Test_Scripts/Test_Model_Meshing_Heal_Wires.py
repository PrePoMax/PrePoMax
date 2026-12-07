#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks that the import heals a hole wire that runs the way the outer wire of its face runs (GmshBrepHealing). OCC
#takes such a face as the plate and the hole together and triangulates only the hole, so the visualization, the
#structured detectors and the volume of a solid see another part than gmsh meshes.
#
#  - heal_wires.brep: a plate 60 x 40 x 10 with a through hole of r 10, whose section was built with the hole of two
#    half circles each given by its centre (Models/Generators/Make_Heal_Wires.py), so both caps carry the hole wire
#    turned the wrong way: a volume of 27141.59 and caps of 2714.16 before the healing. After the import the caps are
#    the plate less the hole, 2085.84, the volume 20858.41, and the output names the healing.
#  - Swept from a cap at the element size 5 the solid is hexahedra only, and meshed by Netgen tetrahedra only; the
#    volume of either mesh is that of the solid within one percent.
#  The plates of submap_plates.brep and submap_holes.brep with such a hole are checked as submapped faces in
#  Test_Model_Meshing_Submap and Test_Model_Meshing_Submap_Holes.
#
#  PrePoMax.com -f heal_wires.brep -u MM_TON_S_C --script Test_Model_Meshing_Heal_Wires.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

import math
from System.Reflection import BindingFlags
from System.Windows.Forms import Application

MAX_SIZE = 5.0
CAP_AREA = 60 * 40 - math.pi * 10 ** 2
VOLUME = CAP_AREA * 10


def check(condition, message):
    if not condition:
        raise Exception("TEST FAILED: " + message)


def output_lines():
    form = [form for form in Application.OpenForms if form.GetType().Name == "FrmMain"][0]
    return list(form.GetType().GetField("_outputLines", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form))


def mesh(part, sweep):
    items = pmx.model.mesh.setup_items
    selection = pmx.create.selection_by_ids('geometry', 'parts', 'parts', [part.id])
    items.add_meshing_parameters("PyTest_Heal_Size", selection, relative_size=False, max_size=MAX_SIZE,
                                 min_size=MAX_SIZE / 10)
    names = ["PyTest_Heal_Size"]
    if sweep:
        items.add_sweep_mesh("PyTest_Heal_Sweep", pmx.create.selection_by_ids('geometry', 'geometry', 'parts',
                                                                              [part.id]))
        names.append("PyTest_Heal_Sweep")
    else:
        items.add_netgen_mesh("PyTest_Heal_Netgen", pmx.create.selection_by_ids('geometry', 'geometry', 'parts',
                                                                                [part.id]))
        names.append("PyTest_Heal_Netgen")
    try:
        report = pmx.model.mesh.generate(part.name)
    finally:
        items.remove(names)
    check(report[part.name] == "", "meshing the healed solid reported: " + report[part.name])
    meshed = [mesh_part for mesh_part in pmx.model.parts if mesh_part.name == part.name]
    check(len(meshed) == 1, "the healed solid was not meshed")
    data = pmx.model.elements.get_data()
    index = dict((int(element_id), i) for i, element_id in enumerate(data.ids))
    counts = [int(data.node_counts[index[int(e)]]) for e in meshed[0].get_element_ids()]
    return meshed[0], counts


def main():
    parts = list(pmx.model.geometry.parts)
    check(len(parts) == 1, "heal_wires.brep must import as one part: " + str(len(parts)))
    part = parts[0]
    check(any("was healed" in line for line in output_lines()), "the import did not name the healing")
    areas = sorted(float(a) for a in part.get_face_data().areas)
    caps = [a for a in areas if a > 1000]
    check(len(areas) == 8 and len(caps) == 2 and all(abs(a - CAP_AREA) < 1E-6 * CAP_AREA for a in caps),
          "the caps of the healed solid are not the plate less the hole: " + str(areas))
    check(abs(part.volume - VOLUME) < 1E-6 * VOLUME, "the healed solid has the volume " + str(part.volume) +
          " instead of " + str(VOLUME))
    print("healed solid: volume %.3f, caps %s" % (part.volume, [round(a, 3) for a in caps]))
    for sweep, kind, nodes in [(True, "hexahedra", (8, 20)), (False, "tetrahedra", (4, 10))]:
        meshed, counts = mesh(part, sweep)
        check(len(counts) > 0 and all(count in nodes for count in counts),
              "the healed solid must be " + kind + " only: node counts " + str(sorted(set(counts))))
        volume = meshed.volume
        check(abs(volume - VOLUME) < 0.01 * VOLUME, "the " + kind + " of the healed solid have the volume " +
              str(volume) + " instead of " + str(VOLUME))
        print("%s: %d elements, volume %.3f" % (kind, len(counts), volume))


main()
print("TEST PASSED")
