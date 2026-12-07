import sys
import numpy as np
from PIL import Image
from collections import deque


def model_only(path):
    im = Image.open(path).convert("RGBA")
    arr = np.array(im)
    f = 6
    h, w = arr.shape[0] // f, arr.shape[1] // f
    small = arr[:h * f, :w * f, 3].reshape(h, f, w, f).max(axis=(1, 3)) > 0
    lab = np.zeros((h, w), int)
    best, best_n, cur = 0, 0, 0
    for y0 in range(h):
        for x0 in range(w):
            if small[y0, x0] and not lab[y0, x0]:
                cur += 1
                q = deque([(y0, x0)])
                lab[y0, x0] = cur
                n = 0
                while q:
                    y, x = q.popleft()
                    n += 1
                    for dy in (-1, 0, 1):
                        for dx in (-1, 0, 1):
                            yy, xx = y + dy, x + dx
                            if 0 <= yy < h and 0 <= xx < w and small[yy, xx] and not lab[yy, xx]:
                                lab[yy, xx] = cur
                                q.append((yy, xx))
                if n > best_n:
                    best, best_n = cur, n
    keep = np.kron(lab == best, np.ones((f, f), bool))
    full = np.zeros(arr.shape[:2], bool)
    full[:keep.shape[0], :keep.shape[1]] = keep
    arr[~full] = 0
    out = Image.fromarray(arr)
    return out.crop(out.getbbox())


if __name__ == "__main__":
    src, dst = sys.argv[1], sys.argv[2]
    width = int(sys.argv[3]) if len(sys.argv) > 3 else 1200
    m = model_only(src)
    bg = Image.new("RGBA", m.size, (255, 255, 255, 255))
    bg.alpha_composite(m)
    scale = width / m.size[0]
    bg.convert("RGB").resize((width, int(m.size[1] * scale)), Image.LANCZOS).save(dst)
    print(m.size)
