#PrePoMax Python Script
# Two coplanar shell faces sharing an edge. A short trim meets its lower end on one face.
# PrePoMax.com -u MM_TON_S_C --script Make_Short_Trim.py -g No -x Yes -w <dir>
import os
import sys
import clr
clr.AddReference('GmshCommon')
from GmshCommon import Gmsh
from System import Array, Int32

out = os.environ.get("PMX_MODEL_DIR") or os.path.dirname(os.path.dirname(os.path.abspath(sys.argv[0])))
occ = Gmsh.Model.OCC
Gmsh.Initialize()
try:
    Gmsh.Model.Add("short_trim")
    xy = [(0, 0), (0, 6), (-4, 6), (-4, 0), (.001, 0), (8, 0), (8, 4), (6, 6)]
    points = [occ.AddPoint(float(x), float(y), 0.0) for x, y in xy]
    shared = occ.AddLine(points[0], points[1])
    for edge, loop in [(shared, [1, 2, 3, 0]), (-shared, [0, 4, 5, 6, 7, 1])]:
        lines = [edge] + [occ.AddLine(points[i], points[j]) for i, j in zip(loop, loop[1:])]
        occ.AddPlaneSurface(Array[Int32]([occ.AddCurveLoop(Array[Int32](lines))]))
    occ.Synchronize()
    Gmsh.Write(os.path.join(out, "short_trim.brep"))
finally:
    Gmsh.FinalizeAll()
print("TEST PASSED")

