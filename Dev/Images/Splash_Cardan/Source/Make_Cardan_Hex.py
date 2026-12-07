import os
import sys
import math
import gmsh_occ as g

BEND = math.radians(float(os.environ.get("CARDAN_BEND", "20")))
OUT = sys.argv[1]
HUB_R, SHAFT_R = 17.0, 13.0


def fragment(volumes):
    return g._boolean(g._g.gmshModelOccFragment, "fragment", volumes[:1], volumes[1:])


def shaft_cells():
    s1 = g.cylinder(-175, 0, 0, 15, 0, 0, SHAFT_R)
    s2 = g.cylinder(-160, 0, 0, 50, 0, 0, SHAFT_R)
    s2 = g.cut([s2], [g.box(-161, -4, 9, 52, 8, 6)])
    s3 = g.cylinder(-110, 0, 0, 48, 0, 0, SHAFT_R)
    hub = g.cylinder(-62, 0, 0, 14, 0, 0, HUB_R)
    return [s1] + s2 + [s3, hub]


def ear(y0):
    plate = g.box(-48, y0, -18, 48, 12, 36)
    end = g.cylinder(0, y0, 0, 0, 12, 0, 18)
    body = g.fuse([plate], [end])
    return g.cut(body, [g.cylinder(0, y0 - 1, 0, 0, 14, 0, 10)])


def yoke_cells():
    middle = g.box(-48, -22, -18, 12, 44, 36)
    return ear(22) + [middle] + ear(-34)


def sleeve(axis_rot):
    tube = g.cut([g.cylinder(0, 22, 0, 0, 13, 0, 10)], [g.cylinder(0, 21, 0, 0, 15, 0, 7)])
    g.rotate(tube, 0, 0, 0, 1, 0, 0, axis_rot)
    return tube


def yoke_solid():
    cells = shaft_cells() + yoke_cells()
    body = g.fuse(cells[:1], cells[1:])
    return body


def spider():
    core = g.sphere(0, 0, 0, 12.5)
    arms = [g.cylinder(0, -35, 0, 0, 70, 0, 7), g.cylinder(0, 0, -35, 0, 0, 70, 7)]
    collars = [g.cylinder(0, 13, 0, 0, 3, 0, 9.5), g.cylinder(0, -16, 0, 0, 3, 0, 9.5),
               g.cylinder(0, 0, 13, 0, 0, 3, 9.5), g.cylinder(0, 0, -16, 0, 0, 3, 9.5)]
    return g.fuse([core], arms + collars)


def place_b(dim_tags):
    g.rotate(dim_tags, 0, 0, 0, 0, 0, 1, math.pi)
    g.rotate(dim_tags, 0, 0, 0, 1, 0, 0, math.pi / 2)
    g.rotate(dim_tags, 0, 0, 0, 0, 0, 1, BEND)


def write(name, build):
    g.initialize()
    build()
    g.synchronize()
    g.write(os.path.join(OUT, name))
    g.finalize()
    print("written", name)


write("a_shaft.brep", lambda: fragment(shaft_cells()))
write("a_yoke.brep", lambda: fragment(yoke_cells()))
write("a_sleeves.brep", lambda: (sleeve(0), sleeve(math.pi)))


def rest():
    b = yoke_solid()
    place_b(b)
    spider()
    for rot in (math.pi / 2, 3 * math.pi / 2):
        sleeve(rot)


write("b_rest.brep", rest)
