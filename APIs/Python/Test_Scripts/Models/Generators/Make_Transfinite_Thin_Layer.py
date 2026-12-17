#PrePoMax Python Script
# Writes transfinite_thin_layer.brep for Test_Model_Meshing_Transfinite_Thin_Layer.py through GmshCommon (OCC kernel):
# three plates of 40 x 20 stacked along z, 4, 0.8 and 4 thick. The solids share the faces they touch.
#
#  PrePoMax.com -u MM_TON_S_C --script Make_Transfinite_Thin_Layer.py -g No -x Yes -w <work folder>
#  The file goes to the folder in PMX_MODEL_DIR, or to the Models folder above this script when it is not set.
import os
import sys
import clr
clr.AddReference('GmshCommon')
from GmshCommon import Gmsh
from System import Array, Int32, Double, Tuple

OUT = os.environ.get("PMX_MODEL_DIR") or os.path.dirname(os.path.dirname(os.path.abspath(sys.argv[0])))
OCC = Gmsh.Model.OCC


def dimtags(dim, tags):
    return Array[Tuple[Int32, Int32]]([Tuple[Int32, Int32](dim, t) for t in tags])


def box(x, y, z, dx, dy, dz):
    corners = [OCC.AddPoint(x + px, y + py, z) for px, py in [(0, 0), (dx, 0), (dx, dy), (0, dy)]]
    lines = [OCC.AddLine(corners[k], corners[(k + 1) % 4]) for k in range(4)]
    base = OCC.AddPlaneSurface(Array[Int32]([OCC.AddCurveLoop(Array[Int32](lines))]))
    extruded = OCC.Extrude(dimtags(2, [base]), 0.0, 0.0, dz, None, Array[Int32]([]), Array[Double]([]), False)
    return [t.Item2 for t in extruded if t.Item1 == 3][0]


Gmsh.Initialize()
Gmsh.Option.SetNumber("General.Terminal", 0)
Gmsh.Model.Add("m")
bottom = box(0.0, 0.0, 0.0, 40.0, 20.0, 4.0)
middle = box(0.0, 0.0, 4.0, 40.0, 20.0, 0.8)
top = box(0.0, 0.0, 4.8, 40.0, 20.0, 4.0)
OCC.Fragment(dimtags(3, [bottom]), dimtags(3, [middle, top]), None, None, True, True)
OCC.Synchronize()
Gmsh.Write(os.path.join(OUT, "transfinite_thin_layer.brep"))
Gmsh.FinalizeAll()
print("written transfinite_thin_layer.brep")
