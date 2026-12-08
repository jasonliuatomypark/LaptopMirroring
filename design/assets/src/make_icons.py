"""產生系統匣圖示（4 狀態 × 4 尺寸 × 淺/深色工作列）與 App icon。
用法：python design/assets/src/make_icons.py   （需要 Pillow）
輸出：design/assets/tray/、design/assets/app/、design/mockups/png/icons-preview.png
"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]          # design/assets
SS = 16                                               # 超取樣倍數
TRAY_SIZES = [16, 20, 24, 32]
APP_SIZES = [16, 20, 24, 32, 40, 48, 64, 256]

THEMES = {
    # 淺色工作列 → 深色圖示；深色工作列 → 白色圖示
    "light": dict(glyph=(32, 32, 32, 255), ok=(15, 123, 15), warn=(247, 181, 0), err=(196, 43, 28)),
    "dark":  dict(glyph=(255, 255, 255, 255), ok=(108, 203, 95), warn=(252, 225, 0), err=(232, 72, 86)),
}
STATES = ["idle", "mirroring", "warning", "error"]


def _inset_triangle(pts, s):
    """把三角形各邊往內推 s，回傳內三角形頂點（做空心描邊用）。"""
    import math
    (ax, ay), (bx, by), (cx, cy) = pts
    # 確保逆/順時針一致：用重心判斷內側
    gx, gy = (ax + bx + cx) / 3, (ay + by + cy) / 3
    lines = []
    for (x0, y0), (x1, y1) in [((ax, ay), (bx, by)), ((bx, by), (cx, cy)), ((cx, cy), (ax, ay))]:
        dx, dy = x1 - x0, y1 - y0
        L = math.hypot(dx, dy)
        nx, ny = -dy / L, dx / L
        if (gx - x0) * nx + (gy - y0) * ny < 0:
            nx, ny = -nx, -ny
        lines.append((x0 + nx * s, y0 + ny * s, dx, dy))
    def inter(l1, l2):
        x1, y1, dx1, dy1 = l1; x2, y2, dx2, dy2 = l2
        den = dx1 * dy2 - dy1 * dx2
        t = ((x2 - x1) * dy2 - (y2 - y1) * dx2) / den
        return (x1 + t * dx1, y1 + t * dy1)
    return [inter(lines[2], lines[0]), inter(lines[0], lines[1]), inter(lines[1], lines[2])]


def glyph(d: ImageDraw.ImageDraw, n: float, ox: float, oy: float, color, stroke_px: float, axis: bool, k: float = SS, ghost=None):
    """鏡像符號（像素對齊版）：◀|▷ 左實心三角形（真實）、右空心三角形（倒影），尖端朝外，
    中間間隙＝鏡面（32px 以上加虛線）。n = 圖示邊長（px），k = 超取樣倍數。"""
    aw = max(2, round(n / 24))                               # 虛線鏡面寬（px）
    g = 2 if n <= 24 else max(4, 2 * round(n * 0.05)) + (aw if axis else 0)   # 兩三角形間隙（px）
    top = round(n * 0.16); bot = n - top; mid = n / 2
    side = round(n * 0.04)
    a = n / 2 - g / 2; b = n / 2 + g / 2
    P = lambda x, y: (ox + x * k, oy + y * k)
    left = [P(a, top), P(a, bot), P(side, mid)]
    right = [P(b, top), P(b, bot), P(n - side, mid)]
    d.polygon(left, fill=color)
    if ghost is not None:                                     # 小尺寸 App icon：倒影改半透明實心，避免空心描邊糊掉
        d.polygon(right, fill=ghost)
    else:
        d.polygon(right, fill=color)
        d.polygon(_inset_triangle(right, stroke_px * k), fill=(0, 0, 0, 0))
    if axis:                                                  # 虛線鏡面：寬 aw、線段 aw、間隔 aw
        x0 = n / 2 - aw / 2
        y = round(n * 0.06)
        while y + aw <= n - round(n * 0.06):
            d.rectangle([ox + x0 * k, oy + y * k, ox + (x0 + aw) * k - 1, oy + (y + aw) * k - 1], fill=color)
            y += aw * 2


def badge(img: Image.Image, state: str, size: int, th: dict):
    if state == "idle":
        return img
    S = img.width
    D = round(size * (0.5 if size <= 20 else 0.47)) * SS   # 徽章直徑
    ring = max(1, round(size / 16)) * SS                    # 透明挖空環
    x1, y1 = S, S
    x0, y0 = S - D, S - D
    # 挖空
    mask = Image.new("L", img.size, 0)
    ImageDraw.Draw(mask).ellipse([x0 - ring, y0 - ring, x1 + ring, y1 + ring], fill=255)
    clear = Image.new("RGBA", img.size, (0, 0, 0, 0))
    img = Image.composite(clear, img, mask)
    d = ImageDraw.Draw(img)
    if state == "mirroring":
        d.ellipse([x0, y0, x1 - 1, y1 - 1], fill=th["ok"] + (255,))
    elif state == "warning":
        tri = [(x0 + D / 2, y0), (x1, y1 - SS * 0.5), (x0, y1 - SS * 0.5)]
        d.polygon(tri, fill=th["warn"] + (255,))
        bw = max(SS, D * 0.14)
        cx = x0 + D / 2
        d.rectangle([cx - bw / 2, y0 + D * 0.32, cx + bw / 2, y0 + D * 0.62], fill=(26, 26, 26, 255))
        d.rectangle([cx - bw / 2, y0 + D * 0.72, cx + bw / 2, y0 + D * 0.72 + bw], fill=(26, 26, 26, 255))
    elif state == "error":
        d.ellipse([x0, y0, x1 - 1, y1 - 1], fill=th["err"] + (255,))
        m = D * 0.31
        lw = max(SS, round(D * 0.11))
        d.line([(x0 + m, y0 + m), (x1 - m, y1 - m)], fill=(255, 255, 255, 255), width=lw)
        d.line([(x1 - m, y0 + m), (x0 + m, y1 - m)], fill=(255, 255, 255, 255), width=lw)
    return img


def tray_icon(state: str, size: int, theme: str) -> Image.Image:
    th = THEMES[theme]
    S = size * SS
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    stroke = 1.0 if size <= 24 else 1.5
    glyph(d, size, 0, 0, th["glyph"], stroke, axis=size >= 32)
    img = badge(img, state, size, th)
    return img.resize((size, size), Image.LANCZOS)


def app_icon(size: int) -> Image.Image:
    S = size * SS
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    # 漸層圓角方塊
    grad = Image.new("RGBA", (S, S))
    gd = ImageDraw.Draw(grad)
    c0, c1 = (43, 136, 216), (15, 76, 138)
    for i in range(S * 2):
        t = i / (S * 2 - 1)
        col = tuple(round(a + (b - a) * t) for a, b in zip(c0, c1)) + (255,)
        gd.line([(i, 0), (0, i)], fill=col, width=2)
    m = S * (0.0 if size <= 24 else 0.06)
    r = S * 0.22
    mask = Image.new("L", (S, S), 0)
    ImageDraw.Draw(mask).rounded_rectangle([m, m, S - m - 1, S - m - 1], radius=r, fill=255)
    img.paste(grad, (0, 0), mask)
    layer = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    inner = S - 2 * m
    pad = inner * (0.13 if size <= 32 else 0.18)
    gs = (inner - 2 * pad) / SS                               # 符號邊長（px）
    stroke = 1.0 if size <= 32 else size / 24
    glyph(d, gs, m + pad, m + pad, (255, 255, 255, 255), stroke, axis=size >= 48,
          ghost=(255, 255, 255, 140) if size <= 32 else None)
    img = Image.alpha_composite(img, layer)
    return img.resize((size, size), Image.LANCZOS)


def save_ico(path: Path, imgs):
    imgs = sorted(imgs, key=lambda i: i.width, reverse=True)
    imgs[0].save(path, format="ICO", sizes=[(i.width, i.height) for i in imgs], append_images=imgs[1:])


def main():
    tray_dir = ROOT / "tray"
    for theme in THEMES:
        out = tray_dir / theme
        out.mkdir(parents=True, exist_ok=True)
        for st in STATES:
            imgs = []
            for sz in TRAY_SIZES:
                im = tray_icon(st, sz, theme)
                im.save(out / f"tray-{st}-{sz}.png")
                imgs.append(im)
            save_ico(out / f"tray-{st}.ico", imgs)
    app_dir = ROOT / "app"
    app_dir.mkdir(parents=True, exist_ok=True)
    imgs = []
    for sz in APP_SIZES:
        im = app_icon(sz)
        im.save(app_dir / f"AppIcon-{sz}.png")
        imgs.append(im)
    save_ico(app_dir / "AppIcon.ico", imgs)

    # 預覽圖：淺/深色工作列，1x 與 4x 放大
    bgs = {"light": (238, 238, 238), "dark": (32, 32, 32)}
    W, H = 1760, 640
    pv = Image.new("RGB", (W, H), (250, 250, 250))
    d = ImageDraw.Draw(pv)
    try:
        f = ImageFont.truetype("msjh.ttc", 14)
    except OSError:
        f = ImageFont.load_default()
    y = 10
    for theme in THEMES:
        d.text((10, y), f"{'淺色' if theme=='light' else '深色'}工作列", fill=(0, 0, 0), font=f)
        y += 22
        d.rectangle([0, y, W, y + 200], fill=bgs[theme])
        x = 20
        for st in STATES:
            for sz in TRAY_SIZES:
                im = tray_icon(st, sz, theme)
                big = im.resize((sz * 4, sz * 4), Image.NEAREST)
                pv.paste(big, (x, y + 16), big)
                pv.paste(im, (x, y + 160), im)
                x += sz * 4 + 12
            x += 18
        y += 215
    x = 20
    d.text((10, y), "App icon", fill=(0, 0, 0), font=f)
    for sz in APP_SIZES[:-1]:
        im = app_icon(sz)
        pv.paste(im, (x, y + 24 + (96 - sz)), im)
        x += sz + 20
    im = app_icon(256).resize((96, 96), Image.LANCZOS)
    pv.paste(im, (x, y + 24 - 8), im)
    pv.save(ROOT.parent / "mockups" / "png" / "icons-preview.png")


if __name__ == "__main__":
    main()
