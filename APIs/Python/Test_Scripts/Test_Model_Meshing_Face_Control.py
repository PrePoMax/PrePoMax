#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks the face meshing item: a surface set Transfinite is meshed by a structured grid and one set Free without any,
#whatever the mesher item of its part asks, and a surface that cannot be meshed as asked refuses the meshing with the
#surface and the reason.
#
#  - the models are written by gmsh as BREP files into a temporary folder: a block with a swept cube cut into one of its
#    top edges, a rectangle, an L-shaped face, a box and two boxes that share a face;
#  - the block is meshed at the maximum size 2 with the size 0.5 on its top face and one end. Its other four-sided faces
#    take the size from each other through their structured grids; set Free they hold about as many nodes as by Netgen;
#  - the rectangle and the box are set Free and Transfinite against the setting of gmsh, Netgen, QuadWild and the
#    tetrahedral gmsh item, the L-shaped face Free against the submapping, and the face two boxes share on either one;
#  - three boxes swept one on top of the other are set Free and Transfinite on the source, the faces between them and the
#    end, which hold the same mesh whichever of them is selected, and so is a ring of four cells swept around its axis,
#    where every face between two cells is a source and a target;
#  - the four triangle patterns lay the diagonals they name, the same by gmsh and by Netgen: on a rectangle started at
#    each of its corners and turned over, a quarter of a cylinder, a polar triangle and all the faces of a box;
#  - surfaces combined to pyramids hold a pyramid on every quadrilateral of their grid and the others only triangles,
#    with nothing inverted: on a box by gmsh and by Netgen in both orders, on both sides of the face two boxes meshed
#    by Netgen share and on a cell the sweep leaves to tetrahedra; a shell and a solid with a structured mesh refuse them;
#  - the transfinite mesh of a box under a box that is no block holds hexahedra in the first and tetrahedra in the other,
#    with a pyramid on every quadrilateral they share when it recombines, and is refused on the other alone;
#  - a surface set to triangles holds no quadrilateral on a quad-dominated Netgen shell, transfinite or free, and is
#    refused by a recombined gmsh shell, by QuadWild and on a box of hexahedra;
#  - the faces that cannot be meshed as asked are refused and the mesh there was is kept;
#  - the item reads back and is replaced; Test_Journal_Mesh_Setup checks its journal.
#
#  PrePoMax.com -u MM_TON_S_C --script Test_Model_Meshing_Face_Control.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

import math
import os
import shutil
import tempfile
import clr
clr.AddReference('GmshCommon')
from GmshCommon import Gmsh
from System import Array, Int32, Double, Tuple

OCC = Gmsh.Model.OCC
TOP = (1, 5.0)
END = (2, 12.0)
FAR_FACES = {"bottom": (1, -5.0), "other end": (2, -12.0), "side away from the cube": (0, -7.5)}


def check(condition, message):
    if not condition:
        raise Exception("TEST FAILED: " + message)


# Models
def dimtags(dim, tags):
    return Array[Tuple[Int32, Int32]]([Tuple[Int32, Int32](dim, t) for t in tags])


def face(points):
    ids = [OCC.AddPoint(x, y, z) for x, y, z in points]
    lines = [OCC.AddLine(ids[k], ids[(k + 1) % len(ids)]) for k in range(len(ids))]
    return OCC.AddPlaneSurface(Array[Int32]([OCC.AddCurveLoop(Array[Int32](lines))]))


def box(x, y, z, dx, dy, dz):
    base = face([(x, y, z), (x + dx, y, z), (x + dx, y + dy, z), (x, y + dy, z)])
    extruded = OCC.Extrude(dimtags(2, [base]), 0.0, 0.0, dz, None, Array[Int32]([]), Array[Double]([]), False)
    return [t.Item2 for t in extruded if t.Item1 == 3][0]


def block():
    OCC.Fragment(dimtags(3, [box(-7.5, -5.0, -12.0, 15.0, 10.0, 24.0)]), dimtags(3, [box(3.5, 1.0, -2.0, 4.0, 4.0, 5.0)]),
                 None, None, True, True)


def boxes():
    OCC.Fragment(dimtags(3, [box(0, 0, 0, 10, 8, 6)]), dimtags(3, [box(0, 0, 6, 10, 8, 6)]), None, None, True, True)


def mixed():
    """A box under one that two crossing bores keep from being swept."""
    pieces, _ = OCC.Fragment(dimtags(3, [box(0, 0, 6, 10, 8, 10)]),
                             dimtags(3, [box(0, 3, 8, 10, 2, 2), box(4, 0, 12, 2, 8, 2)]), None, None, True, True)
    # The bores are the pieces with a centre of their own; the rest is the bored box
    volumes = [t.Item2 for t in pieces if t.Item1 == 3]
    masses = [OCC.GetMass(3, volume, 0.0) for volume in volumes]
    bored = volumes[masses.index(max(masses))]
    OCC.Remove(dimtags(3, [volume for volume in volumes if volume != bored]), True)
    OCC.Fragment(dimtags(3, [box(0, 0, 0, 10, 8, 6)]), dimtags(3, [bored]), None, None, True, True)


def bored():
    """Two boxes that two crossing bores each keep from being swept, which PrePoMax meshes by Netgen."""
    pieces, _ = OCC.Fragment(dimtags(3, [box(0, 0, 6, 10, 8, 10), box(0, 0, -4, 10, 8, 10)]),
                             dimtags(3, [box(0, 3, 8, 10, 2, 2), box(4, 0, 12, 2, 8, 2),
                                         box(0, 3, 2, 10, 2, 2), box(4, 0, -2, 2, 8, 2)]), None, None, True, True)
    volumes = sorted(set(t.Item2 for t in pieces if t.Item1 == 3), key=lambda volume: OCC.GetMass(3, volume, 0.0))
    OCC.Remove(dimtags(3, volumes[:-2]), True)


