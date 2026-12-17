#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks that the thickness of a thin cell is no size the transfinite mesh of a compound is graded from. The edge
#through a cell thinner than the maximum size is meshed with a single element, shorter than the maximum, and graded
#from it the cells next to it got several elements through their own thickness and finer ones along their sides.
#
#  - transfinite_thin_layer.brep: three plates of 40 x 20 stacked along z, 4, 0.8 and 4 thick, as one compound,
#    meshed at the maximum size 4 by the transfinite mesher a compound of boxes gets by default. Every plate holds
#    one layer of 10 x 5 elements.
#  The model is written by Models/Generators/Make_Transfinite_Thin_Layer.py.
#
#  PrePoMax.com -f transfinite_thin_layer.brep -u MM_TON_S_C --script Test_Model_Meshing_Transfinite_Thin_Layer.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

MAX_SIZE = 4.0
SIZE = "PyTest_Size"
ELEMENTS_PER_LAYER = 10 * 5


def check(condition, message):
    if not condition:
        raise Exception("TEST FAILED: " + message)


def parts():
    return pmx.model.geometry.parts


def get_compound():
    names = list(parts().get_names())
    compounds = [name for name in names if parts()[name].get_face_data().count == 0]
    if len(compounds) == 0:
        parts().add_compound(names)
        compounds = [name for name in parts().get_names() if name not in names]
    check(len(compounds) == 1, "the model must hold one compound: " + str(list(parts().get_names())))
    return parts()[compounds[0]]


compound = get_compound()
selection = pmx.create.selection_by_ids('geometry', 'geometry', 'parts', [compound.id])
pmx.model.mesh.setup_items.add_meshing_parameters(SIZE, selection, relative_size=False, max_size=MAX_SIZE,
                                                  min_size=MAX_SIZE / 40, elements_per_edge=1, second_order=False)
report = pmx.model.mesh.generate([compound.name])
check(report[compound.name] == "", "meshing the compound reported: " + report[compound.name])
mesh_parts = list(pmx.model.parts)
check(len(mesh_parts) == 3, "the compound must be meshed as 3 parts: %d" % len(mesh_parts))
for part in mesh_parts:
    levels = sorted(set(round(float(c[2]), 6) for c in part.get_node_coordinates()))
    number_of_elements = len(list(part.get_element_ids()))
    print("%s: z levels %s, %d elements" % (part.name, levels, number_of_elements))
    check(len(levels) == 2, "%s must hold one layer of elements through its thickness: z levels %s" %
                            (part.name, levels))
    check(number_of_elements == ELEMENTS_PER_LAYER, "%s must hold %d elements, as the maximum size gives: %d" %
                                                    (part.name, ELEMENTS_PER_LAYER, number_of_elements))
print("TEST PASSED")
