#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks the mesh of a swept profile whose walls are thinner than half an element, sweep_thin_walls.brep: a flange with a web
#and an arm across the web, 5 mm thick, meshed with elements of 25 mm.
#
#  - One row of elements spans every wall with its sides square to it, so the two sides of a wall carry as many elements, and
#    the side of the flange away from the web one more, at the foot of the web. Submapping, which would shift the sides
#    against each other, gives way to that.
#  - The end of the web is split in its middle and carries two elements there, which one triangle joins into the row.
#  - An element size set on that end, on a side of the web or on the free end of the arm is kept, and the sweep is not
#    refused for it.
#
#  sweep_thin_walls.brep is written by Models/Generators/Make_Sweep_Thin_Walls.py.
#
#  PrePoMax.com -f sweep_thin_walls.brep -u MM_TON_S_C --script Test_Model_Meshing_Sweep_Thin_Walls.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

import math

SIZE = 25.0


def check(condition, message):
    if not condition:
        raise Exception("TEST FAILED: " + message)


part = [part for part in pmx.model.geometry.parts][0]


def find_edge(x, y):
    """The edge of the source z = 0 with its middle at the point."""
    data = part.get_edge_data()
    ids = [int(data.ids[i]) for i in range(data.count)
           if math.dist([float(c) for c in data.centroids[i]], [x, y, 0]) < 1E-3]
    check(len(ids) == 1, "the edge at %g, %g was not found" % (x, y))
    return ids[0]


def mesh(submapped, sizes={}):
    """Sweeps the profile, with the element sizes on the edges, and returns the elements of its source and the coordinates."""
    items = pmx.model.mesh.setup_items
    names = ["PyTest_Walls_Size", "PyTest_Walls_Sweep"]
    items.add_meshing_parameters(names[0], pmx.create.selection_by_ids('geometry', 'parts', 'parts', [part.id]),
                                 relative_size=False, max_size=SIZE, min_size=SIZE / 25, second_order=False)
    items.add_sweep_mesh(names[1], pmx.create.selection_by_ids('geometry', 'geometry', 'surfaces', {part.id: [source_id]}),
                         algorithm_recombine="QuadDominant", transfinite_submapped=submapped)
    for edge_id, size in sizes.items():
        names.append("PyTest_Walls_Edge_%d" % edge_id)
        items.add_local_mesh_size(names[-1], pmx.create.selection_by_ids('geometry', 'geometry', 'edges',
                                                                         {part.id: [edge_id]}), element_size=size)
    try:
        report = pmx.model.mesh.generate([part.name])
    finally:
        items.remove(names)
    check(report[part.name] == "", "meshing the profile reported: " + report[part.name])
    data = pmx.model.elements.get_data()
    check(all(int(n) in (6, 8) for n in data.node_counts), "the profile is not made of hexahedra and wedges only")
    offsets = [int(i) for i in data.offsets]
    counts = [int(n) for n in data.node_counts]
    connectivity = [int(i) for i in data.connectivity]
    mesh_part = [p for p in pmx.model.parts if p.name == part.name][0]
    xyz = dict(zip([int(i) for i in mesh_part.get_node_ids()], [list(c) for c in mesh_part.get_node_coordinates()]))
    solids = [connectivity[i:i + n] for i, n in zip(offsets, counts)]
    source = [side for s in solids for side in (s[:len(s) // 2], s[len(s) // 2:]) if all(abs(xyz[n][2]) < 1E-6 for n in side)]
    check(len(source) > 0 and len(solids) % len(source) == 0, "the layers of the profile do not match")
    return source, xyz


def get_worst_corner(element, xyz):
    """The smallest sine of the corners of an element, 1 for a square and for an equilateral triangle."""
    sines = []
    for c in range(len(element)):
        p, a, b = [xyz[element[k % len(element)]] for k in (c, c + 1, c - 1)]
        u, v = (a[0] - p[0], a[1] - p[1]), (b[0] - p[0], b[1] - p[1])
        sines.append(abs(u[0] * v[1] - u[1] * v[0]) / math.hypot(*u) / math.hypot(*v))
    return min(sines) * (2 / math.sqrt(3) if len(element) == 3 else 1)


def count_on(xyz, start, end):
    """The number of elements along the straight edge from the start to the end."""
    length = math.dist(start, end)
    on_edge = [p for p in xyz.values() if abs(p[2]) < 1E-6 and
               math.dist(p[:2], start) + math.dist(p[:2], end) < length + 1E-6]
    return len(on_edge) - 1


def check_walls(name, source, xyz):
    corners = [get_worst_corner(element, xyz) for element in source]
    triangles = sum(1 for element in source if len(element) == 3)
    print("%s: %d elements in the source, %d triangles, worst corner %.3f" % (name, len(source), triangles, min(corners)))
    check(min(corners) > 0.7, name + ": the elements of the thin walls lean, worst corner %.3f" % min(corners))
    check(triangles == 1, name + ": the source holds %d triangles" % triangles)
    for first, second in ((((2.5, 5), (2.5, 80)), ((-2.5, 5), (-2.5, 80))), (((2.5, 85), (2.5, 160)), ((-2.5, 85), (-2.5, 160))),
                          (((2.5, 80), (80, 80)), ((2.5, 85), (80, 85))), (((-80, 80), (-2.5, 80)), ((-80, 85), (-2.5, 85)))):
        check(count_on(xyz, *first) == count_on(xyz, *second), name + ": the two sides of a wall carry unlike numbers of elements")
    top = count_on(xyz, (-100, 5), (-2.5, 5)) + count_on(xyz, (2.5, 5), (100, 5))
    check(count_on(xyz, (-100, 0), (100, 0)) == top + 1, name + ": the flange is not one element longer at the foot of the web")
    check(count_on(xyz, (-2.5, 160), (2.5, 160)) == 2, name + ": the split end of the web does not carry two elements")


faces = part.get_face_data()
source_id = [int(faces.ids[i]) for i in range(faces.count) if faces.normals[i][2] < -0.99][0]
check_walls("profile", *mesh(False))
check_walls("profile with submapping", *mesh(True))

for name, middle, start, end, size in (("end of the web", (1.25, 160), (0, 160), (2.5, 160), 1.25),
                                       ("side of the web", (2.5, 122.5), (2.5, 85), (2.5, 160), 5.0),
                                       ("end of the arm", (80, 82.5), (80, 80), (80, 85), 1.0)):
    for submapped in (False, True):
        source, xyz = mesh(submapped, {find_edge(*middle): size})
        count = count_on(xyz, start, end)
        print("size %g on the %s: %d elements on it, %d in the source" % (size, name, count, len(source)))
        check(abs(math.dist(start, end) / count - size) < 0.35 * size, "the size on the %s is not kept" % name)
print("TEST PASSED")
