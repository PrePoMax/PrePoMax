#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks the equations of the step values, which the property grid of the step dialog stores next to the values.
#
#  - Every number the dialogs of the step types show takes an equation and keeps it, and the model gets its value.
#  - A changed parameter changes the values, also when one of them limits another one.
#  - A value set by a script, and a value the step limits, lose the equation.
#  - The step controls keep their equations in the same way, and Reset removes them.
#  - An equation with a missing parameter makes the step invalid until the parameter is back.
#
#  PrePoMax.com -f cube.inp -u MM_TON_S_C --script Test_Model_Step_Equations.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

from System import Activator, Array, Object
from System.ComponentModel import TypeDescriptor
from System.Reflection import BindingFlags
from System.Windows.Forms import Application

PREFIX = "PyTest_Step_"
PARAMETER = "PyTest_T"
VIEWS = ["ViewStaticStep", "ViewSlipWearStep", "ViewBoundaryDisplacementStep", "ViewFrequencyStep",
         "ViewComplexFrequencyStep", "ViewBuckleStep", "ViewModalDynamics", "ViewSteadyStateDynamics",
         "ViewDynamicStep", "ViewHeatTransferStep", "ViewUncoupledTempDispStep", "ViewCoupledTempDispStep"]


def check(condition, message):
    if not condition:
        raise Exception("TEST FAILED: " + message)


