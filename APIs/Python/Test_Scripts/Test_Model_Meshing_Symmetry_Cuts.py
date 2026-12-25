#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks that a plane face that repeats itself is meshed by equal parts (GmshFaceSymmetry, GmshSectorMesher), as a shell and
#as the source of a sweep:
#
#  - A flange with a circle of eight holes: eight equal sectors, with four irregular nodes at every hole.
#  - A plate with a bore and four slanted slots: four mirrored parts, with four irregular nodes at every slot.
#  - A ring with six pairs of unequal holes: six equal sectors, with more than one hole each.
#  - The flange with 40 elements set on one hole: it is not cut, that hole keeps its 40 elements and no other hole gets as
#    many.
#
#Every quad of such a face, turned or mirrored, has to be a quad of the same mesh. No element at an edge may touch an
#irregular node, an inner node that does not lie in four elements. The flange is always cut into its sectors, as its patches
#took half as many elements more. The plate keeps its patches where these give as few irregular nodes, as with elements of
#4 mm, so it is meshed with two sizes at which they do not.
#
#  symmetry_cuts.brep is written by Models/Generators/Make_Symmetry_Cuts.py: the solids at x = 0 and x = 600, the faces of
#  the same shape at x = 300 and x = 900 and the ring with the pairs of holes at x = 1200.
#
#  PrePoMax.com -f symmetry_cuts.brep -u MM_TON_S_C --script Test_Model_Meshing_Symmetry_Cuts.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

import math
from System.Reflection import BindingFlags
from System.Windows.Forms import Application


def check(condition, message):
    if not condition:
        raise Exception("TEST FAILED: " + message)


