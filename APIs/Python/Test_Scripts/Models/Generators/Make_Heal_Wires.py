#PrePoMax Python Script
# Generates heal_wires.brep through GmshCommon (OCC kernel): a plate 60 x 40 x 10 with a through hole of r 10, its
# section built as submap_plates.brep builds its hole plate - the hole of two half circles each given by its centre,
# whose wire then runs the way the outer wire runs - and extruded, so both caps of the solid carry a hole wire turned
# the wrong way. Test_Model_Meshing_Heal_Wires checks that the import turns them.
#
#  PrePoMax.com -u MM_TON_S_C --script Make_Heal_Wires.py -g No -x Yes -w <work folder>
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


Gmsh.Initialize()
Gmsh.Option.SetNumber("General.Terminal", 0)
Gmsh.Model.Add("m")
corners = [OCC.AddPoint(x, y, 0.0) for x, y in [(0, 0), (60, 0), (60, 40), (0, 40)]]
outer = [OCC.AddLine(corners[i], corners[(i + 1) % 4]) for i in range(4)]
centre = OCC.AddPoint(30.0, 20.0, 0.0)
p1 = OCC.AddPoint(40.0, 20.0, 0.0)
p2 = OCC.AddPoint(20.0, 20.0, 0.0)
hole = [OCC.AddCircleArc(p1, centre, p2, True), OCC.AddCircleArc(p2, centre, p1, True)]
loops = [OCC.AddCurveLoop(Array[Int32](outer)), OCC.AddCurveLoop(Array[Int32](hole))]
surface = OCC.AddPlaneSurface(Array[Int32](loops))
OCC.Remove(dimtags(0, [centre]), False)
OCC.Extrude(dimtags(2, [surface]), 0.0, 0.0, 10.0, None, Array[Int32]([]), Array[Double]([]), False)
OCC.Synchronize()
Gmsh.Write(os.path.join(OUT, "heal_wires.brep"))
Gmsh.FinalizeAll()
print("written heal_wires.brep")