def controller():
    form = [form for form in Application.OpenForms if form.GetType().Name == "FrmMain"][0]
    return form.GetType().GetField("_controller", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(form)


def call(name, *args):
    instance = controller()
    methods = [method for method in instance.GetType().GetMethods()
               if method.Name == name and len(method.GetParameters()) == len(args)]
    check(len(methods) == 1, "the controller must have one public " + name)
    return methods[0].Invoke(instance, Array[Object](list(args)))


def view_type(name):
    return controller().GetType().Assembly.GetType("PrePoMax." + name)


def make_view(name, step):
    parameters = view_type(name).GetConstructors()[0].GetParameters()
    arguments = [step] + [parameter.DefaultValue for parameter in parameters][1:]
    return Activator.CreateInstance(view_type(name), Array[Object](arguments))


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


def static_values(name):
    step = pmx.model.steps[name]
    return [step.get_value(value) for value in ("time_period", "initial_time_increment")]


def replace_step(name, texts):
    # The view edits a copy, as the dialog does
    step = call("GetStep", name)
    extensions = step.PropertyEquations.GetType().Assembly.GetType("CaeGlobals.ExtensionMethods")
    step = extensions.GetMethod("DeepClone").MakeGenericMethod(step.GetType()).Invoke(None, Array[Object]([step]))
    view = make_view("ViewStaticStep", step)
    for value_name, text in texts:
        set_text(view, value_name, text)
    call("ReplaceStepCommand", name, step)
    return make_view("ViewStaticStep", call("GetStep", name))


def test_every_view():
    count = 0
    for name in VIEWS:
        step_type = view_type(name).GetConstructors()[0].GetParameters()[0].ParameterType
        view = make_view(name, Activator.CreateInstance(step_type, Array[Object]([PREFIX + "View"])))
        for view_property in view.GetType().GetProperties():
            if view_property.PropertyType.Name not in ("Double", "Int32") or not view_property.CanWrite:
                continue
            item = name + "." + view_property.Name
            shown = get_text(view, view_property.Name)
            check(grid_property(view, view_property.Name).PropertyType.Name == "EquationString",
                  item + " takes no equation")
            # A value the step does not limit
            value = raw_value(view, view_property.Name)
            number = 1 if shown == "Default" else value
            set_text(view, view_property.Name, "(" + repr(number) + ")*1")
            check(raw_value(view, view_property.Name) == number,
                  item + " got the value " + str(raw_value(view, view_property.Name)))
            text = get_text(view, view_property.Name)
            check(text.startswith("=(") and text.endswith(")"), item + " lost its equation: " + text)
            set_text(view, view_property.Name, shown)
            check(get_text(view, view_property.Name) == shown, item + " shows " + get_text(view, view_property.Name))
            count += 1
    for view_name, name in [("ViewStaticStep", "OutputFrequency"), ("ViewFrequencyStep", "UpperFrequency"),
                            ("ViewFrequencyStep", "CyclicSymmetryModeMax")]:
        step_type = view_type(view_name).GetConstructors()[0].GetParameters()[0].ParameterType
        view = make_view(view_name, Activator.CreateInstance(step_type, Array[Object]([PREFIX + "View"])))
        check(get_text(view, name) == "Default", view_name + "." + name + " shows " + get_text(view, name))
    check(count > 40, "too few values were checked: " + str(count))
    print("checked values: " + str(count))


def test_parameter_change():
    name = PREFIX + "Static"
    set_parameter(3)
    pmx.model.steps.add_static(name, incrementation_type="Automatic")
    view = replace_step(name, [("TimePeriod", "2*" + PARAMETER), ("InitialTimeIncrement", PARAMETER + "/10 s")])
    check(get_text(view, "TimePeriod") == "=2*" + PARAMETER + "; (6 s)", get_text(view, "TimePeriod"))
    check(static_values(name) == [6, 0.3], "unexpected values: " + str(static_values(name)))
    # The initial increment is larger than the old time period, whichever equation is set first
    set_parameter(50)
    check(static_values(name) == [100, 5], "unexpected values: " + str(static_values(name)))
    replace_step(name, [("TimePeriod", "2*" + PARAMETER)])
    set_parameter(2000)
    check(static_values(name) == [4000, 200], "unexpected values: " + str(static_values(name)))
    set_parameter(3)
    check(static_values(name) == [6, 0.3], "unexpected values: " + str(static_values(name)))
    # A value set by a script replaces the equation, and the other one stays
    pmx.model.steps.replace_static(name, time_period=8)
    set_parameter(5)
    check(static_values(name) == [8, 0.5], "unexpected values: " + str(static_values(name)))
    # The copy keeps the equations
    pmx.model.steps.duplicate([name])
    copy_name = [step.name for step in pmx.model.steps][-1]
    set_parameter(4)
    check(static_values(copy_name) == [8, 0.4], "unexpected values: " + str(static_values(copy_name)))
    pmx.model.steps.remove([copy_name])


def test_limits_and_errors():
    name = PREFIX + "Static"
    # An increment longer than the time period is shortened, so its equation is not kept
    view = replace_step(name, [("InitialTimeIncrement", "9*" + PARAMETER)])
    check(get_text(view, "InitialTimeIncrement") == "8 s", get_text(view, "InitialTimeIncrement"))
    # A shorter time period limits the increment and removes its equation
    view = replace_step(name, [("InitialTimeIncrement", PARAMETER), ("TimePeriod", "1 s")])
    check(get_text(view, "InitialTimeIncrement") == "1 s", get_text(view, "InitialTimeIncrement"))
    try:
        replace_step(name, [("TimePeriod", "-" + PARAMETER)])
        refused = False
    except Exception as ex:
        refused = "positive" in str(ex)
    check(refused, "a negative time period must be refused")
    check(static_values(name) == [1, 1], "the refused value changed the step: " + str(static_values(name)))
    #
    replace_step(name, [("TimePeriod", "2*" + PARAMETER)])
    check(call("GetStep", name).Valid, "the step must be valid")
    pmx.model.parameters.remove([PARAMETER])
    check(not call("GetStep", name).Valid, "a step with a missing parameter must be invalid")
    check(get_text(make_view("ViewStaticStep", call("GetStep", name)), "TimePeriod") == "=2*" + PARAMETER + "; (Error)",
          "the grid must show the equation with the error")
    pmx.model.parameters.add(PARAMETER, 6)
    check(call("GetStep", name).Valid and static_values(name)[0] == 12, "the step must be valid again")


def make_control_view(name, parameter):
    return Activator.CreateInstance(view_type("PropertyViews." + name), Array[Object]([parameter]))


def clone(item):
    extensions = call("GetStep", PREFIX + "Controls").PropertyEquations.GetType().Assembly.GetType("CaeGlobals.ExtensionMethods")
    return extensions.GetMethod("DeepClone").MakeGenericMethod(item.GetType()).Invoke(None, Array[Object]([item]))


def test_step_controls():
    name = PREFIX + "Controls"
    pmx.model.steps.add_static(name)
    step = pmx.model.steps[name]
    step.set_controls([pmx.create.time_incrementation_control(), pmx.create.field_control(), pmx.create.contact_control()])
    views = ["ViewTimeIncrementationStepControlParameter", "ViewFieldStepControlParameter", "ViewContactStepControlParameter"]
    parameters = lambda: list(call("GetStep", name).StepControls.Parameters)
    # Every number of the dialog takes an equation
    count = 0
    controls = clone(call("GetStep", name).StepControls)
    expected = {}
    for view_name, parameter in zip(views, controls.Parameters):
        view = make_control_view(view_name, parameter)
        for view_property in view.GetType().GetProperties():
            if view_property.PropertyType.Name not in ("Double", "Int32") or not view_property.CanWrite:
                continue
            item = view_property.Name
            check(grid_property(view, item).PropertyType.Name == "EquationString", item + " takes no equation")
            factor = 7 if view_property.PropertyType.Name == "Int32" else 0.01
            set_text(view, item, repr(factor) + "*" + PARAMETER)
            expected[(view_name, item)] = factor
            count += 1
    check(count == 24, "24 step control values were expected: " + str(count))
    call("ReplaceStepControlsCommand", name, controls)
    for value in (3, 5, 3):
        set_parameter(value)
        for view_name, parameter in zip(views, parameters()):
            view = make_control_view(view_name, parameter)
            for (owner, item), factor in expected.items():
                if owner != view_name:
                    continue
                check(abs(raw_value(view, item) - factor * value) < 1E-12, item + " is " + str(raw_value(view, item)))
                check(get_text(view, item).startswith("=" + repr(factor) + "*"), item + " shows " + get_text(view, item))
    # The controls replaced before a parameter was changed get its present value
    set_parameter(4)
    call("ReplaceStepControls", name, clone(controls))
    check(parameters()[0].I0 == 28, "the replaced controls have the old value " + str(parameters()[0].I0))
    # A missing parameter
    pmx.model.parameters.remove([PARAMETER])
    check(not call("GetStep", name).Valid, "a step with a missing parameter in the controls must be invalid")
    pmx.model.parameters.add(PARAMETER, 3)
    check(call("GetStep", name).Valid and parameters()[0].I0 == 21, "the step must be valid again")
    # Reset removes the equations
    controls = clone(call("GetStep", name).StepControls)
    view = make_control_view(views[0], controls.Parameters[0])
    set_text(view, "I0", PARAMETER + "+1")
    check(raw_value(view, "I0") == 4, "I0 is " + str(raw_value(view, "I0")))
    controls.Parameters[0].Reset()
    check(controls.Parameters[0].PropertyEquations.Count == 0, "the reset controls must have no equations")
    check(get_text(view, "I0") == "4", "the reset I0 shows " + get_text(view, "I0"))
    # Controls set by a script
    step = pmx.model.steps[name]
    step.set_controls([pmx.create.time_incrementation_control(i0=9)])
    set_parameter(5)
    check(parameters()[0].I0 == 9, "the controls of the script have the value " + str(parameters()[0].I0))
    set_parameter(3)


def main():
    pmx.model.parameters.add(PARAMETER, 3)
    try:
        test_every_view()
        test_parameter_change()
        test_limits_and_errors()
        test_step_controls()
    finally:
        for step in [step.name for step in pmx.model.steps if step.name.startswith(PREFIX)]:
            pmx.model.steps.remove([step])
        if pmx.model.parameters.contains(PARAMETER):
            pmx.model.parameters.remove([PARAMETER])
    print("TEST PASSED")


main()