main_form = [form for form in Application.OpenForms if form.GetType().Name == "FrmMain"][0]
output = main_form.GetType().GetField("_outputLines", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(main_form)


def find_parts():
    parts = {}
    for part in pmx.model.geometry.parts:
        x = [c[0] for c in part.get_vertex_data().coordinates]
        parts[int(round(0.5 * (min(x) + max(x)) / 300)) * 300] = part
    check(sorted(parts) == [0, 300, 600, 900, 1200], "the parts of symmetry_cuts.brep were not found: " + str(sorted(parts)))
    return parts


def mesh(part, size, sweep, edge_id=None, count=0):
    """Meshes the part, with a number of elements set on one edge, and returns the quads of its face at z = 0, the coordinates
    and the output."""
    items = pmx.model.mesh.setup_items
    names = ["PyTest_Symmetry_Size", "PyTest_Symmetry_Mesh"]
    items.add_meshing_parameters(names[0], pmx.create.selection_by_ids('geometry', 'parts', 'parts', [part.id]),
                                 relative_size=False, max_size=size, min_size=size / 10, second_order=False)
    if edge_id is not None:
        names.append("PyTest_Symmetry_Edge")
        items.add_local_mesh_size(names[2], pmx.create.selection_by_ids('geometry', 'geometry', 'edges', {part.id: [edge_id]}),
                                  number_of_elements=count)
    selection = pmx.create.selection_by_ids('geometry', 'geometry', 'parts', [part.id])
    if sweep: items.add_sweep_mesh(names[1], selection, algorithm_recombine="QuadDominant")
    else: items.add_shell_gmsh(names[1], selection, algorithm_recombine="QuadDominant")
    output.Clear()
    try:
        report = pmx.model.mesh.generate([part.name])
    finally:
        items.remove(names)
    check(report[part.name] == "", "meshing " + part.name + " reported: " + report[part.name])
    lines = [str(line) for line in output]
    data = pmx.model.elements.get_data()
    offsets = [int(i) for i in data.offsets]
    connectivity = [int(i) for i in data.connectivity]
    counts = [int(n) for n in data.node_counts]
    index = dict((int(element_id), i) for i, element_id in enumerate(data.ids))
    mesh_part = [p for p in pmx.model.parts if p.name == part.name][0]
    xyz = dict(zip([int(i) for i in mesh_part.get_node_ids()], [list(c) for c in mesh_part.get_node_coordinates()]))
    elements = [connectivity[offsets[i]:offsets[i] + counts[i]] for i in [index[int(e)] for e in mesh_part.get_element_ids()]]
    if not sweep: return elements, xyz, lines
    check(all(len(element) == 8 for element in elements), part.name + " is not made of hexahedra only")
    source = [side for h in elements for side in (h[:4], h[4:]) if all(abs(xyz[n][2]) < 1E-6 for n in side)]
    check(len(source) > 0 and len(elements) % len(source) == 0, "the layers of " + part.name + " do not match")
    return source, xyz, lines


def worst_corner(quad, xyz):
    """The smallest sine of a corner of the quad, negative where it folds."""
    sines = []
    for c in range(4):
        p, a, b = [xyz[quad[(c + k) % 4]] for k in (0, 1, 3)]
        u, v = (a[0] - p[0], a[1] - p[1]), (b[0] - p[0], b[1] - p[1])
        sines.append((u[0] * v[1] - u[1] * v[0]) / (math.hypot(*u) * math.hypot(*v)))
    return max(min(sines), -max(sines))


def check_repeats(name, quads, xyz, x, repeats):
    """Every node has an image and every quad is a quad again after each of the given maps of the plane."""
    nodes = set(node for quad in quads for node in quad)
    cells = {}
    for node in nodes:
        cells.setdefault((math.floor(xyz[node][0] - x), math.floor(xyz[node][1])), []).append(node)
    keys = set(tuple(sorted(quad)) for quad in quads)
    largest = 0.0
    for repeat in repeats:
        images = {}
        for node in nodes:
            u, v = repeat(xyz[node][0] - x, xyz[node][1])
            near = [other for i in (-1, 0, 1) for j in (-1, 0, 1) for other in cells.get((math.floor(u) + i, math.floor(v) + j), [])]
            check(len(near) > 0, "a node of the %s has no image" % name)
            distance, images[node] = min((math.hypot(xyz[other][0] - x - u, xyz[other][1] - v), other) for other in near)
            largest = max(largest, distance)
        check(all(tuple(sorted(images[node] for node in quad)) in keys for quad in quads), "a quad of the %s has no image" % name)
    check(largest < 1E-4, "a node of the %s lies %.2g mm from the image of another" % (name, largest))
    return largest


def check_face(name, quads, xyz, lines, x, repeats, message, max_quads, max_irregular, low, mean):
    check(any("is meshed as " + message in line for line in lines), "the %s was not meshed as %s" % (name, message))
    check(all(len(quad) == 4 for quad in quads), "the " + name + " has triangles")
    uses, valence = {}, {}
    for quad in quads:
        for c in range(4):
            side = tuple(sorted((quad[c], quad[(c + 1) % 4])))
            uses[side] = uses.get(side, 0) + 1
            valence[quad[c]] = valence.get(quad[c], 0) + 1
    boundary = set(node for side, count in uses.items() if count == 1 for node in side)
    irregular = set(node for node, count in valence.items() if node not in boundary and count != 4)
    touching = sum(1 for quad in quads if boundary.intersection(quad) and irregular.intersection(quad))
    worst = [worst_corner(quad, xyz) for quad in quads]
    largest = check_repeats(name, quads, xyz, x, repeats)
    print("%s: %d quads, %d irregular nodes, worst corner %.3f, mean %.3f, images within %.1g mm" %
          (name, len(quads), len(irregular), min(worst), sum(worst) / len(worst), largest))
    check(len(quads) <= max_quads, "the %s has %d quads" % (name, len(quads)))
    check(len(irregular) <= max_irregular, "the %s has %d irregular nodes" % (name, len(irregular)))
    check(touching == 0, "%d elements at the edges of the %s touch an irregular node" % (touching, name))
    check(min(worst) > low, "the worst corner of the %s is %.3f" % (name, min(worst)))
    check(sum(worst) / len(worst) > mean, "the mean corner of the %s is %.3f" % (name, sum(worst) / len(worst)))


def get_turns(count):
    cosines = [(math.cos(2 * math.pi * i / count), math.sin(2 * math.pi * i / count)) for i in range(1, count)]
    return [lambda u, v, c=c, s=s: (c * u - s * v, s * u + c * v) for c, s in cosines]


MIRRORS = [lambda u, v: (-u, v), lambda u, v: (u, -v), lambda u, v: (-u, -v)]
parts = find_parts()

for size, flange_quads, plate_quads in ((5.0, 1100, 640), (7.0, 760, 490)):
    for sweep in (False, True):
        kind = "%s, %g mm" % ("sweep" if sweep else "shell", size)
        x = 0 if sweep else 300
        check_face("flange as a " + kind, *mesh(parts[x], size, sweep), x=x, repeats=get_turns(8), message="8 equal sectors",
                   max_quads=flange_quads, max_irregular=32, low=0.7, mean=0.9)
        x = 600 if sweep else 900
        check_face("plate as a " + kind, *mesh(parts[x], size, sweep), x=x, repeats=MIRRORS, message="4 mirrored parts",
                   max_quads=plate_quads, max_irregular=16, low=0.7, mean=0.85)

check_face("ring with pairs of holes", *mesh(parts[1200], 5.0, False), x=1200, repeats=get_turns(6),
           message="6 equal sectors", max_quads=1600, max_irregular=80, low=0.6, mean=0.9)

data = parts[300].get_edge_data()
hole_edge_id = [int(edge_id) for edge_id, length in zip(data.ids, data.lengths) if abs(float(length) - 18 * math.pi) < 1E-3][0]
quads, xyz, lines = mesh(parts[300], 5.0, False, hole_edge_id, 40)
check(not any("equal sectors" in line for line in lines), "the flange with one hole refined was cut into sectors")
nodes = set(node for quad in quads for node in quad)
centres = [(300 + 80 * math.cos(math.radians(22.5 + 45 * i)), 80 * math.sin(math.radians(22.5 + 45 * i))) for i in range(8)]
counts = [sum(1 for n in nodes if abs(math.hypot(xyz[n][0] - x, xyz[n][1] - y) - 9) < 1E-3) for x, y in centres]
print("elements on the holes of the flange with one of them refined: " + str(counts))
check(counts.count(40) == 1, "the 40 elements set on one hole are not on that hole alone")
check(sorted(counts)[-2] < 30, "the refined hole takes the others with it")
print("TEST PASSED")