def stack():
    OCC.Fragment(dimtags(3, [box(0, 0, 0, 10, 8, 6)]), dimtags(3, [box(0, 0, 6, 10, 8, 6), box(0, 0, 12, 10, 8, 6)]),
                 None, None, True, True)


def ring():
    """Four quarters of a ring around z with a rectangular section of 10 x 8."""
    section = face([(10, 0, 0), (20, 0, 0), (20, 0, 8), (10, 0, 8)])
    quarters = []
    for i in range(4):
        turned = OCC.Revolve(dimtags(2, [section]), 0.0, 0.0, 0.0, 0.0, 0.0, 1.0, math.pi / 2, None, Array[Int32]([]),
                             Array[Double]([]), False)
        quarters.append([t.Item2 for t in turned if t.Item1 == 3][0])
        section = turned[0].Item2
    OCC.Fragment(dimtags(3, quarters[:1]), dimtags(3, quarters[1:]), None, None, True, True)


def quarter_cylinder():
    ids = [OCC.AddPoint(*point) for point in [(6, 0, 0), (6, 0, 8)]]
    OCC.Revolve(dimtags(1, [OCC.AddLine(*ids)]), 0.0, 0.0, 0.0, 0.0, 0.0, 1.0, math.pi / 2, None, Array[Int32]([]),
                Array[Double]([]), False)


CORNERS = [(0, 0, 0), (8, 0, 0), (8, 4, 0), (0, 4, 0)]
TRIANGLE = [(0, 0, 0), (8, 0, 0), (4, 7, 0)]
MODELS = {
    "block": block,
    "turned_1": lambda: face(CORNERS[1:] + CORNERS[:1]),
    "turned_2": lambda: face(CORNERS[2:] + CORNERS[:2]),
    "turned_3": lambda: face(CORNERS[3:] + CORNERS[:3]),
    "reversed": lambda: face(CORNERS[::-1]),
    "cylinder": quarter_cylinder,
    "triangle": lambda: face(TRIANGLE),
    "triangle_reversed": lambda: face(TRIANGLE[::-1]),
    "stack": stack,
    "ring": ring,
    "boxes": boxes,
    "mixed": mixed,
    "bored": bored,
    "box": lambda: box(0, 0, 0, 10, 8, 6),
    "rectangle": lambda: face([(0, 0, 0), (8, 0, 0), (8, 4, 0), (0, 4, 0)]),
    "ell": lambda: face([(0, 0, 0), (12, 0, 0), (12, 5, 0), (5, 5, 0), (5, 12, 0), (0, 12, 0)]),
}


def open_model(folder, name):
    path = os.path.join(folder, name + ".brep")
    if not os.path.exists(path):
        Gmsh.Initialize()
        Gmsh.Option.SetNumber("General.Terminal", 0)
        Gmsh.Model.Add("m")
        MODELS[name]()
        OCC.Synchronize()
        Gmsh.Write(path)
        Gmsh.FinalizeAll()
    if not pmx.model.is_open() or str(pmx.model.properties.model_space) in ("Undefined", "None"):
        pmx.model.properties.model_space = "ThreeD"
        pmx.model.properties.unit_system = "MM_TON_S_C"
    for collection in [pmx.model.mesh.setup_items, pmx.model.parts, pmx.model.geometry.parts]:
        names = list(collection.get_names())
        if len(names) > 0: collection.remove(names)
    pmx.import_file(path)


# Selections
def parts():
    return pmx.model.geometry.parts


def get_compound():
    names = list(parts().get_names())
    compounds = [name for name in names if parts()[name].get_face_data().count == 0]
    if len(compounds) == 0:
        parts().add_compound(names)
        compounds = [name for name in parts().get_names() if name not in names]
    return parts()[compounds[0]]


def get_cells(compound):
    return [part for part in parts() if part.name != compound.name]


def get_face_id(cell, plane):
    axis, value = plane
    faces = cell.get_face_data()
    for i in range(faces.count):
        if abs(abs(faces.normals[i][axis]) - 1) < 1e-6 and abs(faces.centroids[i][axis] - value) < 1e-6:
            return int(faces.ids[i])
    raise Exception("TEST FAILED: the face of %s at %s = %g was not found" % (cell.name, "xyz"[axis], value))


def has_face(cell, plane):
    try:
        get_face_id(cell, plane)
    except Exception:
        return False
    return True


def select_faces(cell, planes):
    return pmx.create.selection_by_ids('geometry', 'geometry', 'surfaces',
                                       {cell.id: [get_face_id(cell, plane) for plane in planes]})


def select_parts(selected):
    return pmx.create.selection_by_ids('geometry', 'geometry', 'parts', [part.id for part in selected])


# Meshing
def items():
    return pmx.model.mesh.setup_items


def generate(part):
    return pmx.model.mesh.generate([part.name])[part.name]


def generate_ok(part, what):
    reason = generate(part)
    check(reason == "", what + " was refused: " + reason)


def generate_refused(part, words, what):
    """The mesh there was is kept, and the reason holds the words."""
    before = [(p.name, len(list(p.get_node_ids()))) for p in pmx.model.parts]
    try:
        reason = generate(part)
    except Exception as ex:
        reason = str(ex)
    check(reason != "", what + " was not refused")
    for word in words:
        check(word.lower() in reason.lower(), what + " was refused without '" + word + "': " + reason)
    check(before == [(p.name, len(list(p.get_node_ids()))) for p in pmx.model.parts], what + " changed the mesh")
    print("refused, " + what + ": " + " ".join(reason.split()))


def count_nodes(part_name, plane):
    axis, value = plane
    return sum(1 for c in pmx.model.parts[part_name].get_node_coordinates() if abs(c[axis] - value) < 1e-6)


