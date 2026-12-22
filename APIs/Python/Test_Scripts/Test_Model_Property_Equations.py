#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks the equations of the numbers of the geometry features, mesh setup items, model properties, surface
#interactions, contact pairs and amplitudes, which the property grid stores next to the numbers.
#
#  - Every number the dialogs show takes an equation and keeps it, and the object gets its value.
#  - A changed parameter changes the values of the items in the model.
#  - An equation with a missing parameter makes the item invalid until the parameter is back.
#  - A value set by a script, or reset by another property, loses the equation.
#  - The cells of the amplitude, pressure-overclosure and gap conductance tables take equations too, which follow
#    their rows, and a removed row takes its equations along.
#  - A replayed face offset uses the present value of the parameter.
#
#  PrePoMax.com -f box_and_cylinder.brep -u MM_TON_S_C --script Test_Model_Property_Equations.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

from System import Activator, Array, Double, Object, String
from System.ComponentModel import TypeDescriptor
from System.Reflection import BindingFlags
from System.Windows.Forms import Application

FLAGS = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance
PREFIX = "PyTest_Eq_"
PARAMETER = "PyTest_T"
VIEWS = ["ViewFaceOffset", "ViewGeometryRepair", "ViewSplitByPointAndNormal", "ViewLocalMeshSize",
         "ViewMeshingParameters", "ViewThickenShellMesh", "ViewShellGmsh", "ViewSweepMesh", "ViewTetrahedralGmsh",
         "ViewTransfiniteMesh", "ViewShellMmg", "ViewNetgenMesh", "ViewShellQuadWild", "ViewModelProperties",
         "ViewFriction", "ViewSurfaceBehavior", "ViewAmplitudeTabular"]


def check(condition, message):
    if not condition:
        raise Exception("TEST FAILED: " + message)


def controller():
    form = [form for form in Application.OpenForms if form.GetType().Name == "FrmMain"][0]
    return form.GetType().GetField("_controller", FLAGS).GetValue(form)


def call(name, *args):
    instance = controller()
    methods = [method for method in instance.GetType().GetMethods()
               if method.Name == name and len(method.GetParameters()) == len(args)]
    check(len(methods) == 1, "the controller must have one public " + name)
    return methods[0].Invoke(instance, Array[Object](list(args)))


def model():
    return controller().GetType().GetProperty("Model").GetValue(controller())


def view_type(name):
    types = [item for item in controller().GetType().Assembly.GetTypes() if item.Name == name]
    check(len(types) == 1, "there must be one type " + name)
    return types[0]


def make_view(name, item):
    constructor = [constructor for constructor in view_type(name).GetConstructors()][0]
    arguments = [item] + [0.1] * (len(constructor.GetParameters()) - 1)
    return Activator.CreateInstance(view_type(name), Array[Object](arguments))


def make_item(name):
    item_type = view_type(name).GetConstructors()[0].GetParameters()[0].ParameterType
    if name == "ViewAmplitudeTabular":
        points = Array[Array[Double]]([Array[Double]([0, 0]), Array[Double]([1, 1])])
        return Activator.CreateInstance(item_type, Array[Object]([PREFIX + "Item", points]))
    if item_type.GetConstructor(Array[type(item_type)]([])) is not None:
        return Activator.CreateInstance(item_type)
    return Activator.CreateInstance(item_type, Array[Object]([PREFIX + "Item"]))


def clone(item):
    extensions = item.PropertyEquations.GetType().Assembly.GetType("CaeGlobals.ExtensionMethods")
    return extensions.GetMethod("DeepClone").MakeGenericMethod(item.GetType()).Invoke(None, Array[Object]([item]))


def grid_property(view, name):
    return TypeDescriptor.GetProperties(view)[name]


def set_text(view, name, text):
    descriptor = grid_property(view, name)
    descriptor.SetValue(view, descriptor.Converter.ConvertFrom(text))


def get_text(view, name):
    descriptor = grid_property(view, name)
    return descriptor.Converter.ConvertToString(descriptor.GetValue(view))


def raw_value(view, name):
    return view.GetType().GetProperty(name).GetValue(view)


def set_parameter(value):
    pmx.model.parameters.replace(PARAMETER, PARAMETER, value)


