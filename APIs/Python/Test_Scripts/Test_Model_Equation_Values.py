#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks the values of equations and the equations that must be refused, as NCalc 7.7.0 calculates them. A changed
#value here after a change of the NCalc version means that the equations of the models of the users change.
#
#  PrePoMax.com -f cube.inp -u MM_TON_S_C --script Test_Model_Equation_Values.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.
import os
import shutil
import sys
import tempfile

PREFIX = "PyTest_Equation_"
RESULT = PREFIX + "Result"
DISTRIBUTION = PREFIX + "Distribution"
TEMPERATURE = PREFIX + "Temperature"

# The parameters the equations use; the names are case sensitive in an equation
PARAMETERS = [("a", 2.0), ("b", 3.0), ("c", -1.5), ("d", 0.0), ("E", 210000.0), ("Width_1", 12.75)]

# The equation and its value
VALUES = [
    ("1/2", 0.5), ("7/2", 3.5), ("1/2/2", 0.25), ("5%3", 2.0), ("-5%3", -2.0), ("210000*20000", 4200000000.0),
    ("2147483647+1", 2147483648.0), ("2+3*4", 14.0), ("(2+3)*4", 20.0), ("2--3", 5.0), ("2*-3", -6.0), ("-(-3)", 3.0),
    ("1e3", 1000.0), ("1E-3", 0.001), ("1.5E+3", 1500.0), ("2.5e-3*4", 0.01), (".5", 0.5),
    ("0.1+0.2", 0.30000000000000004), ("1/3", 0.3333333333333333), ("2147483648", 2147483648.0),
    ("123456789012", 123456789012.0), ("2100000000000", 2100000000000.0), ("9007199254740993", 9007199254740992.0),
    ("9007199254740993.0", 9007199254740992.0), ("12345678", 12345678.0), ("a", 2.0), ("a*b+c", 4.5),
    ("a/b", 0.6666666666666666), ("-a", -2.0), ("2*Pi*a", 12.566370614359172), ("2*pi", 6.283185307179586),
    ("Pi", 3.141592653589793), ("[a]*2", 4.0), ("[Width_1]/2", 6.375), ("E*Width_1/2", 1338750.0),
    ("E/(2*(1+0.3))", 80769.23076923077), ("E-a", 209998.0), ("2*E-a", 419998.0), ("3*E+a", 630002.0),
    ("E -a", 209998.0), ("a-E", -209998.0), ("a*E", 420000.0), ("E-Sin(a)", 209999.0907025732), ("Abs(c)", 1.5),
    ("abs(-1e-30)", 1e-30), ("ABS(1e30)", 1e+30), ("Acos(0.5)", 1.0471975511965979),
    ("Asin(0.5)", 0.5235987755982989), ("Atan(0.5)", 0.4636476090008061), ("Ceiling(2.1)", 3.0),
    ("Cos(1)", 0.5403023058681398), ("Exp(1)", 2.718281828459045), ("Floor(-2.1)", -3.0),
    ("IEEERemainder(5,3)", -1.0), ("Ln(10)", 2.302585092994046), ("Log(8,2)", 3.0), ("Log10(1000)", 3.0),
    ("Max(0,0.7)", 0.7), ("Max(a,b)", 3.0), ("Min(a,0.5)", 0.5), ("Pow(2,3)", 8.0),
    ("Pow(a,0.5)", 1.4142135623730951), ("Round(2.5,0)", 2.0), ("Round(3.5,0)", 4.0), ("Round(2.675,2)", 2.68),
    ("Sign(c)", -1.0), ("Sin(1)", 0.8414709848078965), ("SIN(1)", 0.8414709848078965),
    ("Sqrt(2)", 1.4142135623730951), ("Tan(1)", 1.5574077246549023), ("Truncate(-2.7)", -2.0),
    ("Max(Max(a,b),Min(5,c))", 3.0), ("Sqrt(Pow(a,2)+Pow(b,2))", 3.605551275463989), ("Dist(1,1)", 0.0),
    ("If(a>1,2,3)", 2.0), ("IF(a<1,2,3)", 3.0), ("If(a>1,If(b>5,1,2),3)", 2.0), ("If(a>1,b,missing)", 3.0),
    ("a>1?2:3", 2.0), ("(a>1?2:3)*2", 4.0), ("a?(b?1:2):3", 1.0), ("in(a,1,2)", 1.0), ("in(a,1,3)", 0.0),
    ("a>1", 1.0), ("a<1", 0.0), ("a>=2", 1.0), ("a<=2", 1.0), ("a=2", 1.0), ("a==2", 1.0), ("a!=2", 0.0),
    ("a<>2", 0.0), ("a>1&&b>5", 0.0), ("a>1||b>5", 1.0), ("!(a>1)", 0.0), ("not(a>1)", 0.0), ("Sign(a)*(a+1)", 3.0),
    ("6&3", 2.0), ("6|3", 7.0), ("1<<4", 16.0), ("256>>4", 16.0),
    ("~3", 1.8446744073709552e+19), ("2.5&3", 2.0), ("3.5&1", 0.0), ("'5'+1", 6.0),
    ("'5'*'2'", 10.0), ("'a'='a'", 1.0), ("'abc'", 0.0), ("true", 1.0), ("false", 0.0),
    ("#1/2/2020#<#1/3/2020#", 1.0), ("\"5\"", 5.0), ("5.+a", 7.0), ("--a", 2.0), ("!!a", 1.0), ("2++3", 5.0),
    ("2**3", 8.0), ("-2**2", -4.0), ("a!", 2.0), ("5.", 5.0), ("E+5", 210005.0), ("0x10", 16.0),
    ("99999999999999999999", 1e+20), ("'5'*2.5", 12.5), ("True", 1.0), ("(a)AND(b)", 1.0),
    ("NOT(a)", 0.0), ("a??1", 2.0), ("Ifs(a>1,1,2)", 1.0), ("Atan2(1,2)", 0.4636476090008061),
    ("-d", 0.0),
    # The sign ^ is a power, as **
    ("2^3", 8.0), ("a^b", 8.0), ("2*a^2", 8.0), ("-a^2", -4.0), ("(-a)^2", 4.0), ("2^3^2", 512.0),
    ("a^0.5", 1.4142135623730951), ("a^-1", 0.5), ("2^-a", 0.25), ("2**-a", 0.25), ("10^-3", 0.001),
    ("2^-a^b", 0.00390625), ("2^-Max(a,b)*2", 0.25),
    ("Sqrt(a^2+b^2)", 3.605551275463989), ("E*a^3/12", 140000.0), ("a^2>b", 1.0), ("'a^b'='a^b'", 1.0),
]