def is_grid(part_name, plane):
    """Whether the nodes on the plane are all the crossings of lines along the two axes."""
    axis, value = plane
    nodes = [c for c in pmx.model.parts[part_name].get_node_coordinates() if abs(c[axis] - value) < 1e-6]
    count = 1
    for i in range(3):
        if i == axis: continue
        # The smoothing of QuadWild leaves the lines straight within 1e-4
        values = sorted(float(c[i]) for c in nodes)
        count *= 1 + sum(1 for k in range(1, len(values)) if values[k] - values[k - 1] > 1e-2)
    return len(nodes) > 0 and count == len(nodes)


def elements_of(part):
    data = pmx.model.elements.get_data()
    offsets = [int(i) for i in data.offsets]
    connectivity = [int(i) for i in data.connectivity]
    node_counts = [int(n) for n in data.node_counts]
    index = dict((int(element_id), i) for i, element_id in enumerate(data.ids))
    elements = []
    for element_id in part.get_element_ids():
        i = index[int(element_id)]
        elements.append(connectivity[offsets[i]:offsets[i] + node_counts[i]])
    return elements


def get_diagonals(part_name):
    """The slope, +1 or -1, of the diagonal of every cell of the grid by its column and row."""
    part = pmx.model.parts[part_name]
    xyz = dict(zip([int(i) for i in part.get_node_ids()], [list(c) for c in part.get_node_coordinates()]))
    xs = sorted(set(round(float(c[0]), 4) for c in xyz.values()))
    ys = sorted(set(round(float(c[1]), 4) for c in xyz.values()))
    slopes = {}
    for ids in elements_of(part):
        check(len(ids) == 3, "the patterns are meshed by triangles")
        for k in range(3):
            a, b = xyz[ids[k]], xyz[ids[(k + 1) % 3]]
            dx, dy = b[0] - a[0], b[1] - a[1]
            if abs(dx) < 1e-6 or abs(dy) < 1e-6: continue
            cell = (xs.index(round(float(min(a[0], b[0])), 4)), ys.index(round(float(min(a[1], b[1])), 4)))
            slopes[cell] = 1 if dx * dy > 0 else -1
    return slopes, len(xs) - 1, len(ys) - 1


def test_block(folder):
    open_model(folder, "block")
    compound = get_compound()
    cells = get_cells(compound)
    big = [cell for cell in cells if cell.get_face_data().count == 10][0]
    cube = [cell for cell in cells if cell.get_face_data().count == 6][0]
    items().add_meshing_parameters("Size", select_parts([compound]), relative_size=False, max_size=2.0, min_size=0.1,
                                   second_order=False)
    items().add_local_mesh_size("Local", select_faces(big, [TOP, END]), element_size=0.5)
    items().add_netgen_mesh("Mesher", select_parts(cells))
    generate_ok(compound, "the Netgen mesh of the block")
    netgen = dict((name, count_nodes(big.name, plane)) for name, plane in FAR_FACES.items())
    items().remove(["Mesher"])
    items().add_sweep_mesh("Mesher", select_faces(cube, [TOP]))
    items().add_face_meshing("Faces", select_faces(big, list(FAR_FACES.values())), mesh_type="Free")
    generate_ok(compound, "the swept block with free faces")
    free = dict((name, count_nodes(big.name, plane)) for name, plane in FAR_FACES.items())
    items().replace_face_meshing("Faces", mesh_type="Transfinite")
    generate_ok(compound, "the swept block with transfinite faces")
    grid = dict((name, count_nodes(big.name, plane)) for name, plane in FAR_FACES.items())
    for name in FAR_FACES:
        print("block, %s: Netgen %d, free %d, transfinite %d nodes" % (name, netgen[name], free[name], grid[name]))
        check(free[name] <= 1.5 * netgen[name], "the free %s must be as coarse as by Netgen" % name)
        check(grid[name] >= 2 * free[name], "the transfinite %s must carry the size across" % name)
        check(is_grid(big.name, FAR_FACES[name]), "the transfinite %s is no grid" % name)
    # Numbers of elements that differ on opposite sides: the bottom is refused, and free it takes them
    items().replace_face_meshing("Faces", selection=select_faces(big, [FAR_FACES["bottom"]]))
    edges = big.get_edge_data()
    for name, z, count in [("Pin_1", -12.0, 8), ("Pin_2", 12.0, 13)]:
        ids = [int(edges.ids[i]) for i in range(edges.count)
               if abs(edges.centroids[i][1] + 5) < 1e-6 and abs(edges.centroids[i][2] - z) < 1e-6]
        check(len(ids) == 1, "the edge of the bottom at z = %g was not found" % z)
        items().add_local_mesh_size(name, pmx.create.selection_by_ids('geometry', 'geometry', 'edges', {big.id: ids}),
                                    number_of_elements=count)
    generate_refused(compound, ["surface", "transfinite", big.name, "opposite sides"], "a bottom with unequal sides")
    items().replace_face_meshing("Faces", mesh_type="Free")
    generate_ok(compound, "the free bottom with unequal sides")
    items().remove(["Pin_1", "Pin_2"])
    # A source is structured or free as asked
    items().replace_face_meshing("Faces", selection=select_faces(cube, [TOP]), mesh_type="Transfinite")
    generate_ok(compound, "the swept block with a transfinite source")
    check(is_grid(cube.name, TOP), "the transfinite source is no grid")
    items().replace_face_meshing("Faces", mesh_type="Free")
    generate_ok(compound, "the swept block with a free source")
    # Walls and the target
    items().replace_face_meshing("Faces", selection=select_faces(cube, [(0, 7.5)]), mesh_type="Transfinite")
    generate_ok(compound, "the swept block with a transfinite side")
    items().replace_face_meshing("Faces", mesh_type="Free")
    generate_refused(compound, ["surface", "free", cube.name, "side of"], "a free side of a swept cell")
    for mesh_type in ["Free", "Transfinite"]:
        for cell in cells:
            items().replace_face_meshing("Faces", selection=select_faces(cell, [(1, 1.0)]), mesh_type=mesh_type)
            generate_ok(compound, "a %s target selected on %s" % (mesh_type, cell.name))
    # A face with six corners
    items().replace_face_meshing("Faces", selection=select_faces(big, [TOP]), mesh_type="Transfinite")
    generate_refused(compound, ["surface", big.name, "corner"], "a transfinite face with the cut of the cube")


