import ctypes
import os
from ctypes import c_int, c_double, c_size_t, c_char_p, POINTER, byref

LIB_DIR = os.environ["GMSH_LIB_DIR"]
os.add_dll_directory(LIB_DIR)
_g = ctypes.CDLL(os.path.join(LIB_DIR, "gmsh-4.13.dll"))


def _check(ierr, name):
    if ierr.value != 0:
        raise RuntimeError("gmsh call failed: " + name)


def _ints(values):
    arr = (c_int * len(values))(*values)
    return arr, c_size_t(len(values))


def _flat(dim_tags):
    flat = []
    for d, t in dim_tags:
        flat += [d, t]
    return _ints(flat)


def _out_pairs(ptr, n):
    values = [ptr[i] for i in range(n.value)]
    return [(values[i], values[i + 1]) for i in range(0, len(values), 2)]


def initialize():
    ierr = c_int()
    _g.gmshInitialize(c_int(0), None, c_int(0), c_int(0), byref(ierr))
    _check(ierr, "initialize")
    set_number("General.Terminal", 0)
    ierr = c_int()
    _g.gmshModelAdd(c_char_p(b"m"), byref(ierr))


def set_number(name, value):
    ierr = c_int()
    _g.gmshOptionSetNumber(c_char_p(name.encode()), c_double(value), byref(ierr))


def box(x, y, z, dx, dy, dz):
    ierr = c_int()
    _g.gmshModelOccAddBox.restype = c_int
    t = _g.gmshModelOccAddBox(*[c_double(v) for v in (x, y, z, dx, dy, dz)], c_int(-1), byref(ierr))
    _check(ierr, "box")
    return (3, t)


def cylinder(x, y, z, dx, dy, dz, r):
    ierr = c_int()
    _g.gmshModelOccAddCylinder.restype = c_int
    t = _g.gmshModelOccAddCylinder(*[c_double(v) for v in (x, y, z, dx, dy, dz, r)], c_int(-1),
                                   c_double(2 * 3.141592653589793), byref(ierr))
    _check(ierr, "cylinder")
    return (3, t)


def cone(x, y, z, dx, dy, dz, r1, r2):
    ierr = c_int()
    _g.gmshModelOccAddCone.restype = c_int
    t = _g.gmshModelOccAddCone(*[c_double(v) for v in (x, y, z, dx, dy, dz, r1, r2)], c_int(-1),
                               c_double(2 * 3.141592653589793), byref(ierr))
    _check(ierr, "cone")
    return (3, t)


def sphere(x, y, z, r):
    ierr = c_int()
    _g.gmshModelOccAddSphere.restype = c_int
    t = _g.gmshModelOccAddSphere(c_double(x), c_double(y), c_double(z), c_double(r), c_int(-1),
                                 c_double(-1.5707963267948966), c_double(1.5707963267948966),
                                 c_double(2 * 3.141592653589793), byref(ierr))
    _check(ierr, "sphere")
    return (3, t)


def _boolean(fn, name, objects, tools, remove_tool=True):
    oa, on = _flat(objects)
    ta, tn = _flat(tools)
    out = POINTER(c_int)()
    out_n = c_size_t()
    omap = POINTER(POINTER(c_int))()
    omap_n = POINTER(c_size_t)()
    omap_nn = c_size_t()
    ierr = c_int()
    fn(oa, on, ta, tn, byref(out), byref(out_n), byref(omap), byref(omap_n), byref(omap_nn), c_int(-1),
       c_int(1), c_int(1 if remove_tool else 0), byref(ierr))
    _check(ierr, name)
    return _out_pairs(out, out_n)


def fuse(objects, tools):
    return _boolean(_g.gmshModelOccFuse, "fuse", objects, tools)


def cut(objects, tools, remove_tool=True):
    return _boolean(_g.gmshModelOccCut, "cut", objects, tools, remove_tool)


def intersect(objects, tools):
    return _boolean(_g.gmshModelOccIntersect, "intersect", objects, tools)