def check_value(value, expected, message):
    check(abs(value - expected) < 1E-9 * max(1, abs(expected)), "%s is %s and not %s" % (message, value, expected))


def test_every_view():
    checked = []
    for name in VIEWS:
        view = make_view(name, make_item(name))
        for view_property in view.GetType().GetProperties():
            if view_property.PropertyType.Name not in ("Double", "Int32") or not view_property.CanWrite:
                continue
            item = name + "." + view_property.Name
            check(grid_property(view, view_property.Name).PropertyType.Name == "EquationString",
                  item + " takes no equation")
            shown = get_text(view, view_property.Name)
            value = raw_value(view, view_property.Name)
            number = value if 0 < abs(value) < 1E30 else 1
            set_text(view, view_property.Name, "(" + repr(number) + ")*1")
            check_value(raw_value(view, view_property.Name), number, item)
            text = get_text(view, view_property.Name)
            check(text.startswith("=(") and text.endswith(")"), item + " lost its equation: " + text)
            if value != 0:
                set_text(view, view_property.Name, shown)
                check(get_text(view, view_property.Name) == shown, item + " shows " + get_text(view, view_property.Name))
            checked.append(item)
    print("checked values: " + str(len(checked)))
    check(len(checked) >= 50, "too few values were checked: " + str(checked))


def check_item(name, view_name, get_item, replace, texts):
    # texts: property of the view, equation, value at 3, value at 4
    item = clone(get_item())
    view = make_view(view_name, item)
    for value_name, text, _, _ in texts:
        set_text(view, value_name, text)
    replace(item)
    for parameter, index in ((3, 2), (4, 3), (3, 2)):
        set_parameter(parameter)
        view = make_view(view_name, get_item())
        for values in texts:
            check_value(raw_value(view, values[0]), values[index], name + "." + values[0])
            check(get_text(view, values[0]).startswith("=" + values[1]), name + "." + values[0] + " lost its equation")


def check_missing_parameter(names_and_items):
    pmx.model.parameters.remove([PARAMETER])
    for name, get_item in names_and_items:
        check(not get_item().Valid, name + " with a missing parameter must be invalid")
    pmx.model.parameters.add(PARAMETER, 3)
    for name, get_item in names_and_items:
        check(get_item().Valid, name + " must be valid again")


def test_mesh_setup(part):
    faces = pmx.create.selection_by_ids('geometry', 'geometry', 'surfaces',
                                        {part.id: list(part.get_face_data().ids)})
    region = pmx.create.selection_by_ids('geometry', 'parts', 'parts', [part.id])
    items = pmx.model.mesh.setup_items
    size_name = PREFIX + "Size"
    parameters_name = PREFIX + "Parameters"
    items.add_local_mesh_size(size_name, faces, element_size=1)
    items.add_meshing_parameters(parameters_name, region, relative_size=False, max_size=2, min_size=1)
    size = lambda: model().Geometry.MeshSetupItems[size_name]
    parameters = lambda: model().Geometry.MeshSetupItems[parameters_name]
    check_item("the local mesh size", "ViewLocalMeshSize", size,
               lambda item: call("ReplaceMeshSetupItemCommand", size_name, item), [("MeshSize", PARAMETER + "/2", 1.5, 2)])
    check_item("the meshing parameters", "ViewMeshingParameters", parameters,
               lambda item: call("ReplaceMeshSetupItemCommand", parameters_name, item),
               [("MaxH", "2*" + PARAMETER, 6, 8), ("MinH", PARAMETER, 3, 4)])
    # The smallest size is larger than the present largest one, whichever is set first
    for value in (100, 0.01, 3):
        set_parameter(value)
        check_value(parameters().MaxH, 2 * value, "the largest size")
        check_value(parameters().MinH, value, "the smallest size")
    check_missing_parameter([("the local mesh size", size), ("the meshing parameters", parameters)])
    # The copy keeps the equations
    pmx.model.mesh.setup_items.duplicate([size_name])
    copy_name = [str(name) for name in model().Geometry.MeshSetupItems.Keys][-1]
    set_parameter(5)
    check(copy_name != size_name, "the item was not duplicated")
    check_value(model().Geometry.MeshSetupItems[copy_name].MeshSize, 2.5, "the size of the copy")
    set_parameter(3)
    for name in (copy_name, size_name, parameters_name):
        items.remove([name])