def test_rectangle(folder):
    open_model(folder, "rectangle")
    shell = parts().first()
    plane = (2, 0.0)
    items().add_meshing_parameters("Size", select_parts([shell]), relative_size=False, max_size=1.0, min_size=0.1,
                                   second_order=False)
    items().add_face_meshing("Face", select_faces(shell, [plane]), mesh_type="Free")
    meshers = {
        "gmsh": lambda on: items().add_shell_gmsh("Mesher", select_parts([shell]), algorithm_recombine="None",
                                                  transfinite_four_sided=on, transfinite_submapped=False),
        "Netgen": lambda on: items().add_netgen_mesh("Mesher", select_parts([shell]), quad_dominated=False,
                                                     transfinite_four_sided=on),
        "QuadWild": lambda on: items().add_shell_quad_wild("Mesher", select_parts([shell]), transfinite_four_sided=on)}
    for name, add in meshers.items():
        for on in [True, False]:
            add(on)
            items().replace_face_meshing("Face", mesh_type="Free")
            generate_ok(shell, "the free rectangle by " + name)
            free = is_grid(shell.name, plane)
            items().replace_face_meshing("Face", mesh_type="Transfinite")
            generate_ok(shell, "the transfinite rectangle by " + name)
            grid = is_grid(shell.name, plane)
            print("rectangle, %s with its setting %s: free a grid %s, transfinite a grid %s" % (name, on, free, grid))
            check(grid, "the transfinite rectangle by " + name + " is no grid")
            # QuadWild may lay the plain grid on a free rectangle as well
            if name != "QuadWild": check(not free, "the free rectangle by " + name + " is a grid")
            items().remove(["Mesher"])
    # Patterns
    items().add_shell_gmsh("Mesher", select_parts([shell]), algorithm_recombine="None", transfinite_submapped=False)
    patterns = {}
    for pattern in ["AlternateLeft", "AlternateRight", "Left", "Right"]:
        items().replace_face_meshing("Face", mesh_type="Transfinite", triangle_pattern=pattern)
        generate_ok(shell, "the pattern " + pattern)
        slopes, columns, rows = get_diagonals(shell.name)
        check(len(slopes) == columns * rows, "the pattern " + pattern + " has no diagonal in every cell")
        patterns[pattern] = slopes
        print("pattern %s, first row: %s" % (pattern, [slopes[(i, 0)] for i in range(columns)]))
    for pattern in ["Left", "Right"]:
        check(len(set(patterns[pattern].values())) == 1, pattern + " must turn every diagonal one way")
    for cell in patterns["Left"]:
        check(patterns["Left"][cell] == -patterns["Right"][cell], "Left and Right must be opposite")
        check(patterns["AlternateLeft"][cell] == -patterns["AlternateRight"][cell], "the alternating ones must be opposite")
    check(len(set(patterns["AlternateLeft"].values())) == 2, "the diagonals must alternate")
    items().remove(["Mesher"])
    items().add_netgen_mesh("Mesher", select_parts([shell]), quad_dominated=False)
    generate_ok(shell, "a triangle pattern by Netgen")
    items().replace_netgen_mesh("Mesher", quad_dominated=True)
    generate_ok(shell, "a triangle pattern on the quadrilaterals of Netgen")


def get_surface_edges(part_name):
    """The nodes and the edges of the triangles of a shell, or of the triangles that bound a solid."""
    part = pmx.model.parts[part_name]
    xyz = dict(zip([int(i) for i in part.get_node_ids()], [[float(x) for x in c] for c in part.get_node_coordinates()]))
    count = {}
    for ids in elements_of(part):
        triangles = [ids] if len(ids) == 3 else [[ids[k] for k in range(4) if k != skip] for skip in range(4)]
        for triangle in triangles:
            key = tuple(sorted(triangle))
            count[key] = count.get(key, 0) + 1
    edges = set()
    for key, number in count.items():
        if number == 1: edges.update([key[:2], key[1:], (key[0], key[2])])
    used = set(i for edge in edges for i in edge)
    return dict((i, xyz[i]) for i in used), edges


def check_same_diagonals(first, second, what):
    nodes, edges = first
    others, other_edges = second
    check(len(nodes) == len(others), "%s: %d and %d nodes" % (what, len(nodes), len(others)))
    other_id = {}
    for i, a in nodes.items():
        other_id[i] = min(others, key=lambda j: sum((a[k] - others[j][k]) ** 2 for k in range(3)))
    check(len(set(other_id.values())) == len(nodes), what + ": the grids have other nodes")
    mapped = set(tuple(sorted((other_id[a], other_id[b]))) for a, b in edges)
    different = len(mapped - other_edges)
    print("%s: %d edges, %d differ" % (what, len(edges), different))
    return different


