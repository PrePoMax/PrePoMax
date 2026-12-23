#PrePoMax Python Script
# Writes sweep_notched_block.brep for Test_Model_Meshing_Sweep_Compound.py through GmshCommon (OCC kernel): a block of
# 15 x 10 x 24 with a notch of 4 x 4 x 5 cut into one of its top edges and a cube filling the notch. The solids share the
# three faces they touch. The cube can be swept, the block with the notch cannot.
#
#  PrePoMax.com -u MM_TON_S_C --script Make_Sweep_Notched_Block.py -g No -x Yes -w <work folder>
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
block = box(-7.5, -5.0, -12.0, 15.0, 10.0, 24.0)
cube = box(3.5, 1.0, -2.0, 4.0, 4.0, 5.0)
OCC.Fragment(dimtags(3, [block]), dimtags(3, [cube]), None, None, True, True)
OCC.Synchronize()
Gmsh.Write(os.path.join(OUT, "sweep_notched_block.brep"))
Gmsh.FinalizeAll()
print("written sweep_notched_block.brep")
