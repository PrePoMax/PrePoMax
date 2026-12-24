#PrePoMax Python Script
#The PrePoMax object is available as 'pmx'
#
#Checks that the rows of a submapped face run square across its profile between its round holes, as if the face were cut
#there into patches, on the sources of a sweep and on shells:
#
#  - An L of an arm 35 mm and a leg 44 mm wide with a rounded bend, R10 inside and outside, a R20 fillet at its foot, and
#    four holes R8.5 along it: the lattice turns at both sides of the bend, so that the 55 mm long inner wall of the leg
#    is not meshed with the elements of the 110 mm long outer one, and every node of an inner wall faces a node of the
#    outer wall across from it. The side of an element on a wall is no more than three times as long as another there.
#  - The same L as a shell: the same rows, but for the nodes the boundary rows move beside the inner fillet.
#  - A strip bent by a quarter turn, R80 inside and R120 outside about one centre, with two holes: its grid is square
#    without a turn, and both its walls keep the same number of elements.
#  - l_profile_fillet.brep, an L 50 x 50 mm without holes whose arms end in rounded corners, swept: the grid turns at the
#    bend as well, its rows are square to the arms, and the element at the middle of each rounded corner, whose corner on
#    the arc is nearly flat, is meshed again.
#  submap_hole_rows.brep is written by Models/Generators/Make_Submap_Hole_Rows.py: three plane profiles in z = 0, 200 mm
#  apart, the first and the last extruded by 10 mm.
#
#  PrePoMax.com -f submap_hole_rows.brep -u MM_TON_S_C --script Test_Model_Meshing_Submap_Hole_Rows.py -g No -x Yes -w <dir>
#
#Expected process exit code 0.

import math
import os
import sys

MODELS = os.path.join(os.path.dirname(os.path.abspath(sys.argv[0])), "Models")
SIZE = 5.0


def check(condition, message):
    if not condition:
        raise Exception("TEST FAILED: " + message)


def parts_by_x():
    """The L, the L as a shell and the bent strip, by where they lie along x."""
    parts = {}
    for part in pmx.model.geometry.parts:
        x = min(c[0] for c in part.get_vertex_data().coordinates)
        parts[["L", "shell L", "strip"][int(round(x / 200.0))]] = part
    check(len(parts) == 3, "the parts of submap_hole_rows.brep were not all found: " + str(sorted(parts)))
    return parts


def source_quads(part, sweep=True, size=SIZE):
    """Sweeps the part, or meshes it as a shell, and returns the quads in z = 0 and the coordinates."""
    items = pmx.model.mesh.setup_items
    items.add_meshing_parameters("PyTest_Rows_Size", pmx.create.selection_by_ids('geometry', 'parts', 'parts', [part.id]),
                                 relative_size=False, max_size=size, min_size=size / 10, second_order=False)
    names = ["PyTest_Rows_Size"]
    if sweep:
        items.add_sweep_mesh("PyTest_Rows_Sweep", pmx.create.selection_by_ids('geometry', 'geometry', 'parts', [part.id]))
        names.append("PyTest_Rows_Sweep")
    else:
        items.add_shell_gmsh("PyTest_Rows_Shell", pmx.create.selection_by_ids('geometry', 'geometry', 'parts', [part.id]))
        names.append("PyTest_Rows_Shell")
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
    quads = []
    for element_id in mesh_part.get_element_ids():
        i = index[int(element_id)]
        expected = 8 if sweep else 4
        check(counts[i] == expected, part.name + " has an element of " + str(counts[i]) + " nodes")
        nodes = connectivity[offsets[i]:offsets[i] + expected]
        for face in (nodes[:4], nodes[4:]) if sweep else (nodes,):
            if all(abs(xyz[n][2]) < 1E-6 for n in face): quads.append(face)
    return quads, xyz


def sines(quads, xyz):
    result = []
    for quad in quads:
        for c in range(4):
            p, a, b = [xyz[quad[(c + k) % 4]] for k in (0, 1, 3)]
            u, v = (a[0] - p[0], a[1] - p[1]), (b[0] - p[0], b[1] - p[1])
            result.append(abs(u[0] * v[1] - u[1] * v[0]) / (math.hypot(*u) * math.hypot(*v)))
    return result


def check_l(name, part, x0):
    quads, xyz = source_quads(part, name == "L")
    nodes = set(n for quad in quads for n in quad)
    points = [(xyz[n][0] - x0, xyz[n][1]) for n in nodes]

    def wall(axis, place, low, high):
        found = sorted(p[1 - axis] for p in points if abs(p[axis] - place) < 1E-4)
        return [c for c in found if low - 1E-4 <= c <= high + 1E-4]

    inner, outer = wall(0, 102, 20, 75), wall(0, 146, 0, 110)
    under, top = wall(1, 85, 0, 92), wall(1, 120, 0, 136)
    q = sines(quads, xyz)
    print("%s: %d quads, worst corner %.3f, mean %.3f, leg %d inside and %d outside, arm %d and %d" %
          (name, len(quads), min(q), sum(q) / len(q), len(inner) - 1, len(outer) - 1, len(under) - 1, len(top) - 1))
    for one, other, what in ((inner, outer, "leg"), (under, top, "arm")):
        off = max(min(abs(a - b) for b in other) for a in one)
        print("  %s: a node of the inner wall is up to %.3f mm off the one across" % (what, off))
        check(off < (0.01 if name == "L" else 2.0), "the rows of the %s of the %s lean" % (what, name))
    for line, what in ((inner, "inner"), (outer, "outer"), (under, "lower"), (top, "upper")):
        sides = [b - a for a, b in zip(line, line[1:])]
        print("  %s wall: sides from %.2f to %.2f" % (what, min(sides), max(sides)))
        check(max(sides) < 3 * min(sides), "the nodes of the %s wall of the %s are crowded" % (what, name))
    check(len(inner) <= 16 and len(under) <= 25, "the inner walls of the %s carry the elements of the outer ones" % name)
    check(min(q) > 0.7 and sum(q) / len(q) > 0.96, "the grid of the %s is skewed" % name)


parts = parts_by_x()
for name, x0 in (("L", 0.0), ("shell L", 200.0)):
    check_l(name, parts[name], x0)
quads, xyz = source_quads(parts["strip"])
q = sines(quads, xyz)
nodes = set(n for quad in quads for n in quad)
bend = [sum(1 for n in nodes if xyz[n][0] >= 460 - 1E-4 and xyz[n][1] <= 1E-4 and
            abs(math.hypot(xyz[n][0] - 460, xyz[n][1]) - radius) < 1E-3) - 1 for radius in (80.0, 120.0)]
print("strip: %d quads, worst corner %.3f, mean %.3f, bend %d inside and %d outside" %
      (len(quads), min(q), sum(q) / len(q), bend[0], bend[1]))
check(bend[0] == bend[1] and bend[0] > 0 and min(q) > 0.7 and sum(q) / len(q) > 0.96, "the bent strip lost its strip grid")

known = [part.name for part in pmx.model.geometry.parts]
pmx.import_file(os.path.join(MODELS, "l_profile_fillet.brep"))
profile = [part for part in pmx.model.geometry.parts if part.name not in known]
check(len(profile) == 1, "l_profile_fillet.brep was not imported as one part")
quads, xyz = source_quads(profile[0], size=2.17)
q = sines(quads, xyz)
print("L without holes: %d quads, worst corner %.3f, mean %.3f" % (len(quads), min(q), sum(q) / len(q)))
check(0 < len(quads) < 160 and min(q) > 0.75 and sum(q) / len(q) > 0.97, "the grid of the L without holes is skewed")
print("TEST PASSED")
