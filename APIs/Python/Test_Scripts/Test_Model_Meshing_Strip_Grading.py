#PrePoMax Python Script
#  PrePoMax.com -u MM_TON_S_C --script Test_Model_Meshing_Strip_Grading.py -g No -x Yes -w <dir>
#Expected process exit code 0.
# Check the distribution common to both sides of a mapped strip, including its parity.
import clr
clr.AddReference("CaeMesh")
from CaeMesh import GmshAPI
from System import Array, Double, Int32, Object
from System.Reflection import BindingFlags

grade = clr.GetClrType(GmshAPI).GetMethod("GradeStrip", BindingFlags.Static | BindingFlags.NonPublic)


def steps(span, count, left, right):
    args = Array[Object]([Double(span), Int32(count), Double(left), Double(right)])
    stations = [0.0] + list(grade.Invoke(None, args)) + [1.0]
    sizes = [span * (b - a) for a, b in zip(stations, stations[1:])]
    assert len(sizes) >= count and (len(sizes) - count) % 2 == 0
    assert min(sizes) > 0 and max(sizes) <= span / count * (1 + 1E-9)
    assert sizes[0] <= left * (1 + 1E-9) and sizes[-1] <= right * (1 + 1E-9)
    assert max(max(a / b, b / a) for a, b in zip(sizes, sizes[1:])) <= 1.4500001
    return sizes


for scale in (0.001, 1, 150):
    for count in (24, 81, 162):
        span = count * scale
        for start, end in ((1, 1), (0.06, 1), (0.03, 0.05), (0.025, 0.025)):
            a = steps(span, count, scale * start, scale * end)
            b = steps(span, count, scale * end, scale * start)
            assert len(a) == len(b)
            assert all(abs(u - v) < 1E-10 * scale for u, v in zip(a, reversed(b)))
            if start == end == 1:
                assert len(a) == count
print("TEST PASSED")