def test_model_items():
    interaction_name = PREFIX + "Interaction"
    pmx.model.surface_interactions.add(interaction_name, [pmx.create.surface_behavior('Linear', k=1e6),
                                                          pmx.create.friction(0.2)])
    interaction = lambda: model().SurfaceInteractions[interaction_name]

    def get_property(type_name):
        return lambda: [item for item in interaction().Properties if item.GetType().Name == type_name][0]

    def replace_property(changed):
        copy = Activator.CreateInstance(interaction().GetType(), Array[Object]([interaction_name]))
        for item in interaction().Properties:
            copy.AddProperty(changed if item.GetType() == changed.GetType() else clone(item))
        call("ReplaceSurfaceInteractionCommand", interaction_name, copy)

    check_item("the surface behavior", "ViewSurfaceBehavior", get_property("SurfaceBehavior"), replace_property,
               [("K", "1E5*" + PARAMETER, 3E5, 4E5)])
    check_item("the friction", "ViewFriction", get_property("Friction"), replace_property,
               [("Coefficient", PARAMETER + "/10", 0.3, 0.4)])
    check(get_text(make_view("ViewSurfaceBehavior", get_property("SurfaceBehavior")()), "K").startswith("=1E5*"),
          "the surface behavior must keep its equation when the friction is replaced")
    # Another type resets the values, so the old equation is not shown with them
    behavior = clone(get_property("SurfaceBehavior")())
    view = make_view("ViewSurfaceBehavior", behavior)
    type_property = view.GetType().GetProperty("PressureOverclosureType")
    linear = type_property.GetValue(view)
    type_property.SetValue(view, [value for value in linear.GetType().GetEnumValues() if str(value) == "Exponential"][0])
    type_property.SetValue(view, linear)
    check(not get_text(view, "K").startswith("="), "the reset value shows the old equation: " + get_text(view, "K"))
    #
    amplitude_name = PREFIX + "Amplitude"
    pmx.model.amplitudes.add(amplitude_name, [[0, 0], [1, 1]])
    amplitude = lambda: model().Amplitudes[amplitude_name]
    check_item("the amplitude", "ViewAmplitudeTabular", amplitude,
               lambda item: call("ReplaceAmplitudeCommand", amplitude_name, item),
               [("ShiftX", PARAMETER + "/2", 1.5, 2), ("ShiftY", "-" + PARAMETER, -3, -4)])
    check_missing_parameter([("the surface interaction", interaction), ("the amplitude", amplitude)])
    #
    properties = clone(model().Properties)
    check_item("the model properties", "ViewModelProperties", lambda: model().Properties,
               lambda item: call("ReplaceModelPropertiesCommand", model().Name, item),
               [("AbsoluteZero", "-100*" + PARAMETER, -300, -400)])
    call("ReplaceModelPropertiesCommand", model().Name, properties)
    pmx.model.surface_interactions.remove([interaction_name])
    pmx.model.amplitudes.remove([amplitude_name])


def set_cell(point, name, text):
    descriptor = TypeDescriptor.GetProperties(point)[name]
    descriptor.SetValue(point, descriptor.Converter.ConvertFrom(text))


def get_cell(point, name):
    return point.GetType().GetProperty(name).GetValue(point).Equation


def view_item(view):
    get_base = view.GetType().GetMethod("GetBase")
    return get_base.Invoke(view, None) if get_base is not None else view.GetType().GetProperty("Base").GetValue(view)


def rows_of(table):
    return [list(row) for row in table]


def add_row(points):
    point = Activator.CreateInstance(points.GetType().GetGenericArguments()[0])
    points.Add(point)
    return point


def check_rows(table, expected, message):
    rows = rows_of(table)
    check(len(rows) == len(expected), message + " has the rows " + str(rows))
    for row, expected_row in zip(rows, expected):
        for value, expected_value in zip(row, expected_row):
            check_value(value, expected_value, message)


