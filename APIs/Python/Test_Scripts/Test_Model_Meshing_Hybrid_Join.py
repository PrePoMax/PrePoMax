#PrePoMax Python Script
#  PrePoMax.com -u MM_TON_S_C --script Test_Model_Meshing_Hybrid_Join.py -g No -x Yes -w <dir>
#Expected process exit code 0.
# Two child meshes share a three-interval cut. A triangular child must not discard the
# rectangular grid. Removing the temporary faces must leave the parent conforming.
from collections import Counter
import clr
clr.AddReference("GmshCommon")
clr.AddReference("CaeMesh")
from GmshCommon import Gmsh
from CaeMesh import SubmapMapping
from System import Action, Activator, Array, Int32, Object, Tuple
from System.Collections.Generic import Dictionary, HashSet
from System.Reflection import BindingFlags

model = Gmsh.Model
occ = model.OCC
mesh = model.Mesh
Gmsh.Initialize()
try:
    model.Add("mixed_children")
    xy = [(0, 0), (3, 0), (4, 0), (4, 3), (3, 3), (0, 3)]
    p = [occ.AddPoint(float(x), float(y), 0.0) for x, y in xy]
    rim = [occ.AddLine(a, b) for a, b in zip(p, p[1:] + p[:1])]
    cut = occ.AddLine(p[1], p[4])

    def face(edges):
        return occ.AddPlaneSurface(Array[Int32]([occ.AddCurveLoop(Array[Int32](edges))]))

    parent = face(rim)
    grid = face([rim[0], cut, rim[4], rim[5]])
    end = face(rim[1:4] + [-cut])
    occ.Synchronize()
    for edge, count in zip(rim + [cut], [3, 1, 3, 1, 3, 3, 3]):
        mesh.SetTransfiniteCurve(edge, count + 1)
    mesh.SetTransfiniteSurface(grid)
    mesh.SetRecombine(2, grid)
    mesh.SetTransfiniteSurface(end)
    mesh.Generate(2)
    group = clr.GetClrType(SubmapMapping).Assembly.GetType("CaeMesh.GmshPatchRegions")
    regions = Activator.CreateInstance(group, True)
    field = lambda name: group.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)
    field("_parent").SetValue(regions, Int32(parent))
    field("_boundary").SetValue(regions, Array[Int32](rim))
    for child in (grid, end):
        field("_surfaces").GetValue(regions).Add(child)
    field("_cuts").GetValue(regions).Add(Tuple[Int32, Int32](p[1], p[4]), cut)
    held = HashSet[Int32]()
    held.Add(grid)
    assert group.GetMethod("Join").Invoke(regions, Array[Object]([held, Dictionary[Int32, Action]()])) == 1
    assert list(held) == [parent]
    types, tags, nodes = mesh.GetElements(None, None, None, 2, parent)
    assert dict(zip(types, map(len, tags))) == {2: 6, 3: 9}
    directed = Counter()
    for kind, group_nodes in zip(types, nodes):
        width = 3 if kind == 2 else 4
        ids = [node.ToInt64() for node in group_nodes]
        for j in range(0, len(ids), width):
            cell = ids[j:j + width]
            directed.update(zip(cell, cell[1:] + cell[:1]))
    assert max(directed.values()) == 1
    assert sum((b, a) not in directed for a, b in directed) == 14
    assert len({a for a, b in directed}) == 20
finally:
    Gmsh.FinalizeAll()
print("TEST PASSED")

