"""Generate the Rust Night Gamma application icon (original artwork)."""
from pathlib import Path
import math
import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageChops, ImageFont

OUT = Path(__file__).resolve().parent
W = 1024

# ---------------------------------------------------------------------------
# Helpers
# ---------------------------------------------------------------------------
def rounded_mask(size, inset, radius):
    m = Image.new("L", (size, size), 0)
    d = ImageDraw.Draw(m)
    d.rounded_rectangle((inset, inset, size - inset, size - inset), radius=radius, fill=255)
    return m


def lerp(c1, c2, t):
    c1 = np.array(c1, dtype=np.float32)
    c2 = np.array(c2, dtype=np.float32)
    return c1 * (1.0 - t) + c2 * t


def four_point_star(draw, cx, cy, long_r, short_r, fill):
    pts = []
    for i in range(8):
        ang = -math.pi / 2 + i * math.pi / 4
        r = long_r if i % 2 == 0 else short_r
        pts.append((cx + math.cos(ang) * r, cy + math.sin(ang) * r))
    draw.polygon(pts, fill=fill)


# ---------------------------------------------------------------------------
# Background: rounded midnight-blue tile with a soft inner glow
# ---------------------------------------------------------------------------
yy, xx = np.mgrid[0:W, 0:W].astype(np.float32) / float(W)
top = np.array([6, 11, 27], dtype=np.float32)
bottom = np.array([17, 21, 52], dtype=np.float32)
bg = lerp(top[None, None, :], bottom[None, None, :], yy[..., None])
# soft glow around the moon
d2 = (xx - 0.44) ** 2 + (yy - 0.53) ** 2
glow = np.exp(-d2 / (2 * 0.29 ** 2))
bg = bg + glow[..., None] * np.array([21, 38, 70], dtype=np.float32)
# slight teal tint at lower-left
d2b = (xx - 0.22) ** 2 + (yy - 0.80) ** 2
glow2 = np.exp(-d2b / (2 * 0.26 ** 2))
bg = bg + glow2[..., None] * np.array([0, 26, 24], dtype=np.float32)
bg = np.clip(bg, 0, 255).astype(np.uint8)
bg_img = Image.fromarray(bg, "RGB").convert("RGBA")

outer_mask = rounded_mask(W, 24, 224)
img = Image.new("RGBA", (W, W), (0, 0, 0, 0))
img.paste(bg_img, (0, 0), outer_mask)

# ---------------------------------------------------------------------------
# Gradient border (teal -> indigo) to give the small icon a crisp silhouette
# ---------------------------------------------------------------------------
inner_mask = rounded_mask(W, 24 + 30, 224 - 30)
border_mask = ImageChops.subtract(outer_mask, inner_mask)
border_mask = border_mask.point(lambda a: int(a * 0.95))
t = np.clip((xx * 0.55 + yy * 0.45), 0, 1)
c_a = np.array([48, 238, 218], dtype=np.float32)   # cyan-teal
c_b = np.array([106, 122, 255], dtype=np.float32)  # periwinkle
bc = lerp(c_a[None, None, :], c_b[None, None, :], (yy * 0.75 + (1 - xx) * 0.25)[..., None])
border_rgba = np.dstack([np.clip(bc, 0, 255).astype(np.uint8), np.full((W, W), 255, dtype=np.uint8)])
border_img = Image.fromarray(border_rgba, "RGBA")
img.paste(border_img, (0, 0), border_mask)

# ---------------------------------------------------------------------------
# Warm glow behind the crescent
# ---------------------------------------------------------------------------
glow_layer = Image.new("RGBA", (W, W), (0, 0, 0, 0))
gd = ImageDraw.Draw(glow_layer)
gd.ellipse((200, 250, 740, 790), fill=(255, 178, 64, 150))
glow_layer = glow_layer.filter(ImageFilter.GaussianBlur(92))
ga = ImageChops.multiply(glow_layer.getchannel("A"), outer_mask)
glow_layer.putalpha(ga)
img = Image.alpha_composite(img, glow_layer)

# ---------------------------------------------------------------------------
# Crescent moon: big golden circle with an offset circular cut-out
# ---------------------------------------------------------------------------
outer_c = (470, 520)
outer_r = 270
cut_c = (560, 450)
cut_r = 242

moon_outer = Image.new("L", (W, W), 0)
ImageDraw.Draw(moon_outer).ellipse((outer_c[0] - outer_r, outer_c[1] - outer_r,
                                   outer_c[0] + outer_r, outer_c[1] + outer_r), fill=255)
moon_cut = Image.new("L", (W, W), 0)
ImageDraw.Draw(moon_cut).ellipse((cut_c[0] - cut_r, cut_c[1] - cut_r,
                                  cut_c[0] + cut_r, cut_c[1] + cut_r), fill=255)
moon_mask = ImageChops.subtract(moon_outer, moon_cut)