# These equations must be refused
ERRORS = [
    "1+", "a^", "^a", "a^^b", "*a", "(a", "a)", "()", "a b", "2 3", "2a", "2(3)", "(a)(b)", "a,b", "(a,b)", "Max(a)",
    "Max(1,2,3)", "Max(1,)", "Sin()", "Sin(1,2)", "Abs(1,2)", "If(1,2)", "Pow(2)", "Dist(1)", "Ln()", "-!a", "+a",
    "50%", "1/0", "-1/0", "0/0", "a/d", "Sqrt(-1)", "Ln(-1)", "1e", "e+5", "1.5.2", "1,5", "c&1", "a&c",
    "(a>1)*2", "(a>1)+1", "(a>1)+(b>1)", "a+(b>1)", "a*(b>1)", "'x'*2", "true+1", "a?1", "a:1", "1=", "a===b", "a=>b",
    "Cosh(1)", "Trunc(1.5)", "Foo()", "[missing]", "[]", "#abc#", "[Sin](a", "'5", "ln(2,3)", "@a", "a@", "5$",
    "$a+1", "a{}+1", "1#2", "1.5e+a", "a\\", "(1,2)",
]

# These parameters and functions do not exist, and the message must name them
MISSING_NAMES = [("a+missing", "missing"), ("A", "A"), ("width_1", "width_1"), ("NoFunction(a)", "NoFunction"),
                 ("Max(a,missing)", "missing")]

