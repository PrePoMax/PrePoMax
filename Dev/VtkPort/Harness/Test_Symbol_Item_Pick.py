#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#A click on a symbol of the view while an item dialog is open goes to the dialog: a click on a reference point sets
#the reference point of a region that can lie on one, and a click on a coordinate system sets the coordinate
#system of a dialog that shows one; a second click on it, or a Ctrl+click on it, sets the global system back and a
#Shift+click only sets. The click decides the region type: on a reference point a region that is being
#selected becomes a Reference point name region, and a click on the model turns it back into a selection. The
#dialogs are opened as the menus open them, and the click is a real one (Win32 messages to the VTK window).
#Checked for a reference point: a boundary condition, a load, an initial condition, a nodal history output, a
#point spring, a point mass and the reference point of a rigid body while its other region is being selected,
#where only a click on the dot itself is taken from the selection; an item that cannot lie on a reference point
#leaves the click to the selection. Checked for a coordinate system: a boundary condition while its region is
#being selected, a load on a reference point, a material orientation and a distribution; a load that shows no
#coordinate system leaves the click alone. Without a dialog the click still selects the item in the model tree.
#
#  PrePoMax.com -f cube.inp -u MM_TON_S_C --script Test_Symbol_Item_Pick.py --scriptArgs "<harness>" -g No -w <work>
#
#Expected process exit code 0 and "TEST PASSED".

import ctypes
import sys
import time
from ctypes import wintypes

HARNESS = " ".join(sys.argv[1:])
sys.path.insert(0, HARNESS)
import vtkport  # noqa: E402
import System  # noqa: E402
from CaeGlobals import vtkSelectBy  # noqa: E402

VTK = vtkport.VTK
CONTROLLER = vtkport.CONTROLLER
FORM = vtkport.FORM
FLAGS = vtkport.FLAGS
on_ui = vtkport.on_ui
WM_MOUSEMOVE, WM_LBUTTONDOWN, WM_LBUTTONUP, MK_LBUTTON = 0x0200, 0x0201, 0x0202, 0x0001
MK_SHIFT, MK_CONTROL, VK_SHIFT, VK_CONTROL = 0x0004, 0x0008, 0x10, 0x11
GLOBAL_SYSTEM = "Global"
SIZE = (800, 600)
STEP = "Step-1"
POINT_A, POINT_B = "RP_A", "RP_B"
SYSTEM_A, SYSTEM_B = "CS_A", "CS_B"
REFERENCE_POINT_TYPE = "Reference point name"
RESULTS = []
FOUND_SYMBOLS = set()
USER32 = ctypes.WinDLL("user32", use_last_error=True)
USER32.GetWindow.restype = wintypes.HWND
USER32.GetWindow.argtypes = [wintypes.HWND, wintypes.UINT]
USER32.SendMessageW.restype = ctypes.c_ssize_t
USER32.SendMessageW.argtypes = [wintypes.HWND, wintypes.UINT, ctypes.c_size_t, ctypes.c_ssize_t]
USER32.GetKeyboardState.argtypes = [ctypes.c_void_p]
USER32.SetKeyboardState.argtypes = [ctypes.c_void_p]


def check(condition, text, detail=""):
    RESULTS.append(["ok" if condition else "FAIL", text, str(detail)])


def find_property(instance, name):
    type_ = instance.GetType()
    while type_ is not None:
        property_ = type_.GetProperty(name, FLAGS | System.Reflection.BindingFlags.DeclaredOnly)
        if property_ is not None:
            return property_
        type_ = type_.BaseType
    raise Exception("No property " + name)


def get_property(instance, name):
    return find_property(instance, name).GetValue(instance, None)


def set_property(instance, name, value):
    find_property(instance, name).SetValue(instance, value, None)


def picks(symbol_name, x, y, distance):
    name = VTK.NativeMirror.PickSymbol(x, y, distance)
    return name is not None and (name == symbol_name or name.startswith(symbol_name + ":"))