def fillet(volume_tags, curve_tags, radius):
    va, vn = _ints(volume_tags)
    ca, cn = _ints(curve_tags)
    ra = (c_double * 1)(radius)
    out = POINTER(c_int)()
    out_n = c_size_t()
    ierr = c_int()
    _g.gmshModelOccFillet(va, vn, ca, cn, ra, c_size_t(1), byref(out), byref(out_n), c_int(1), byref(ierr))
    _check(ierr, "fillet")
    return _out_pairs(out, out_n)


def chamfer(volume_tags, curve_tags, surface_tags, distance):
    va, vn = _ints(volume_tags)
    ca, cn = _ints(curve_tags)
    sa, sn = _ints(surface_tags)
    da = (c_double * 1)(distance)
    out = POINTER(c_int)()
    out_n = c_size_t()
    ierr = c_int()
    _g.gmshModelOccChamfer(va, vn, ca, cn, sa, sn, da, c_size_t(1), byref(out), byref(out_n), c_int(1), byref(ierr))
    _check(ierr, "chamfer")
    return _out_pairs(out, out_n)


def rotate(dim_tags, x, y, z, ax, ay, az, angle):
    a, n = _flat(dim_tags)
    ierr = c_int()
    _g.gmshModelOccRotate(a, n, *[c_double(v) for v in (x, y, z, ax, ay, az, angle)], byref(ierr))
    _check(ierr, "rotate")


def translate(dim_tags, dx, dy, dz):
    a, n = _flat(dim_tags)
    ierr = c_int()
    _g.gmshModelOccTranslate(a, n, c_double(dx), c_double(dy), c_double(dz), byref(ierr))
    _check(ierr, "translate")


def copy(dim_tags):
    a, n = _flat(dim_tags)
    out = POINTER(c_int)()
    out_n = c_size_t()
    ierr = c_int()
    _g.gmshModelOccCopy(a, n, byref(out), byref(out_n), byref(ierr))
    _check(ierr, "copy")
    return _out_pairs(out, out_n)


def mirror(dim_tags, a_, b_, c_, d_):
    a, n = _flat(dim_tags)
    ierr = c_int()
    _g.gmshModelOccMirror(a, n, c_double(a_), c_double(b_), c_double(c_), c_double(d_), byref(ierr))
    _check(ierr, "mirror")


def get_entities_in_box(xmin, ymin, zmin, xmax, ymax, zmax, dim):
    out = POINTER(c_int)()
    out_n = c_size_t()
    ierr = c_int()
    _g.gmshModelOccGetEntitiesInBoundingBox(*[c_double(v) for v in (xmin, ymin, zmin, xmax, ymax, zmax)],
                                            byref(out), byref(out_n), c_int(dim), byref(ierr))
    _check(ierr, "entities in box")
    return _out_pairs(out, out_n)


def get_boundary_curves(volume):
    a, n = _flat([volume])
    out = POINTER(c_int)()
    out_n = c_size_t()
    ierr = c_int()
    _g.gmshModelGetBoundary(a, n, byref(out), byref(out_n), c_int(0), c_int(0), c_int(1), byref(ierr))
    _check(ierr, "boundary")
    return _out_pairs(out, out_n)


def bounding_box(dim, tag):
    vals = [c_double() for _ in range(6)]
    ierr = c_int()
    _g.gmshModelOccGetBoundingBox(c_int(dim), c_int(tag), *[byref(v) for v in vals], byref(ierr))
    _check(ierr, "bounding box")
    return [v.value for v in vals]


def remove_all_duplicates():
    ierr = c_int()
    _g.gmshModelOccRemoveAllDuplicates(byref(ierr))


def synchronize():
    ierr = c_int()
    _g.gmshModelOccSynchronize(byref(ierr))
    _check(ierr, "synchronize")


def write(file_name):
    ierr = c_int()
    _g.gmshWrite(c_char_p(file_name.encode()), byref(ierr))
    _check(ierr, "write")


def finalize():
    ierr = c_int()
    _g.gmshFinalize(byref(ierr))