# An equation of x, y and z is evaluated for all nodes at once; the values are for the nodes 1 to 8 of the cube
NODE_VALUES = [
    ("x+2*y+4*z", [0.0, 1.0, 3.0, 2.0, 4.0, 5.0, 7.0, 6.0]),
    ("1/2*x", [0.0, 0.5, 0.5, 0.0, 0.0, 0.5, 0.5, 0.0]),
    ("x/2+1", [1.0, 1.5, 1.5, 1.0, 1.0, 1.5, 1.5, 1.0]),
    ("a*x+1", [1.0, 3.0, 3.0, 1.0, 1.0, 3.0, 3.0, 1.0]),
    ("If(x>0.5,2,0)", [0.0, 2.0, 2.0, 0.0, 0.0, 2.0, 2.0, 0.0]),
    ("(x>0.5)", [0.0, 1.0, 1.0, 0.0, 0.0, 1.0, 1.0, 0.0]),
    ("100*(1-x*x)", [100.0, 0.0, 0.0, 100.0, 100.0, 0.0, 0.0, 100.0]),
    ("If(x>0.5,a,b)", [3.0, 2.0, 2.0, 3.0, 3.0, 2.0, 2.0, 3.0]),
    ("Max(x,Min(y,z))+Sqrt(z)", [0.0, 1.0, 1.0, 0.0, 1.0, 2.0, 2.0, 2.0]),
    ("Sin(2*Pi*x/10)*100", [0.0, 58.7785252292473, 58.7785252292473, 0.0, 0.0, 58.7785252292473, 58.7785252292473, 0.0]),
    ("3*(x+1)^2", [3.0, 12.0, 12.0, 3.0, 3.0, 12.0, 12.0, 3.0]),
    ("Max(Max(x,0.25),Abs(c)*y)", [0.25, 1.0, 1.5, 1.5, 0.25, 1.0, 1.5, 1.5]),
]


def check(condition, message):
    if not condition:
        raise Exception("TEST FAILED: " + message)


def clean():
    for collection in [pmx.model.initial_conditions, pmx.model.distributions]:
        names = [n for n in collection.get_names() if n.startswith(PREFIX)]
        if names:
            collection.remove(names)
    names = list(pmx.model.parameters.get_names())
    if names:
        pmx.model.parameters.remove(names)


def evaluate(equation):
    pmx.model.parameters.add(RESULT, "=" + equation)
    try:
        return pmx.model.parameters[RESULT].value
    finally:
        pmx.model.parameters.remove([RESULT])


def get_error(equation):
    try:
        value = evaluate(equation)
    except Exception as error:
        return str(error)
    raise Exception("TEST FAILED: the equation '=" + equation + "' must be refused, but its value is " + repr(value))


def get_node_values(equation):
    """The initial temperatures the equation gives the nodes of the cube, as the CalculiX deck writes them."""
    nodes = pmx.create.selection_by_ids('femodel', 'nodes', 'nodes', [1, 2, 3, 4, 5, 6, 7, 8])
    pmx.model.distributions.add_from_equation(DISTRIBUTION, "=" + equation)
    pmx.model.initial_conditions.add_temperature(TEMPERATURE, nodes, 1, distribution_name=DISTRIBUTION)
    folder = tempfile.mkdtemp(prefix=PREFIX)
    try:
        file_name = os.path.join(folder, PREFIX + "deck.inp")
        pmx.export_to_calculix(file_name)
        with open(file_name) as reader:
            lines = [line.strip() for line in reader]
    finally:
        shutil.rmtree(folder, ignore_errors=True)
        pmx.model.initial_conditions.remove([TEMPERATURE])
        pmx.model.distributions.remove([DISTRIBUTION])
    #
    values = {}
    start = lines.index("** Name: " + TEMPERATURE)
    check(lines[start + 1].lower().startswith("*initial conditions"), "no *Initial conditions follow the name")
    for line in lines[start + 2:]:
        if not line or line.startswith("*"):
            break
        items = line.split(",")
        values[int(items[0])] = float(items[1])
    return [values[i] for i in sorted(values)]


def test_values():
    for equation, expected in VALUES:
        value = evaluate(equation)
        check(value == expected, "the value of '=" + equation + "' is " + repr(value) + " and not " + repr(expected))


def test_errors():
    for equation in ERRORS:
        check(len(get_error(equation)) > 0, "the error of '=" + equation + "' has no message")
    for equation, name in MISSING_NAMES:
        message = get_error(equation)
        check(name in message.replace("'=" + equation + "'", ""),
              "the error of '=" + equation + "' does not name '" + name + "': " + message)


def test_node_values():
    for equation, expected in NODE_VALUES:
        values = get_node_values(equation)
        check(values == expected, "the node values of '=" + equation + "' are " + repr(values) + " and not " +
              repr(expected))


def main():
    check(pmx.model.is_open(), "a model must be open")
    clean()
    for name, value in PARAMETERS:
        pmx.model.parameters.add(name, value)
    test_values()
    test_errors()
    test_node_values()
    clean()
    print("TEST PASSED")


main()