def test_patterns(folder):
    failed = []
    for model in ["rectangle", "turned_1", "turned_2", "turned_3", "reversed", "cylinder", "triangle",
                  "triangle_reversed", "box"]:
        open_model(folder, model)
        part = parts().first()
        polar = "Polar" if model.startswith("triangle") else "No"
        faces = [int(i) for i in part.get_face_data().ids]
        edges = [int(i) for i in part.get_edge_data().ids]
        items().add_meshing_parameters("Size", select_parts([part]), relative_size=False, max_size=20.0, min_size=0.1,
                                       second_order=False)
        items().add_face_meshing("Face", pmx.create.selection_by_ids('geometry', 'geometry', 'surfaces', {part.id: faces}))
        for number in [4, 5]:
            items().add_local_mesh_size("Edges", pmx.create.selection_by_ids('geometry', 'geometry', 'edges',
                                                                            {part.id: edges}), number_of_elements=number)
            meshes = {}
            for mesher in ["gmsh", "Netgen"]:
                if mesher == "Netgen":
                    items().add_netgen_mesh("Mesher", select_parts([part]), quad_dominated=False,
                                            transfinite_three_sided=polar, transfinite_four_sided=True)
                elif model == "box":
                    items().add_tetrahedral_gmsh("Mesher", select_parts([part]), transfinite_four_sided=True)
                else:
                    items().add_shell_gmsh("Mesher", select_parts([part]), algorithm_recombine="None",
                                           transfinite_three_sided=polar, transfinite_submapped=False)
                for pattern in ["AlternateLeft", "AlternateRight", "Left", "Right"]:
                    items().replace_face_meshing("Face", triangle_pattern=pattern)
                    generate_ok(part, "%s of %s by %s" % (pattern, model, mesher))
                    meshes[mesher, pattern] = get_surface_edges(part.name)
                items().remove(["Mesher"])
            for pattern in ["AlternateLeft", "AlternateRight", "Left", "Right"]:
                what = "%s, %d elements a side, %s" % (model, number, pattern)
                if check_same_diagonals(meshes["gmsh", pattern], meshes["Netgen", pattern], what) > 0: failed.append(what)
            check(check_same_diagonals(meshes["Netgen", "Left"], meshes["Netgen", "Right"], model + ", Left and Right") > 0,
                  "Left and Right of Netgen are the same on " + model)
            items().remove(["Edges"])
    check(failed == [], "gmsh and Netgen lay other diagonals on " + "; ".join(failed))
    # The three blocks of a mapped triangle take no pattern
    open_model(folder, "triangle")
    part = parts().first()
    items().add_meshing_parameters("Size", select_parts([part]), relative_size=False, max_size=1.5, min_size=0.1,
                                   second_order=False)
    items().add_face_meshing("Face", select_faces(part, [(2, 0.0)]), triangle_pattern="Left")
    items().add_netgen_mesh("Mesher", select_parts([part]), quad_dominated=False, transfinite_three_sided="Mapped")
    generate_refused(part, [part.name, "blocks", "pattern"], "a pattern on a mapped triangle by Netgen")
    items().remove(["Mesher"])
    items().add_shell_gmsh("Mesher", select_parts([part]), algorithm_recombine="None", transfinite_three_sided="Mapped",
                           transfinite_submapped=False)
    generate_refused(part, [part.name, "blocks", "pattern"], "a pattern on a mapped triangle by gmsh")


def test_ell(folder):
    open_model(folder, "ell")
    shell = parts().first()
    items().add_meshing_parameters("Size", select_parts([shell]), relative_size=False, max_size=1.0, min_size=0.1,
                                   second_order=False)
    items().add_shell_gmsh("Mesher", select_parts([shell]), algorithm_recombine="None", transfinite_submapped=True)

    def on_lattice():
        return all(abs(float(v) - round(float(v))) < 1e-4
                   for c in pmx.model.parts[shell.name].get_node_coordinates() for v in list(c)[:2])

    generate_ok(shell, "the submapped L")
    check(on_lattice(), "the L is not submapped without the item")
    items().add_face_meshing("Face", select_faces(shell, [(2, 0.0)]), mesh_type="Free")
    generate_ok(shell, "the free L")
    check(not on_lattice(), "the free L is still submapped")
    items().replace_face_meshing("Face", mesh_type="Transfinite")
    generate_refused(shell, ["transfinite", shell.name, "corner"], "a transfinite L")


def test_solids(folder):
    open_model(folder, "box")
    solid = parts().first()
    bottom, side = (2, 0.0), (0, 0.0)
    items().add_meshing_parameters("Size", select_parts([solid]), relative_size=False, max_size=1.5, min_size=0.1,
                                   second_order=False)
    items().add_face_meshing("Face", select_faces(solid, [bottom]), mesh_type="Transfinite")
    meshers = {
        "Netgen": lambda on: items().add_netgen_mesh("Mesher", select_parts([solid]), transfinite_four_sided=on),
        "tetrahedral gmsh": lambda on: items().add_tetrahedral_gmsh("Mesher", select_parts([solid]),
                                                                    transfinite_four_sided=on)}
    for name, add in meshers.items():
        add(False)
        items().replace_face_meshing("Face", mesh_type="Transfinite")
        generate_ok(solid, "one transfinite face by " + name)
        check(is_grid(solid.name, bottom), "the transfinite face by " + name + " is no grid")
        check(not is_grid(solid.name, side), "the face beside it by " + name + " is a grid")
        items().remove(["Mesher"])
        add(True)
        items().replace_face_meshing("Face", mesh_type="Free")
        generate_ok(solid, "one free face by " + name)
        check(not is_grid(solid.name, bottom), "the free face by " + name + " is a grid")
        check(is_grid(solid.name, side), "the face beside it by " + name + " is no grid")
        items().remove(["Mesher"])
    items().add_transfinite_mesh("Mesher", select_parts([solid]))
    generate_refused(solid, ["free", solid.name, "transfinite volume"], "a free face of a hexahedral solid")
    items().replace_face_meshing("Face", mesh_type="Transfinite")
    generate_ok(solid, "a transfinite face of a hexahedral solid")
    # The shared face
    open_model(folder, "boxes")
    compound = get_compound()
    cells = get_cells(compound)
    shared = (2, 6.0)
    items().add_meshing_parameters("Size", select_parts([compound]), relative_size=False, max_size=1.5, min_size=0.1,
                                   second_order=False)
    for mesher in ["Netgen", "gmsh"]:
        if mesher == "Netgen": items().add_netgen_mesh("Mesher", select_parts(cells), transfinite_four_sided=True)
        else: items().add_tetrahedral_gmsh("Mesher", select_parts(cells), transfinite_four_sided=True)
        counts = []
        for cell in cells:
            items().add_face_meshing("Face", select_faces(cell, [shared]), mesh_type="Free")
            generate_ok(compound, "the free shared face by " + mesher)
            check(not is_grid(cell.name, shared), "the shared face by " + mesher + " is a grid")
            counts.append(count_nodes(cell.name, shared))
            items().remove(["Face"])
        check(counts[0] == counts[1], "the shared face must not depend on the cell it is selected on: " + str(counts))
        items().remove(["Mesher"])
    # Two items that disagree
    items().add_netgen_mesh("Mesher", select_parts(cells))
    items().add_face_meshing("Face_A", select_faces(cells[0], [shared]), mesh_type="Free")
    items().add_face_meshing("Face_B", select_faces(cells[1], [shared]), mesh_type="Transfinite")
    generate_refused(compound, ["Face_A", "Face_B"], "two items that ask for different meshes")


