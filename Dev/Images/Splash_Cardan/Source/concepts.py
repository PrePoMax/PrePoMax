import json
import os
import sys
from PIL import Image
from preview import model_only
from compose import splash_image, as_shown

S = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(S, "concepts")
os.makedirs(OUT, exist_ok=True)
specs = json.loads(sys.argv[1])
sheet_name = sys.argv[2] if len(sys.argv) > 2 else "sheet.png"
rows = []
for spec in specs:
    src = os.path.join(S, spec["src"])
    m = model_only(src) if not spec.get("crop_done") else Image.open(src).convert("RGBA")
    roll = spec.get("roll", 0)
    if roll:
        m = m.rotate(roll, resample=Image.BICUBIC, expand=True)
        m = m.crop(m.getbbox())
    box = tuple(spec.get("box", (8, 58, 592, 262)))
    res = splash_image(m, box, spec.get("place"))
    tag = spec["tag"]
    res.save(os.path.join(OUT, tag + "_resource.png"))
    a, b = as_shown(res, False).convert("RGB"), as_shown(res, True).convert("RGB")
    a.save(os.path.join(OUT, tag + "_splash.png"))
    b.save(os.path.join(OUT, tag + "_about.png"))
    rows.append((a, b))
sheet = Image.new("RGB", (1220, 430 * len(rows)), (190, 190, 190))
for i, (a, b) in enumerate(rows):
    sheet.paste(a, (0, i * 430))
    sheet.paste(b, (620, i * 430))
sheet.save(os.path.join(OUT, sheet_name))