# warm cream-to-gold gradient, slightly diagonal
mt = np.clip((yy - 0.23) / 0.55 * 0.72 + (xx - 0.20) / 0.55 * 0.28, 0, 1)
m1 = np.array([255, 252, 215], dtype=np.float32)
m2 = np.array([255, 169, 44], dtype=np.float32)
mc = lerp(m1[None, None, :], m2[None, None, :], mt[..., None])
moon_img = Image.fromarray(np.dstack([np.clip(mc, 0, 255).astype(np.uint8),
                                      np.full((W, W), 255, dtype=np.uint8)]), "RGBA")
img.paste(moon_img, (0, 0), moon_mask)

# Small highlight along the thick lower-left rim of the crescent
rim = Image.new("RGBA", (W, W), (0, 0, 0, 0))
rd = ImageDraw.Draw(rim)
rd.arc((outer_c[0] - outer_r + 14, outer_c[1] - outer_r + 14,
        outer_c[0] + outer_r - 14, outer_c[1] + outer_r - 14),
       start=95, end=205, fill=(255, 246, 190, 135), width=10)
rim.putalpha(ImageChops.multiply(rim.getchannel("A"), moon_mask))
img = Image.alpha_composite(img, rim)

# ---------------------------------------------------------------------------
# Stars / sparkles: one large sparkle sits inside the hollow of the crescent
# ---------------------------------------------------------------------------
star_layer = Image.new("RGBA", (W, W), (0, 0, 0, 0))
sd = ImageDraw.Draw(star_layer)
four_point_star(sd, 663, 338, 102, 24, (255, 238, 150, 255))
four_point_star(sd, 797, 470, 44, 11, (182, 245, 233, 255))
four_point_star(sd, 345, 223, 31, 8, (250, 243, 190, 235))
# small round stars
for (sx, sy, sr, col) in [
    (260, 325, 10, (180, 230, 255, 210)),
    (783, 255, 9, (205, 244, 255, 220)),
    (842, 602, 8, (170, 236, 230, 190)),
    (230, 760, 9, (170, 229, 255, 180)),
    (770, 706, 7, (255, 231, 159, 190)),
]:
    sd.ellipse((sx - sr, sy - sr, sx + sr, sy + sr), fill=col)

# glow for stars (subtle bloom)
star_glow = Image.new("RGBA", (W, W), (0, 0, 0, 0))
sgd = ImageDraw.Draw(star_glow)
four_point_star(sgd, 663, 338, 112, 34, (255, 231, 130, 135))
sgd.ellipse((760, 433, 834, 507), fill=(150, 234, 232, 70))
star_glow = star_glow.filter(ImageFilter.GaussianBlur(24))
img = Image.alpha_composite(img, star_glow)
img = Image.alpha_composite(img, star_layer)

# ---------------------------------------------------------------------------
# Save master PNG, desktop preview, and multi-resolution Windows ICO
# ---------------------------------------------------------------------------
master = img
master.save(OUT / "icon-1024.png")

# Clean preview on a dark neutral background
PW, PH = 860, 470
preview = Image.new("RGBA", (PW, PH), (24, 25, 32, 255))
pd = ImageDraw.Draw(preview)
# subtle background diagonal
for py in range(PH):
    v = int(22 + 8 * py / PH)
    pd.line((0, py, PW, py), fill=(v, v + 1, v + 7, 255))
big = master.resize((300, 300), Image.Resampling.LANCZOS)
preview.alpha_composite(big, (44, 72))
try:
    title_font = ImageFont.truetype(r"C:\Windows\Fonts\segoeuib.ttf", 37)
    sub_font = ImageFont.truetype(r"C:\Windows\Fonts\segoeui.ttf", 21)
    small_font = ImageFont.truetype(r"C:\Windows\Fonts\segoeui.ttf", 16)
except Exception:
    title_font = sub_font = small_font = ImageFont.load_default()
pd.text((388, 88), "Rust Night Gamma", font=title_font, fill=(245, 246, 252, 255))
pd.text((389, 140), "ночной режим гаммы  ·  клавиша ъ", font=sub_font, fill=(158, 200, 214, 255))
# Desktop-size previews
sizes = [128, 64, 48, 32, 24, 16]
px = 392
for s in sizes:
    ic = master.resize((s, s), Image.Resampling.LANCZOS)
    preview.alpha_composite(ic, (px, 244 + (128 - s) // 2))
    # centre tiny captions under each preview
    label = f"{s}px"
    bbox = pd.textbbox((0, 0), label, font=small_font)
    tw = bbox[2] - bbox[0]
    pd.text((px + (s - tw) // 2, 380), label, font=small_font, fill=(160, 166, 186, 255))
    px += s + 20
pd.text((44, 416), "RustNightGamma.ico  ·  многоразмерная иконка Windows", font=small_font, fill=(160, 166, 186, 255))
preview.convert("RGB").save(OUT / "icon-preview.png")

# The ICO contains true multi-resolution frames so Explorer, taskbar and tray
# each pick a sharp version.
window_sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 192, 256]
ico_path = OUT / "RustNightGamma.ico"
master.save(ico_path, format="ICO", sizes=[(s, s) for s in window_sizes])

# Report what was written
print("Saved:", ico_path, ico_path.stat().st_size, "bytes")
with Image.open(ico_path) as ico:
    print("ICO frames:", sorted(ico.ico.sizes()))
print("Preview:", OUT / "icon-preview.png")