def get_plane_nodes(part_name, plane):
    axis, value = plane
    return sorted(tuple(round(float(c[i]), 4) for i in range(3) if i != axis)
                  for c in pmx.model.parts[part_name].get_node_coordinates() if abs(c[axis] - value) < 1e-6)


def check_line(compound, faces, what):
    """Every face of the line gives all of them the same mesh, free or a grid as asked."""
    for mesh_type in ["Free", "Transfinite"]:
        meshes = []
        for cell, plane in faces:
            items().add_face_meshing("Face", select_faces(cell, [plane]), mesh_type=mesh_type)
            generate_ok(compound, "%s set %s on %s" % (what, mesh_type, cell.name))
            for other, other_plane in faces:
                check(is_grid(other.name, other_plane) == (mesh_type == "Transfinite"),
                      "%s set %s on %s: the mesh of the face at %s is wrong" % (what, mesh_type, cell.name, other_plane))
            meshes.append([get_plane_nodes(other.name, other_plane) for other, other_plane in faces])
            items().remove(["Face"])
        print("%s, %s: %s nodes" % (what, mesh_type, [len(nodes) for nodes in meshes[0]]))
        check(all(mesh == meshes[0] for mesh in meshes), what + " depends on the face that is set " + mesh_type)


def test_sweep_line(folder):
    open_model(folder, "stack")
    compound = get_compound()
    cells = sorted(get_cells(compound), key=lambda cell: min(c[2] for c in cell.get_face_data().centroids))
    items().add_meshing_parameters("Size", select_parts([compound]), relative_size=False, max_size=1.5, min_size=0.1,
                                   second_order=False)
    for element_type in ["source at the top", "source at the bottom"]:
        source = (cells[2], (2, 18.0)) if element_type == "source at the top" else (cells[0], (2, 0.0))
        # The cleanup of a quad-dominant free mesh makes a grid of a square, so the free faces are told by one without it
        items().add_sweep_mesh("Mesher", select_faces(source[0], [source[1]]), transfinite_four_sided=False,
                               algorithm_recombine="Blossom")
        check_line(compound, [(cells[0], (2, 0.0)), (cells[0], (2, 6.0)), (cells[1], (2, 6.0)), (cells[2], (2, 12.0)),
                              (cells[2], (2, 18.0))], "the stack with its " + element_type)
        # Two faces of the line that ask for different meshes, and for the same
        items().add_face_meshing("Face_A", select_faces(cells[0], [(2, 0.0)]), mesh_type="Free")
        items().add_face_meshing("Face_B", select_faces(cells[2], [(2, 18.0)]), mesh_type="Transfinite")
        generate_refused(compound, ["Face_A", "Face_B", "same mesh"], "two ends that ask for different meshes")
        items().replace_face_meshing("Face_B", mesh_type="Free")
        generate_ok(compound, "two ends that ask for the same mesh")
        items().remove(["Face_A", "Face_B", "Mesher"])
    # The ring
    open_model(folder, "ring")
    compound = get_compound()
    cells = get_cells(compound)
    items().add_meshing_parameters("Size", select_parts([compound]), relative_size=False, max_size=2.0, min_size=0.1,
                                   second_order=False)
    items().add_sweep_mesh("Mesher", select_faces(cells[0], [(1, 0.0)]), transfinite_four_sided=False,
                           algorithm_recombine="Blossom")
    check_line(compound, [(cell, (axis, 0.0)) for cell in cells for axis in (0, 1)], "the ring")


def count_cells(part_name, plane):
    """The number of cells of the grid on the plane, by the lines its corner nodes stand on."""
    axis, value = plane
    count = 1
    for i in range(3):
        if i == axis: continue
        values = sorted(float(c[i]) for c in pmx.model.parts[part_name].get_node_coordinates()
                        if abs(c[axis] - value) < 1e-6)
        count *= sum(1 for k in range(1, len(values)) if values[k] - values[k - 1] > 1e-2)
    return count


def count_elements(part_name, shape, min_quality=-2.0):
    """The number of elements of the shape in the part with a minSICN larger than the limit."""
    sets = pmx.model.element_sets
    ids = list(sets.add_from_quality("Quality", "minSICN", [part_name], True, min_quality,
                                     element_shapes=shape).get_element_ids())
    sets.remove(["Quality"])
    return len(ids)


def check_pyramids(part_name, number, what):
    pyramids = count_elements(part_name, "Pyramid")
    tetrahedra = count_elements(part_name, "Tetrahedron")
    print("%s, %s: %d pyramids, %d tetrahedra" % (what, part_name, pyramids, tetrahedra))
    check(pyramids == number, "%s has %d pyramids in place of %d" % (what, pyramids, number))
    check(pyramids + tetrahedra == len(list(pmx.model.parts[part_name].get_element_ids())), what + " has other elements")
    check(len(list(pmx.model.parts[part_name].get_inverted_element_ids())) == 0, what + " has inverted elements")
    for shape, count in [("Pyramid", pyramids), ("Tetrahedron", tetrahedra)]:
        check(count_elements(part_name, shape, 0.15) == count, "%s has a poor %s" % (what, shape))


