import base64
import io
import re
import sys
from PIL import Image, ImageDraw, ImageFont
from preview import model_only

REPO = r"C:\Pc\Programiranje\PrePoMax\PrePoMax v3.0.n dev\PrePoMax"
FONTS = r"C:\Windows\Fonts"


def logo():
    text = open(REPO + r"\Forms\FrmSplash.resx", encoding="utf-8").read()
    m = re.search(r'name="panel1.BackgroundImage".*?<value>(.*?)</value>', text, re.S)
    return Image.open(io.BytesIO(base64.b64decode("".join(m.group(1).split())))).convert("RGBA")


def band():
    return Image.open(REPO + r"\Resources\Splash_01.png").convert("RGBA").crop((0, 0, 600, 52))


def fit(model, box):
    x0, y0, x1, y1 = box
    s = min((x1 - x0) / model.size[0], (y1 - y0) / model.size[1])
    m = model.resize((max(1, int(model.size[0] * s)), max(1, int(model.size[1] * s))), Image.LANCZOS)
    return m, (x0 + (x1 - x0 - m.size[0]) // 2, y0 + (y1 - y0 - m.size[1]) // 2)


def splash_image(model, box=(8, 58, 592, 262), place=None):
    img = Image.new("RGBA", (600, 270), (255, 255, 255, 0))
    if place:
        x, y, w = place
        m = model.resize((w, int(model.size[1] * w / model.size[0])), Image.LANCZOS)
        layer = Image.new("RGBA", (600, 270), (0, 0, 0, 0))
        layer.paste(m, (x, y), m)
        img.alpha_composite(layer)
    else:
        m, pos = fit(model, box)
        img.alpha_composite(m, pos)
    img.alpha_composite(band(), (0, 0))
    return img


def as_shown(resource, about):
    h = 420 if about else 280
    win = Image.new("RGBA", (600, h), (255, 255, 255, 255))
    win.alpha_composite(resource, (0, 0))
    win.alpha_composite(logo(), (12, 10))
    d = ImageDraw.Draw(win)
    title = ImageFont.truetype(FONTS + r"\seguibl.ttf", 37)
    d.text((44, 21), "PrePoMax v3.0.0", font=title, fill=(0, 0, 0), anchor="lm")
    small = ImageFont.truetype(FONTS + r"\segoeui.ttf", 15)
    big = ImageFont.truetype(FONTS + r"\segoeui.ttf", 21)
    if about:
        link = (0, 102, 204)
        d.text((313, 53), "Copyright \u00a9 2016-2026 Matej Borovin\u0161ek", font=small, fill=(0, 0, 0))
        d.text((6, 202), "PrePoMax", font=small, fill=link)
        w = d.textlength("PrePoMax ", font=small)
        d.text((6 + w, 202), "is a graphical pre and post-", font=small, fill=(0, 0, 0))
        d.text((6, 222), "processor for the free CalculiX FEM", font=small, fill=(0, 0, 0))
        d.text((6, 242), "solver on Windows platform.", font=small, fill=(0, 0, 0))
        d.rectangle((0, 265, 599, 279), fill=(6, 176, 37))
        d.text((6, 285), "Sponsors", font=big, fill=(0, 0, 0))
        d.text((7, 318), "KIMM - Korean Institute of Machinery & Materials", font=small, fill=link)
        d.text((7, 338), "SmartDO - Smart Design Optimization", font=small, fill=link)
        d.text((6, 368), "Technology Contributors", font=big, fill=(0, 0, 0))
        d.text((7, 400), "Capgemini NL \u2014 Bidirectional Mesh Converter", font=small, fill=link)
        d.text((545, 400), "Close", font=small, fill=link)
    else:
        d.rectangle((0, 265, 599, 279), fill=(230, 230, 230))
        d.rectangle((180, 266, 300, 278), fill=(6, 176, 37))
    return win


if __name__ == "__main__":
    src, prefix = sys.argv[1], sys.argv[2]
    box = tuple(int(v) for v in sys.argv[3].split(",")) if len(sys.argv) > 3 else (8, 58, 592, 262)
    model = model_only(src) if not src.endswith("_crop.png") else Image.open(src).convert("RGBA")
    res = splash_image(model, box)
    res.save(prefix + "_resource.png")
    as_shown(res, False).convert("RGB").save(prefix + "_splash.png")
    as_shown(res, True).convert("RGB").save(prefix + "_about.png")