def check_table(name, view_name, table_name, get_item, replace, columns):
    # columns: the cells in the order of the table
    table = lambda: getattr(get_item(), table_name)
    first, second = columns[:2]
    view = make_view(view_name, clone(get_item()))
    points = view.DataPoints
    points.Clear()
    for i in range(3):
        point = add_row(points)
        for column in columns:
            set_cell(point, column, str(i + 1))
    set_cell(points[1], first, "10*" + PARAMETER)
    set_cell(points[2], second, "=" + PARAMETER + "/4")
    set_cell(points[2], first, "0.123456789012345")
    replace(view_item(view))
    rest = lambda value: [value] * (len(columns) - 2)
    for value in (3, 4, 3):
        set_parameter(value)
        check_rows(table(), [[1, 1] + rest(1), [10 * value, 2] + rest(2), [0.123456789012345, value / 4.0] + rest(3)], name)
    view = make_view(view_name, clone(get_item()))
    check(get_cell(view.DataPoints[1], first) == "=10*" + PARAMETER, name + " shows " + get_cell(view.DataPoints[1], first))
    # The equations follow their rows
    view.DataPoints.RemoveAt(0)
    replace(view_item(view))
    set_parameter(4)
    check_rows(table(), [[40, 2] + rest(2), [0.123456789012345, 1] + rest(3)], name + " without the first row")
    check(get_item().PropertyEquations.Count == 2, name + " must have two equations")
    set_parameter(3)
    # A missing parameter keeps the last values, also when the item is edited meanwhile
    pmx.model.parameters.remove([PARAMETER])
    view = make_view(view_name, clone(get_item()))
    check(get_cell(view.DataPoints[0], first) == "=10*" + PARAMETER, name + " lost the equation without its parameter")
    check_rows(getattr(view_item(view), table_name), [[30, 2] + rest(2), [0.123456789012345, 0.75] + rest(3)], name)
    pmx.model.parameters.add(PARAMETER, 3)
    # A number replaces an equation, however small it is
    view = make_view(view_name, clone(get_item()))
    set_cell(view.DataPoints[0], first, "0")
    replace(view_item(view))
    view = make_view(view_name, clone(get_item()))
    set_cell(view.DataPoints[0], first, "1E-14")
    replace(view_item(view))
    check(rows_of(table())[0][0] == 1E-14, name + " lost a small number")
    check(get_item().PropertyEquations.Count == 1, name + " must have one equation")


def set_enum(item, name, value_name):
    item_property = item.GetType().GetProperty(name)
    values = item_property.PropertyType.GetEnumValues()
    item_property.SetValue(item, [value for value in values if str(value) == value_name][0])


def test_tables():
    amplitude_name = PREFIX + "Table"
    pmx.model.amplitudes.add(amplitude_name, [[0, 0], [1, 1]])
    amplitude = lambda: model().Amplitudes[amplitude_name]
    check_table("the amplitude table", "ViewAmplitudeTabular", "TimeAmplitude", amplitude,
                lambda item: call("ReplaceAmplitudeCommand", amplitude_name, item), ["TimeEq", "AmplitudeEq"])
    # A table set by a script loses the equations it no longer matches
    pmx.model.amplitudes.replace(amplitude_name, amplitude_name, [[0, 0]])
    set_parameter(4)
    check_rows(amplitude().TimeAmplitude, [[0, 0]], "the table of the script")
    check(amplitude().PropertyEquations.Count == 0, "the table of the script must have no equations")
    set_parameter(3)
    #
    interaction_name = PREFIX + "Tables"
    pmx.model.surface_interactions.add(interaction_name, [
        pmx.create.surface_behavior('Tabular', pressure_overclosure=[[0, 0], [1, 1]]),
        pmx.create.gap_conductance(conductance_table=[[1, 0, 0], [2, 1, 0]])])
    interaction = lambda: model().SurfaceInteractions[interaction_name]

    def get_property(type_name):
        return lambda: [item for item in interaction().Properties if item.GetType().Name == type_name][0]

    def replace_property(changed):
        copy = Activator.CreateInstance(interaction().GetType(), Array[Object]([interaction_name]))
        for item in interaction().Properties:
            copy.AddProperty(changed if item.GetType() == changed.GetType() else clone(item))
        call("ReplaceSurfaceInteractionCommand", interaction_name, copy)

    check_table("the pressure-overclosure table", "ViewSurfaceBehavior", "PressureOverclosure",
                get_property("SurfaceBehavior"), replace_property, ["PressureEq", "OverclosureEq"])
    check_table("the gap conductance table", "ViewGapConductance", "ConductnancePressureTemp",
                get_property("GapConductance"), replace_property, ["ConductanceEq", "PressureEq", "TemperatureEq"])
    # A constant conductance uses the first cell only
    view = make_view("ViewGapConductance", clone(get_property("GapConductance")()))
    set_enum(view, "GapConductanceType", "Constant")
    set_text(view, "Conductance", "2*" + PARAMETER)
    replace_property(view_item(view))
    check(get_property("GapConductance")().PropertyEquations.Count == 1, "the conductance must have one equation")
    set_parameter(4)
    view = make_view("ViewGapConductance", get_property("GapConductance")())
    check(get_text(view, "Conductance").startswith("=2*" + PARAMETER + "; (8"), get_text(view, "Conductance"))
    set_parameter(3)
    pmx.model.surface_interactions.remove([interaction_name])
    pmx.model.amplitudes.remove([amplitude_name])