def check_box_pyramids(solid, bottom, side, what):
    generate_ok(solid, what + " with pyramids")
    check(is_grid(solid.name, bottom) and is_grid(solid.name, side), what + " has a face with pyramids that is no grid")
    number = count_cells(solid.name, bottom) + count_cells(solid.name, side)
    check_pyramids(solid.name, number, what + " with pyramids")
    # With the midside nodes on the geometry the mesher makes the second order, without it PrePoMax
    for on_geometry in [False, True]:
        items().replace_meshing_parameters("Size", second_order=True, midside_nodes_on_geometry=on_geometry)
        generate_ok(solid, what + " of second order with pyramids")
        check_pyramids(solid.name, number, what + " of second order with pyramids")
    items().replace_meshing_parameters("Size", second_order=False)
    items().replace_face_meshing("Face", volume_elements="PartSettings")
    generate_ok(solid, what + " without pyramids")
    check(count_elements(solid.name, "Pyramid") == 0, what + " without pyramids has pyramids")
    items().replace_face_meshing("Face", volume_elements="Pyramids")


def test_netgen_compound(folder):
    """Netgen stands pyramids on both sides of a face two solids share."""
    open_model(folder, "bored")
    compound = get_compound()
    cells = get_cells(compound)
    check(len(cells) == 2, "the bored boxes are %d cells" % len(cells))
    shared = (2, 6.0)
    items().add_meshing_parameters("Size", select_parts([compound]), relative_size=False, max_size=1.5, min_size=0.1,
                                   second_order=False)
    items().add_face_meshing("Face", select_faces(cells[0], [shared]), volume_elements="Pyramids")
    generate_ok(compound, "the Netgen boxes with pyramids")
    for cell in cells[:2]:
        check_pyramids(cell.name, count_cells(cell.name, shared), "the Netgen boxes with pyramids")


def count_shapes(part_name):
    return [count_elements(part_name, shape) for shape in ["Quadrilateral", "Triangle"]]


def test_triangles(folder):
    """The quadrilaterals of a quad-dominated Netgen mesh are turned off surface by surface."""
    open_model(folder, "rectangle")
    shell = parts().first()
    plane = (2, 0.0)
    items().add_meshing_parameters("Size", select_parts([shell]), relative_size=False, max_size=1.0, min_size=0.1,
                                   second_order=False)
    items().add_face_meshing("Face", select_faces(shell, [plane]))
    items().add_netgen_mesh("Mesher", select_parts([shell]), quad_dominated=True, transfinite_four_sided=False)
    generate_ok(shell, "the quad-dominated rectangle")
    check(count_shapes(shell.name)[1] == 0 and count_shapes(shell.name)[0] > 0, "the rectangle has no quadrilaterals")
    for mesh_type in ["Transfinite", "Free"]:
        items().replace_face_meshing("Face", mesh_type=mesh_type, volume_elements="Tetrahedra")
        generate_ok(shell, "the %s rectangle of triangles" % mesh_type)
        quads, triangles = count_shapes(shell.name)
        print("%s: %d quadrilaterals, %d triangles" % (mesh_type, quads, triangles))
        check(quads == 0 and triangles > 0, "the %s rectangle is not of triangles only" % mesh_type)
    items().remove(["Mesher"])
    items().add_shell_gmsh("Mesher", select_parts([shell]), algorithm_recombine="None")
    generate_ok(shell, "the gmsh rectangle of triangles")
    items().replace_shell_gmsh("Mesher", algorithm_recombine="Blossom")
    generate_refused(shell, [shell.name, "triangles", "recombines"], "triangles on a recombined gmsh shell")
    items().remove(["Mesher"])
    items().add_shell_quad_wild("Mesher", select_parts([shell]))
    generate_refused(shell, [shell.name, "triangles", "QuadWild"], "triangles by QuadWild")
    open_model(folder, "box")
    solid = parts().first()
    items().add_meshing_parameters("Size", select_parts([solid]), relative_size=False, max_size=1.5, min_size=0.1,
                                   second_order=False)
    items().add_face_meshing("Face", select_faces(solid, [(2, 0.0)]), volume_elements="Tetrahedra")
    generate_refused(solid, [solid.name, "triangles", "quadrilaterals"], "triangles on a box of hexahedra")
    items().add_tetrahedral_gmsh("Mesher", select_parts([solid]))
    generate_ok(solid, "triangles on a box of tetrahedra")


def test_pyramids(folder):
    open_model(folder, "box")
    solid = parts().first()
    bottom, side = (2, 0.0), (0, 0.0)
    items().add_meshing_parameters("Size", select_parts([solid]), relative_size=False, max_size=1.5, min_size=0.1,
                                   second_order=False)
    items().add_face_meshing("Face", select_faces(solid, [bottom, side]), volume_elements="Pyramids")
    check(dict(items()["Face"].get_settings()) == {"mesh_type": "Transfinite", "volume_elements": "Pyramids"},
          "the settings with pyramids are " + str(dict(items()["Face"].get_settings())))
    generate_refused(solid, [solid.name, "pyramids", "structured"], "pyramids on the box meshed by default")
    items().add_sweep_mesh("Mesher", select_faces(solid, [bottom]))
    generate_refused(solid, [solid.name, "pyramids", "structured"], "pyramids on the swept box")
    items().remove(["Mesher"])
    items().add_netgen_mesh("Mesher", select_parts([solid]), transfinite_four_sided=False)
    check_box_pyramids(solid, bottom, side, "the Netgen box")
    items().remove(["Mesher"])
    items().add_tetrahedral_gmsh("Mesher", select_parts([solid]), transfinite_four_sided=False)
    check_box_pyramids(solid, bottom, side, "the gmsh box")
    # The top of a cell the sweep leaves to tetrahedra gets pyramids beside those on the face shared with the swept cell
    open_model(folder, "mixed")
    compound = get_compound()
    upper = [cell for cell in get_cells(compound) if has_face(cell, (2, 16.0))][0]
    top, shared = (2, 16.0), (2, 6.0)
    items().add_meshing_parameters("Size", select_parts([compound]), relative_size=False, max_size=1.5, min_size=0.1,
                                   second_order=False)
    items().add_sweep_mesh("Mesher", select_parts([compound]))
    generate_ok(compound, "the mixed boxes")
    base = count_elements(upper.name, "Pyramid")
    check(base > 0, "the upper box is not left to tetrahedra")
    items().add_face_meshing("Face", select_faces(upper, [top]), volume_elements="Pyramids")
    generate_ok(compound, "the mixed boxes with pyramids")
    check(is_grid(upper.name, top), "the top with pyramids is no grid")
    check_pyramids(upper.name, base + count_cells(upper.name, top), "the mixed boxes with pyramids")
    items().replace_face_meshing("Face", selection=select_faces(upper, [shared]))
    generate_ok(compound, "the mixed boxes with pyramids on the shared face")
    check_pyramids(upper.name, base, "the mixed boxes with pyramids on the shared face")