def symbol_point(symbol_name, middle=True):
    """A point of the view where the symbol pick finds the symbol itself, in the coordinates of the native view: the
    middle of the points of a dot, or the first point of a symbol whose middle may lie off it"""
    width, height = SIZE

    def scan():
        for y in range(2, height, 2):
            for x in range(2, width, 2):
                if picks(symbol_name, x, y, 0):
                    if not middle:
                        return x, y
                    hits = [(i, j) for j in range(y - 20, y + 21) for i in range(x - 20, x + 21)
                            if picks(symbol_name, i, j, 0)]
                    return (int(round(sum(h[0] for h in hits) / float(len(hits)))),
                            int(round(sum(h[1] for h in hits) / float(len(hits)))))
        return None
    return on_ui(scan)


def near_miss_point(symbol_name, point):
    """A point next to the symbol that the pick finds only within the selection distance"""
    distance = vtkport.get_field(VTK, "_selectionDistance")

    def scan():
        for x in range(point[0], point[0] + 40):
            if not picks(symbol_name, x, point[1], 0) and picks(symbol_name, x, point[1], distance):
                return x, point[1]
        return None
    return on_ui(scan)


def model_point():
    """A point of the view on the model with no symbol within the selection distance"""
    distance = 2 * vtkport.get_field(VTK, "_selectionDistance")
    width, height = SIZE

    def scan():
        for y in range(height // 2, height // 2 + 120, 6):
            for x in range(width // 2, width // 2 + 120, 6):
                if VTK.NativeMirror.PickSymbol(x, y, distance) is None:
                    return x, y
        return None
    return on_ui(scan)


def set_key_down(virtual_key, down):
    # Control.ModifierKeys reads the key state of the UI thread, which no mouse message sets
    def run():
        state = (ctypes.c_ubyte * 256)()
        USER32.GetKeyboardState(state)
        state[virtual_key] = 0x80 if down else 0
        USER32.SetKeyboardState(state)
    on_ui(run)


def click(x, y, key=None):
    child, height = on_ui(lambda: [USER32.GetWindow(VTK.NativeHost.Handle.ToInt64(), 5),
                                   VTK.NativeHost.ClientSize.Height])
    wy = height - 1 - y
    key_flag = {None: 0, VK_SHIFT: MK_SHIFT, VK_CONTROL: MK_CONTROL}[key]

    def send(message, wparam):
        on_ui(lambda: USER32.SendMessageW(child, message, wparam | key_flag, (wy << 16) | (x & 0xFFFF)))
    send(WM_MOUSEMOVE, 0)
    time.sleep(0.3)
    if key is not None:
        set_key_down(key, True)
    try:
        send(WM_LBUTTONDOWN, MK_LBUTTON)
        send(WM_LBUTTONUP, 0)
    finally:
        if key is not None:
            set_key_down(key, False)
    on_ui(System.Windows.Forms.Application.DoEvents)


def open_dialog(form_field, create_method, *arguments):
    on_ui(lambda: vtkport.invoke(FORM, create_method, *arguments))
    dialog = vtkport.get_field(FORM, form_field)
    return dialog if on_ui(lambda: dialog.Visible) else None


def select_type(dialog, text):
    def run():
        list_view = vtkport.get_field(dialog, "lvTypes")
        item = list_view.FindItemWithText(text)
        if item is None:
            raise Exception("The dialog has no type " + text)
        item.Selected = True
        System.Windows.Forms.Application.DoEvents()
    on_ui(run)


def set_region_type(dialog, view_field, property_name, region_type):
    """Sets a region type of the shown item as the property grid does and lets the dialog follow it"""
    def run():
        view = vtkport.get_field(dialog, view_field)
        set_property(view, property_name, region_type)
        vtkport.invoke(dialog, "ShowHideSelectionForm")
        vtkport.invoke(dialog, "Highlight")
        System.Windows.Forms.Application.DoEvents()
    on_ui(run)


def region(dialog, item_property, name_property, type_property):
    def run():
        item = get_property(dialog, item_property)
        return [get_property(item, name_property), str(get_property(item, type_property))]
    return on_ui(run)


def close_dialog(dialog):
    on_ui(lambda: vtkport.invoke(dialog, "Hide"))
    on_ui(System.Windows.Forms.Application.DoEvents)


def selected_ids(dialog, item_property, ids_property):
    def run():
        ids = get_property(get_property(dialog, item_property), ids_property)
        return 0 if ids is None else len(ids)
    return on_ui(run)


def check_dialog(label, form_field, create_method, arguments, type_text, view_field, item_property, points,
                 name_property="RegionName", type_property="RegionType", view_type_property="RegionType",
                 ids_property="CreationIds"):
    dialog = open_dialog(form_field, create_method, *arguments)
    check(dialog is not None, label + ": the dialog opens")
    if dialog is None:
        return
    try:
        select_type(dialog, type_text)
        picked = region(dialog, item_property, name_property, type_property)
        check(picked[1] == "Selection", label + ": the region starts as a selection", picked)
        click(*points[POINT_B])
        picked = region(dialog, item_property, name_property, type_property)
        check(picked == [POINT_B, "ReferencePointName"], label + ": a click on " + POINT_B + " turns the selection "
              "into a region on it", picked)
        changed = on_ui(lambda: vtkport.get_field(dialog, "_propertyItemChanged"))
        check(changed, label + ": the pick counts as a change of the item")
        click(*points[POINT_A])
        picked = region(dialog, item_property, name_property, type_property)
        check(picked == [POINT_A, "ReferencePointName"], label + ": a click on " + POINT_A + " sets it", picked)
        #
        click(*points["model"])
        picked = region(dialog, item_property, name_property, type_property)
        ids = selected_ids(dialog, item_property, ids_property)
        check(picked[1] == "Selection" and ids > 0, label + ": a click on the model turns the region back into a "
              "selection", picked + [ids])
        click(*points[POINT_B])
        picked = region(dialog, item_property, name_property, type_property)
        check(picked == [POINT_B, "ReferencePointName"], label + ": a click on " + POINT_B + " after a selection "
              "sets it", picked)
        #
        set_region_type(dialog, view_field, view_type_property, "Selection")
        set_region_type(dialog, view_field, view_type_property, REFERENCE_POINT_TYPE)
        click(*points[POINT_A])
        picked = region(dialog, item_property, name_property, type_property)
        check(picked == [POINT_A, "ReferencePointName"], label + ": a click on " + POINT_A + " sets it for a region "
              "type chosen in the list", picked)
    finally:
        close_dialog(dialog)


def check_item_without_reference_point(points):
    label = "pressure load"
    dialog = open_dialog("_frmLoad", "CreateLoad", STEP)
    if dialog is None:
        check(False, label + ": the dialog opens")
        return
    try:
        select_type(dialog, "Pressure")
        click(*points[POINT_B])
        picked = region(dialog, "FELoad", "RegionName", "RegionType")
        check(picked[1] == "Selection" and picked[0] != POINT_B, label + ": a click on a reference point is left to "
              "the selection", picked)
    finally:
        close_dialog(dialog)


def check_rigid_body_while_selecting(points):
    label = "rigid body"
    dialog = open_dialog("_frmConstraint", "tsmiCreateConstraint_Click", None, None)
    check(dialog is not None, label + ": the dialog opens")
    if dialog is None:
        return
    try:
        select_type(dialog, "Rigid Body")
        select_by = on_ui(lambda: CONTROLLER.SelectBy)
        check(select_by != vtkSelectBy.Off and select_by != vtkSelectBy.Default,
              label + ": its other region is being selected", select_by)
        for name in [POINT_B, POINT_A]:
            click(*points[name])
            picked = region(dialog, "Constraint", "MasterRegionName", "MasterRegionType")
            check(picked == [name, "ReferencePointName"], label + ": a click on " + name + " sets it while the other "
                  "region is being selected", picked)
        nodes = on_ui(lambda: CONTROLLER.Selection.Nodes.Count)
        check(nodes == 0, label + ": the click on the reference point selects nothing", nodes)
        near = near_miss_point("REFERENCE_POINT:" + POINT_B, points[POINT_B])
        check(near is not None, label + ": a point next to " + POINT_B + " is within the selection distance", near)
        if near is not None:
            click(*near)
            picked = region(dialog, "Constraint", "MasterRegionName", "MasterRegionType")
            check(picked == [POINT_A, "ReferencePointName"], label + ": a click next to " + POINT_B + " is left to "
                  "the selection of the other region", picked)
    finally:
        close_dialog(dialog)


def coordinate_system(dialog, view_field):
    return on_ui(lambda: get_property(vtkport.get_field(dialog, view_field), "CoordinateSystemName"))


def check_coordinate_system(label, form_field, create_method, arguments, type_text, view_field, points, shown=True,
                            region_type=None):
    dialog = open_dialog(form_field, create_method, *arguments)
    check(dialog is not None, label + ": the dialog opens")
    if dialog is None:
        return
    try:
        if type_text is not None:
            select_type(dialog, type_text)
        if region_type is not None:
            set_region_type(dialog, view_field, "RegionType", region_type)
        before = coordinate_system(dialog, view_field)
        for name in [SYSTEM_B, SYSTEM_A]:
            click(*points[name])
            picked = coordinate_system(dialog, view_field)
            if shown:
                check(picked == name, label + ": a click on " + name + " sets it", picked)
            else:
                check(picked == before, label + ": a click on " + name + " changes nothing", picked)
        if shown:
            changed = on_ui(lambda: vtkport.get_field(dialog, "_propertyItemChanged"))
            check(changed, label + ": the pick counts as a change of the item")
            check_coordinate_system_reset(label, dialog, view_field, points)
    finally:
        close_dialog(dialog)


def check_coordinate_system_reset(label, dialog, view_field, points):
    steps = [(SYSTEM_A, None, GLOBAL_SYSTEM, "a second click on CS_A sets the global system"),
             (SYSTEM_B, None, SYSTEM_B, "a click on CS_B sets it again"),
             (SYSTEM_B, VK_SHIFT, SYSTEM_B, "a Shift+click on the picked CS_B keeps it"),
             (SYSTEM_A, VK_CONTROL, SYSTEM_B, "a Ctrl+click on CS_A, which is not picked, keeps CS_B"),
             (SYSTEM_B, VK_CONTROL, GLOBAL_SYSTEM, "a Ctrl+click on the picked CS_B sets the global system"),
             (SYSTEM_A, VK_CONTROL, GLOBAL_SYSTEM, "a Ctrl+click with the global system picked changes nothing"),
             (SYSTEM_A, VK_SHIFT, SYSTEM_A, "a Shift+click on CS_A sets it")]
    for name, key, expected, text in steps:
        click(*points[name], key=key)
        picked = coordinate_system(dialog, view_field)
        check(picked == expected, label + ": " + text, picked)


def check_tree_pick_without_dialog(points):
    label = "no dialog"
    on_ui(lambda: setattr(CONTROLLER, "SelectBy", vtkSelectBy.Default))
    click(*points[POINT_B])
    tree = vtkport.get_field(vtkport.get_field(FORM, "_modelTree"), "cltvModel")
    names = on_ui(lambda: [node.Text for node in get_property(tree, "SelectedNodes")])
    check(names == [POINT_B], label + ": a click on a reference point selects it in the model tree", names)


def main():
    vtkport.PMX = pmx
    pmx.view.current = "femodel"
    pmx.model.reference_points.add(POINT_A, [0.2, 0.2, 1.3])
    pmx.model.reference_points.add(POINT_B, [0.8, 0.8, 1.3])
    pmx.model.coordinate_systems.add(SYSTEM_A, [0.0, 0.5, 0.5], [1.0, 0.5, 0.5], [0.0, 1.5, 0.5])
    pmx.model.coordinate_systems.add(SYSTEM_B, [1.0, 0.5, 0.5], [1.0, 0.5, 1.5], [2.0, 0.5, 0.5])
    pmx.model.steps.add_static(STEP)
    vtkport.set_viewport_size(*SIZE)
    pmx.view.set_orientation("Isometric")
    on_ui(lambda: CONTROLLER.Redraw(False))
    on_ui(System.Windows.Forms.Application.DoEvents)
    pmx.view.zoom_to_fit()
    on_ui(System.Windows.Forms.Application.DoEvents)
    #
    points = {}
    for name in [POINT_A, POINT_B]:
        points[name] = symbol_point("REFERENCE_POINT:" + name)
        check(points[name] is not None, "the symbol of " + name + " is found in the view",
              points[name] if points[name] is not None else sorted(FOUND_SYMBOLS))
    for name in [SYSTEM_A, SYSTEM_B]:
        points[name] = symbol_point("COORDINATE_SYSTEM:" + name, False)
        check(points[name] is not None, "the symbol of " + name + " is found in the view",
              points[name] if points[name] is not None else sorted(FOUND_SYMBOLS))
    points["model"] = model_point()
    check(points["model"] is not None, "a point of the model without a symbol is found in the view", points["model"])
    if all(points.values()):
        check_dialog("boundary condition", "_frmBoundaryCondition", "CreateBoundaryCondition", [STEP],
                     "Displacement/Rotation", "_viewBc", "BoundaryCondition", points)
        check_dialog("load", "_frmLoad", "CreateLoad", [STEP], "Concentrated Force", "_viewLoad", "FELoad", points)
        check_dialog("initial condition", "_frmInitialCondition", "CreateInitialCondition", [],
                     "Velocity", "_viewInitialCondition", "InitialCondition", points)
        check_dialog("history output", "_frmHistoryOutput", "CreateHistoryOutput", [STEP], "Node Output",
                     "_viewHistoryOutput", "HistoryOutput", points)
        check_dialog("point spring", "_frmConstraint", "tsmiCreateConstraint_Click", [None, None], "Point Spring", "_viewConstraint",
                     "Constraint", points, "MasterRegionName", "MasterRegionType", "MasterRegionType")
        check_dialog("section", "_frmSection", "CreateSection", [], "Point Mass", "_viewSection", "Section", points)
        check_item_without_reference_point(points)
        check_rigid_body_while_selecting(points)
        check_coordinate_system("boundary condition by selection", "_frmBoundaryCondition", "CreateBoundaryCondition",
                                [STEP], "Displacement/Rotation", "_viewBc", points, region_type="Selection")
        check_coordinate_system("load on a reference point", "_frmLoad", "CreateLoad", [STEP], "Concentrated Force",
                                "_viewLoad", points, region_type=REFERENCE_POINT_TYPE)
        check_coordinate_system("gravity load", "_frmLoad", "CreateLoad", [STEP], "Gravity", "_viewLoad", points,
                                shown=False)
        check_coordinate_system("material orientation", "_frmMaterialOrientation", "CreateMaterialOrientation", [],
                                None, "_viewMaterialOrientation", points)
        check_coordinate_system("distribution", "_frmDistribution", "CreateDistribution", [], "From Equation",
                                "_viewDistribution", points)
        check_tree_pick_without_dialog(points)
    for result in RESULTS:
        print("%s %s %s" % tuple(result))
    print("TEST PASSED" if all(r[0] == "ok" for r in RESULTS) else "TEST FAILED")


main()
