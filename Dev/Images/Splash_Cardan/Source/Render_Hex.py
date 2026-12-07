#PrePoMax Python Script
import os

OUT = os.environ["SPLASH_OUT"]
CAD = os.environ["SPLASH_CAD"]
SIZE = float(os.environ.get("SPLASH_SIZE", "3"))
TET_SIZE = float(os.environ.get("SPLASH_TET_SIZE", str(SIZE)))
VIEWS = [v.split(":") for v in os.environ.get("SPLASH_VIEWS", "Front:35:30").split(";")]
MAG = int(os.environ.get("SPLASH_MAG", "3"))


def log(text):
    with open(os.path.join(OUT, "hex.log"), "a") as f:
        f.write(str(text) + "\n")


def names():
    return set(pmx.model.geometry.parts.get_names())


groups = [("a_shaft", names())]
for file_name in ["a_yoke.brep", "a_sleeves.brep", "b_rest.brep"]:
    before = names()
    pmx.import_file(os.path.join(CAD, file_name))
    groups.append((file_name[:-5], names() - before))
log("groups " + str(groups))

items = pmx.model.mesh.setup_items
for group, members in groups:
    compounds = sorted(n for n in members if n.startswith("Compound"))
    targets = compounds if compounds else sorted(members)
    for name in targets:
        part = pmx.model.geometry.parts[name]
        selection = pmx.create.selection_by_ids('geometry', 'geometry', 'parts', [part.id])
        hex_part = group.startswith("a_")
        items.add_meshing_parameters("Size_" + name, selection, max_size=SIZE if hex_part else TET_SIZE,
                                     min_size=(SIZE if hex_part else TET_SIZE) / 4)
        if hex_part:
            try:
                items.add_sweep_mesh("Sweep_" + name, selection)
            except Exception as ex:
                log("no sweep item for %s: %s" % (name, str(ex)[0:300]))
        try:
            pmx.model.mesh.generate(name)
            log("meshed %s (%s)" % (name, group))
        except Exception as ex:
            log("mesh failed %s: %s" % (name, str(ex)[0:400]))

SCHEMES = {
    "same": {"a": [160, 178, 200], "b": [160, 178, 200], "spider": [214, 170, 60], "sleeves": [190, 112, 80]},
    "split": {"a": [150, 180, 215], "b": [222, 205, 160], "spider": [214, 170, 60], "sleeves": [140, 140, 150]},
}
group_of = {}
for group, members in groups:
    for n in members:
        group_of[n] = group
role = {}
for part in pmx.model.parts:
    g = group_of.get(part.name, "")
    box = part.get_bounding_box()
    if g in ("a_shaft", "a_yoke"):
        role[part.name] = "a"
    elif g == "a_sleeves":
        role[part.name] = "sleeves"
    elif box[1] > 150:
        role[part.name] = "b"
    elif box[2] < -30 and box[3] > 30 and box[4] < -30 and box[5] > 30:
        role[part.name] = "spider"
    else:
        role[part.name] = "sleeves"
log("roles " + str(role))
pmx.view.current = 'femodel'
for scheme, colors in sorted(SCHEMES.items()):
    for r, color in colors.items():
        names_r = [n for n, v in role.items() if v == r]
        if names_r:
            pmx.model.parts.set_color(names_r, color)
    for orientation, az, el in VIEWS:
        pmx.view.set_orientation(orientation)
        pmx.view.rotate(float(az), float(el))
        pmx.view.zoom_to_fit()
        tag = "%s_%s_%s_%s" % (scheme, orientation, az, el)
        pmx.view.save_image(os.path.join(OUT, "hexmesh_" + tag + ".png"), True, MAG)
        log("view " + tag + " " + ",".join(repr(v) for v in pmx.view.get_parameters()))
pmx.save(os.path.join(OUT, "cardan_hex.pmx"))
log("done")
