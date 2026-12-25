#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks the region cleanup of the free quad-dominant mesh, which meshes small regions around the irregular nodes - inner
#nodes that do not lie in four elements - again with fewer of them and with them away from the edges, before and after the
#boundary rows are laid (QuadCleanup.CleanRegions):
#
#  - A ring 30 mm wide with eight holes at uneven angles, meshed free with elements of 5 mm, as a shell and as the source of
#    a sweep, and a third of a cylinder with three holes, meshed on its surface with elements of 6 mm and without patches.
#    Quads only, no weak corner, few irregular nodes and few elements at the edges that touch one. Without the region
#    cleanup they have 95, 137 and 76 irregular nodes, which 99, 146 and 36 elements at the edges touch.
#  - Every edge keeps the numbers of elements it was given: the outer edge of the ring carries nodes at even distances.
#
#  region_cleanup.brep is written by Models/Generators/Make_Region_Cleanup.py: the ring as a solid at x = 0 and as a face
#  at x = 300, both in z = 0, and the shell of the cylinder at x = 600.
#
#  PrePoMax.com -f region_cleanup.brep -u MM_TON_S_C --script Test_Model_Meshing_Region_Cleanup.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

import math


def check(condition, message):
    if not condition:
        raise Exception("TEST FAILED: " + message)


def find_parts():
    parts = {}
    for part in pmx.model.geometry.parts:
        coordinates = part.get_vertex_data().coordinates
        x, z = [[c[i] for c in coordinates] for i in (0, 2)]
        parts["shell" if max(z) > 100 else "swept ring" if max(z) > 1 else "ring"] = part
    check(len(parts) == 3, "the parts of region_cleanup.brep were not all found: " + str(sorted(parts)))
    return parts


def mesh(part, size, sweep=False, **settings):
    """Meshes the part and returns its elements as lists of nodes and the coordinates."""
    items = pmx.model.mesh.setup_items
    items.add_meshing_parameters("PyTest_Region_Size", pmx.create.selection_by_ids('geometry', 'parts', 'parts', [part.id]),
                                 relative_size=False, max_size=size, min_size=size / 10, second_order=False)
    names = ["PyTest_Region_Size", "PyTest_Region_Mesh"]
    selection = pmx.create.selection_by_ids('geometry', 'geometry', 'parts', [part.id])
    if sweep: items.add_sweep_mesh(names[1], selection, algorithm_recombine="QuadDominant", **settings)
    else: items.add_shell_gmsh(names[1], selection, algorithm_recombine="QuadDominant", **settings)
    try:
        report = pmx.model.mesh.generate([part.name])
    finally:
        items.remove(names)
    check(report[part.name] == "", "meshing " + part.name + " reported: " + report[part.name])
    data = pmx.model.elements.get_data()
    offsets = [int(i) for i in data.offsets]
    connectivity = [int(i) for i in data.connectivity]
    counts = [int(n) for n in data.node_counts]
    index = dict((int(element_id), i) for i, element_id in enumerate(data.ids))
    mesh_part = [p for p in pmx.model.parts if p.name == part.name][0]
    xyz = dict(zip([int(i) for i in mesh_part.get_node_ids()], [list(c) for c in mesh_part.get_node_coordinates()]))
    elements = [connectivity[offsets[i]:offsets[i] + counts[i]] for i in [index[int(e)] for e in mesh_part.get_element_ids()]]
    return elements, xyz


def worst_corner(quad, xyz):
    """The smallest scaled Jacobian of a corner of the quad against the mean normal of its corners."""
    normals = []
    for c in range(4):
        p, a, b = [xyz[quad[(c + k) % 4]] for k in (0, 1, 3)]
        u, v = [a[i] - p[i] for i in range(3)], [b[i] - p[i] for i in range(3)]
        length = math.sqrt(sum(value * value for value in u)) * math.sqrt(sum(value * value for value in v))
        normals.append([(u[(i + 1) % 3] * v[(i + 2) % 3] - u[(i + 2) % 3] * v[(i + 1) % 3]) / length for i in range(3)])
    mean = [sum(normal[i] for normal in normals) for i in range(3)]
    length = math.sqrt(sum(value * value for value in mean))
    return min(sum(normal[i] * mean[i] for i in range(3)) / length for normal in normals)


def check_quads(name, quads, xyz, max_irregular, max_edge_elements, low, mean):
    check(all(len(quad) == 4 for quad in quads), "the " + name + " has triangles")
    uses, valence = {}, {}
    for quad in quads:
        for c in range(4):
            edge = tuple(sorted((quad[c], quad[(c + 1) % 4])))
            uses[edge] = uses.get(edge, 0) + 1
            valence[quad[c]] = valence.get(quad[c], 0) + 1
    boundary = set(node for edge, count in uses.items() if count == 1 for node in edge)
    irregular = set(node for node, count in valence.items() if node not in boundary and count != 4)
    edge_elements = [quad for quad in quads if boundary.intersection(quad)]
    touching = sum(1 for quad in edge_elements if irregular.intersection(quad))
    worst = [worst_corner(quad, xyz) for quad in quads]
    print("%s: %d quads, %d irregular nodes, %d of %d elements at the edges touch one, worst corner %.3f, mean %.3f" %
          (name, len(quads), len(irregular), touching, len(edge_elements), min(worst), sum(worst) / len(worst)))
    check(len(irregular) <= max_irregular, "the %s has %d irregular nodes" % (name, len(irregular)))
    check(touching <= max_edge_elements, "%d elements at the edges of the %s touch an irregular node" % (touching, name))
    check(min(worst) > low, "the worst corner of the %s is %.3f" % (name, min(worst)))
    check(sum(worst) / len(worst) > mean, "the mean corner of the %s is %.3f" % (name, sum(worst) / len(worst)))
    return boundary


def check_outer_edge(name, boundary, xyz, x):
    angles = sorted(math.atan2(xyz[n][1], xyz[n][0] - x) for n in boundary if math.hypot(xyz[n][0] - x, xyz[n][1]) > 99.9)
    steps = [(angles[(i + 1) % len(angles)] - angles[i]) % (2 * math.pi) for i in range(len(angles))]
    print("  %d elements on the outer edge of the %s, %.2f to %.2f mm long" %
          (len(angles), name, 100 * min(steps), 100 * max(steps)))
    check(max(steps) < 1.6 * min(steps), "the nodes on the outer edge of the %s are uneven" % name)


parts = find_parts()

quads, xyz = mesh(parts["ring"], 5.0)
boundary = check_quads("ring", quads, xyz, 70, 30, 0.6, 0.92)
check_outer_edge("ring", boundary, xyz, 300)

hexahedra, xyz = mesh(parts["swept ring"], 5.0, True)
check(all(len(element) == 8 for element in hexahedra), "the swept ring is not made of hexahedra only")
source = [side for element in hexahedra for side in (element[:4], element[4:]) if all(abs(xyz[n][2]) < 1E-6 for n in side)]
check(len(source) > 0 and len(hexahedra) % len(source) == 0, "the layers of the swept ring do not match")
check_quads("source of the swept ring", source, xyz, 80, 30, 0.6, 0.91)

quads, xyz = mesh(parts["shell"], 6.0, transfinite_submapped=False, transfinite_four_sided=False)
check_quads("shell", quads, xyz, 30, 15, 0.65, 0.94)
print("TEST PASSED")