def test_contact_pair():
    item_type = view_type("ViewContactPair").GetConstructors()[0].GetParameters()[0].ParameterType
    constructor = [constructor for constructor in item_type.GetConstructors() if len(constructor.GetParameters()) == 6][0]
    region_type = constructor.GetParameters()[3].ParameterType
    surface = [value for value in region_type.GetEnumValues() if str(value) == "SurfaceName"][0]
    item = constructor.Invoke(Array[Object]([PREFIX + "Contact", "", "", surface, "", surface]))
    view = make_view("ViewContactPair", item)
    set_text(view, "AdjustmentSize", PARAMETER + "/10")
    check_value(item.AdjustmentSize, 0.3, "the adjustment size")
    check(get_text(view, "AdjustmentSize") == "=" + PARAMETER + "/10; (0.3 mm)", get_text(view, "AdjustmentSize"))


def test_face_offset_replay(part):
    parts = pmx.model.geometry.parts
    face_id = list(part.get_face_data().ids)[0]
    # The mesh setup item gives the selection of the face, as the dialog of the face offset stores it
    size_name = PREFIX + "Face"
    pmx.model.mesh.setup_items.add_local_mesh_size(
        size_name, pmx.create.selection_by_ids('geometry', 'geometry', 'surfaces', {part.id: [face_id]}), element_size=1)
    face_offset = make_item("ViewFaceOffset")
    face_offset.CreationData = model().Geometry.MeshSetupItems[size_name].CreationData.DeepCopy(True, False)
    pmx.model.mesh.setup_items.remove([size_name])
    set_text(make_view("ViewFaceOffset", face_offset), "Offset", PARAMETER)
    command_type = [item for item in controller().GetType().Assembly.GetTypes() if item.Name == "COffsetFace"][0]
    command = Activator.CreateInstance(command_type, Array[Object]([face_offset]))
    positions = {}
    for value in (3, 6, 4):
        set_parameter(value)
        before = set(str(name) for name in model().Geometry.Parts.Keys)
        command.Execute(controller())
        names = [str(name) for name in model().Geometry.Parts.Keys if str(name) not in before]
        check(len(names) == 1, "the face offset must add one part: " + str(names))
        box = model().Geometry.Parts[names[0]].BoundingBox
        positions[value] = [box.MinX + box.MaxX, box.MinY + box.MaxY, box.MinZ + box.MaxZ]
        parts.remove(names)
    for value in (6, 4):
        distance = sum(abs(a - b) for a, b in zip(positions[value], positions[3])) / 2
        check(abs(distance - (value - 3)) < 1E-4, "the offsets by %s and by 3 are %s apart" % (value, distance))
    set_parameter(3)


def main():
    pmx.model.parameters.add(PARAMETER, 3)
    try:
        test_every_view()
        part = [part for part in pmx.model.geometry.parts if part.get_face_data().count == 6][0]
        test_mesh_setup(part)
        test_model_items()
        test_tables()
        test_contact_pair()
        test_face_offset_replay(part)
    finally:
        if pmx.model.parameters.contains(PARAMETER):
            pmx.model.parameters.remove([PARAMETER])
    print("TEST PASSED")


main()