def test_transfinite_mixed(folder):
    """One selected cell has to be a block; the others are filled by tetrahedra, which the output window says."""
    open_model(folder, "mixed")
    compound = get_compound()
    cells = get_cells(compound)
    upper = [cell for cell in cells if has_face(cell, (2, 16.0))][0]
    lower = [cell for cell in cells if cell.name != upper.name][0]
    shared = (2, 6.0)
    items().add_meshing_parameters("Size", select_parts([compound]), relative_size=False, max_size=1.5, min_size=0.1,
                                   second_order=False)
    try:
        items().add_transfinite_mesh("Mesher", select_parts([upper]))
    except Exception as ex:
        check("5 or 6 faces" in str(ex) and upper.name in str(ex), "the cell that is no block was refused by: " + str(ex))
    else:
        raise Exception("TEST FAILED: a transfinite mesh without a block was taken")
    check("Mesher" not in list(items().get_names()), "the refused transfinite mesh was recorded")
    items().add_transfinite_mesh("Mesher", select_parts(cells))
    generate_ok(compound, "the transfinite mixed boxes")
    check(set(len(ids) for ids in elements_of(pmx.model.parts[lower.name])) == {8}, "the block is not all hexahedra")
    check(set(len(ids) for ids in elements_of(pmx.model.parts[upper.name])) == {4, 5},
          "the cell that is no block is not all tetrahedra and pyramids")
    # gmsh fills the cell and leaves a few flat tetrahedra, so their quality is not checked as that of a Netgen fill
    pyramids = count_elements(upper.name, "Pyramid")
    check(pyramids == count_cells(lower.name, shared), "the transfinite mixed boxes have " + str(pyramids) + " pyramids")
    check(len(list(pmx.model.parts[upper.name].get_inverted_element_ids())) == 0, "a cell filled behind a block is inverted")
    items().replace_transfinite_mesh("Mesher", recombine=False)
    generate_ok(compound, "the transfinite mixed boxes of tetrahedra")
    for cell in cells:
        check(set(len(ids) for ids in elements_of(pmx.model.parts[cell.name])) == {4}, cell.name + " is not all tetrahedra")


def test_item(folder):
    open_model(folder, "rectangle")
    shell = parts().first()
    item = items().add_face_meshing("Face", select_faces(shell, [(2, 0.0)]))
    check(item.item_type == "face_meshing", "item_type is " + item.item_type)
    check(dict(item.get_settings()) == {"mesh_type": "Transfinite", "triangle_pattern": "AlternateLeft",
                                        "volume_elements": "PartSettings"},
          "the default settings are " + str(dict(item.get_settings())))
    items().replace_face_meshing("Face", name="Face_2", triangle_pattern="Right")
    item = items().replace_face_meshing("Face_2", mesh_type="Free")
    check(dict(item.get_settings()) == {"mesh_type": "Free", "volume_elements": "PartSettings"},
          "the settings of a free item are " + str(dict(item.get_settings())))
    for call in [lambda: items().add_face_meshing("Bad", select_faces(shell, [(2, 0.0)]), mesh_type="Free",
                                                  triangle_pattern="Left"),
                 lambda: items().add_face_meshing("Bad", select_faces(shell, [(2, 0.0)]), mesh_type="Free",
                                                  volume_elements="Pyramids"),
                 lambda: items().add_face_meshing("Bad", select_faces(shell, [(2, 0.0)]), triangle_pattern="Left",
                                                  volume_elements="Pyramids"),
                 lambda: items().add_face_meshing("Bad", select_faces(shell, [(2, 0.0)]), volume_elements="Pyramids"),
                 lambda: items().add_face_meshing("Bad", select_faces(shell, [(2, 0.0)]), mesh_type="Submapped"),
                 lambda: items().add_face_meshing("Bad", select_parts([shell]))]:
        try:
            call()
        except Exception as ex:
            print("refused: " + str(ex).splitlines()[0])
        else:
            raise Exception("TEST FAILED: a wrong face meshing item was taken")
    check(list(items().get_names()) == ["Face_2"], "a refused item was recorded")
    items().replace_face_meshing("Face_2", mesh_type="Transfinite", triangle_pattern="Left")
    item = items()["Face_2"]
    check(dict(item.get_settings()) == {"mesh_type": "Transfinite", "triangle_pattern": "Left",
                                        "volume_elements": "PartSettings"},
          "the replaced settings are " + str(dict(item.get_settings())))


folder = tempfile.mkdtemp(prefix="pytest_face_control_")
try:
    for test in [test_item, test_rectangle, test_patterns, test_ell, test_solids, test_pyramids, test_transfinite_mixed, test_netgen_compound, test_triangles, test_block, test_sweep_line]:
        print("==== " + test.__name__)
        test(folder)
finally:
    shutil.rmtree(folder, ignore_errors=True)
print("TEST PASSED")
