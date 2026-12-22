#PrePoMax Python Script
# Writes submap_arc_rows.brep for Test_Model_Meshing_Submap_Arc_Rows.py through GmshCommon (OCC kernel): plane shell
# faces with a quarter circle cut out of a corner, side by side, one part each, 150 mm apart along x.
#
#  PrePoMax.com -u MM_TON_S_C --script Make_Submap_Arc_Rows.py -g No -x Yes -w <work folder>
#  The file goes to the folder in PMX_MODEL_DIR, or to the Models folder above this script when it is not set.
#
#   0  a rectangle of 100 x 50 without the quarter circle of the radius 40 about its lower right corner, which leaves a
#      leg 10 wide above it
#   1  its mirror image
import os
import sys
import clr
clr.AddReference('GmshCommon')
from GmshCommon import Gmsh
from System import Array, Int32

OUT = os.environ.get("PMX_MODEL_DIR") or os.path.dirname(os.path.dirname(os.path.abspath(sys.argv[0])))
OCC = Gmsh.Model.OCC
SPACING = 150.0


def plate(x0, sign):
    centre = OCC.AddPoint(x0 + sign * 50, 0, 0)
    p = [OCC.AddPoint(x0 + sign * x, y, 0) for x, y in [(-50, 0), (10, 0), (50, 40), (50, 50), (-50, 50)]]
    curves = [OCC.AddLine(p[0], p[1]), OCC.AddCircleArc(p[1], centre, p[2], True), OCC.AddLine(p[2], p[3]),
              OCC.AddLine(p[3], p[4]), OCC.AddLine(p[4], p[0])]
    OCC.AddPlaneSurface(Array[Int32]([OCC.AddCurveLoop(Array[Int32](curves))]))


Gmsh.Initialize()
Gmsh.Option.SetNumber("General.Terminal", 0)
Gmsh.Model.Add("m")
plate(50.0, 1)
plate(50.0 + SPACING, -1)
OCC.Synchronize()
Gmsh.Write(os.path.join(OUT, "submap_arc_rows.brep"))
Gmsh.FinalizeAll()
print("written submap_arc_rows.brep")
