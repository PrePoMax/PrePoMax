#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks the CAD import: a compound of three solids from a BREP file and a solid with CAD colours from a STEP
#file, imported into one model. The part names and ids, their types, the sub parts of the compound and the group
#they are put in, the counts of faces, edges and vertices, the face types and the colours are compared with the
#values written here, which the import through the files of the processes gave. Run without PREPOMAX_CAD_IMPORT
#the import goes through the geometry kernel worker when cadNative.dll loads; with PREPOMAX_CAD_IMPORT=files
#through the processes; both must give these values. Where the mode is the kernel, the parts must have come out of
#the worker's package - their texts are then known as read back by the worker - so a fall back to the processes,
#which gives the same values, does not pass as a kernel import. A compound has no visualization of its own, so its
#text is qualified only when a query needs it; its sub parts are checked instead.
#
#  PrePoMax.com --script Test_Model_Geometry_Cad_Import.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

import os
import sys

import clr
import System
from System.Reflection import BindingFlags

MODELS = os.path.join(os.path.dirname(os.path.abspath(sys.argv[0])), "Models")
PRINT_ONLY = "print" in sys.argv[1:]

# name: (id, type, faces, edges, vertices, color, face types, cells of a compound)
EXPECTED_PARTS = {
    'Solid_part-1': (1, 'SolidAsShell', 16, 36, 22, [245, 245, 220, 255],
         ['Plane', 'Plane', 'Plane', 'Torus', 'Plane', 'Cylinder', 'Cylinder', 'Plane', 'Plane', 'Cylinder',
          'Plane', 'Torus', 'Torus', 'Plane', 'Plane', 'Plane'],
         []),
    'Solid_part-2': (2, 'SolidAsShell', 14, 36, 24, [143, 188, 143, 255],
         ['Plane', 'Plane', 'Cylinder', 'Plane', 'Cylinder', 'Cylinder', 'Cylinder', 'Plane', 'Torus',
          'Cylinder', 'Torus', 'Plane', 'Torus', 'Plane'],
         []),
    'Solid_part-3': (3, 'SolidAsShell', 19, 46, 28, [240, 230, 140, 255],
         ['Cylinder', 'Plane', 'Cylinder', 'Cylinder', 'Cylinder', 'Plane', 'Cylinder', 'Plane', 'Plane',
          'Plane', 'Plane', 'Cylinder', 'Plane', 'Plane', 'Plane', 'Cylinder', 'Plane', 'Plane', 'Cylinder'],
         []),
    'Compound-1': (4, 'Compound', 0, 0, 0, [192, 192, 192, 255],
         [],
         ['Solid_part-1', 'Solid_part-2', 'Solid_part-3']),
    'Solid_part-4': (5, 'SolidAsShell', 9, 21, 14, [222, 184, 135, 255],
         ['Plane', 'Plane', 'Plane', 'Plane', 'Plane', 'Plane', 'Plane', 'Plane', 'Cylinder'],
         []),
}
EXPECTED_LAYOUT = ['Solid_part-1', 'Solid_part-2', 'Solid_part-3', 'Compound-1', 'Solid_part-4']


def check(condition, message):
    if not condition:
        raise Exception("TEST FAILED: " + message)


def strip_group_ids(layout):
    result = []
    for entry in layout:
        if isinstance(entry, dict):
            result.append({"group_name": str(entry.get("group_name")),
                           "items": strip_group_ids(entry.get("items", []))})
        else:
            result.append(str(entry))
    return result


FLAGS = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static


def get_member(instance, name):
    type_ = instance.GetType()
    while type_ is not None:
        field = type_.GetField(name, FLAGS)
        if field is not None:
            return field.GetValue(instance)
        type_ = type_.BaseType
    raise Exception("TEST FAILED: no member " + name)


def check_kernel_import():
    """Where the mode is the kernel, every CAD part but a compound must carry a text the worker read back."""
    assembly = [a for a in System.AppDomain.CurrentDomain.GetAssemblies() if a.GetName().Name == "PrePoMax"][0]
    mode = str(assembly.GetType("PrePoMax.CadImportMode").GetProperty("Current", FLAGS).GetValue(None))
    if mode != "Kernel":
        print("import mode: " + mode)
        return
    clr.AddReference("CaeMesh")
    from CaeMesh import CadShapeCache, GeometryPart, CompoundGeometryPart
    form = assembly.GetType("PrePoMax.Program").GetField("_mainForm", FLAGS).GetValue(None)
    geometry = get_member(get_member(form, "_controller"), "_model").Geometry
    for part in geometry.Parts.Values:
        if isinstance(part, GeometryPart) and not isinstance(part, CompoundGeometryPart) and part.IsCADPart:
            check(CadShapeCache.IsQualified(part), "the part " + part.Name + " did not come out of the geometry " +
                  "kernel worker: the import fell back to the processes")
    print("import mode: Kernel, every part from the worker's package")


def part_values(part):
    faces = part.get_face_data()
    return (int(part.id), str(part.part_type), int(faces.count), int(part.get_edge_data().count),
            int(part.get_vertex_data().count), [int(c) for c in part.color], [str(t) for t in faces.types],
            [str(n) for n in part.cell_names])


def main():
    pmx.model.properties.unit_system = "MM_TON_S_C"
    pmx.model.properties.model_space = "ThreeD"
    pmx.import_file(os.path.join(MODELS, "revolve_split_cells.brep"))
    pmx.import_file(os.path.join(MODELS, "L_bracket_r.step"))
    parts = {str(part.name): part_values(part) for part in pmx.model.geometry.parts}
    layout = strip_group_ids(pmx.model.tree.get_layout("geometry", "parts"))
    if PRINT_ONLY:
        print("EXPECTED_PARTS = " + repr(parts))
        print("EXPECTED_LAYOUT = " + repr(layout))
        return
    check(sorted(parts) == sorted(EXPECTED_PARTS), "the part names: " + str(sorted(parts)))
    for name, expected in EXPECTED_PARTS.items():
        check(parts[name] == expected, "the part " + name + ": " + str(parts[name]) + ", expected " + str(expected))
    check(layout == EXPECTED_LAYOUT, "the tree of the parts: " + str(layout))
    for part in pmx.model.geometry.parts:
        check(part.is_cad_part, "the part " + part.name + " must be a CAD part")
    check_kernel_import()
    print("TEST PASSED")


main()
