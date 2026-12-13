"""Generate the starry indigo rounded badge application icon for Xiaosiyou."""
from collections import deque
import math
import os
import random
import numpy as np
from PIL import Image, ImageDraw, ImageFilter


def cutout_character(src_path):
    """Remove cyan backdrop with edge smoothing and cyan despill."""
    rgba = np.array(Image.open(src_path).convert("RGBA"), dtype=np.float32)
    h, w, _ = rgba.shape
    rgb = rgba[:, :, :3]
    bg = np.array([6.0, 247.0, 252.0], dtype=np.float32)
    dist = np.sqrt(np.sum((rgb - bg) ** 2, axis=2))

    # Identify pure cyan pixels reachable from borders + enclosed cyan pockets.
    is_cyan_core = dist < 95.0
    visited = np.zeros((h, w), dtype=bool)
    q = deque()
    for x in range(w):
        if is_cyan_core[0, x]:
            visited[0, x] = True
            q.append((0, x))
        if is_cyan_core[h - 1, x]:
            visited[h - 1, x] = True
            q.append((h - 1, x))
    for y in range(h):
        if is_cyan_core[y, 0] and not visited[y, 0]:
            visited[y, 0] = True
            q.append((y, 0))
        if is_cyan_core[y, w - 1] and not visited[y, w - 1]:
            visited[y, w - 1] = True
            q.append((y, w - 1))

    while q:
        cy, cx = q.popleft()
        for ny, nx in ((cy - 1, cx), (cy + 1, cx), (cy, cx - 1), (cy, cx + 1)):
            if 0 <= ny < h and 0 <= nx < w and not visited[ny, nx] and is_cyan_core[ny, nx]:
                visited[ny, nx] = True
                q.append((ny, nx))

    # Catch tight enclosed pure-cyan gaps (e.g. between arm and hair/skirt).
    pocket = (rgb[:, :, 0] < 45.0) & (rgb[:, :, 1] > 210.0) & (rgb[:, :, 2] > 215.0)
    bg_seed = visited | pocket

    # Expand 2px band around background seed to compute soft alpha & despill.
    dil1 = np.zeros((h, w), dtype=bool)
    dil2 = np.zeros((h, w), dtype=bool)
    for dy in (-1, 0, 1):
        for dx in (-1, 0, 1):
            ys = slice(max(0, dy), h + min(0, dy))
            xs = slice(max(0, dx), w + min(0, dx))
            yd = slice(max(0, -dy), h - max(0, dy))
            xd = slice(max(0, -dx), w - max(0, dx))
            dil1[yd, xd] |= bg_seed[ys, xs]
    for dy in (-2, -1, 0, 1, 2):
        for dx in (-2, -1, 0, 1, 2):
            ys = slice(max(0, dy), h + min(0, dy))
            xs = slice(max(0, dx), w + min(0, dx))
            yd = slice(max(0, -dy), h - max(0, dy))
            xd = slice(max(0, -dx), w - max(0, dx))
            dil2[yd, xd] |= bg_seed[ys, xs]

    alpha = np.full((h, w), 255.0, dtype=np.float32)
    alpha[bg_seed] = 0.0

    edge_band = dil2 & (~bg_seed)
    t = np.clip((dist - 88.0) / 105.0, 0.0, 1.0)
    smooth = t * t * (3.0 - 2.0 * t)
    alpha[edge_band] = np.where(dil1[edge_band], smooth[edge_band] * 255.0, np.maximum(140.0, smooth[edge_band] * 255.0))

    # Despill cyan contamination on boundary pixels so dark navy edges look natural.
    r = rgba[:, :, 0]
    g = rgba[:, :, 1]
    b = rgba[:, :, 2]
    cyan_excess = np.maximum(0.0, np.minimum(g, b) - r)
    despill_mask = edge_band & (cyan_excess > 18.0)
    # Shift green/blue excess down toward warm neutral / hair tone while preserving luminance slightly.
    spill_amt = np.clip((cyan_excess - 18.0) / 140.0, 0.0, 1.0)
    target_luma = r * 0.65 + 24.0
    g[despill_mask] = g[despill_mask] * (1.0 - 0.85 * spill_amt[despill_mask]) + target_luma[despill_mask] * (0.85 * spill_amt[despill_mask])
    b[despill_mask] = b[despill_mask] * (1.0 - 0.85 * spill_amt[despill_mask]) + target_luma[despill_mask] * (0.85 * spill_amt[despill_mask])

    rgba[:, :, 0] = np.clip(r, 0, 255)
    rgba[:, :, 1] = np.clip(g, 0, 255)
    rgba[:, :, 2] = np.clip(b, 0, 255)
    rgba[:, :, 3] = np.clip(alpha, 0, 255)
    return Image.fromarray(rgba.astype(np.uint8), mode="RGBA")


def draw_star(draw, cx, cy, r_outer, r_inner, color, points=4):
    """Draw a crisp 4-point sparkle or star."""
    pts = []
    for i in range(points * 2):
        angle = -math.pi / 2 + i * math.pi / points
        rad = r_outer if i % 2 == 0 else r_inner
        pts.append((cx + math.cos(angle) * rad, cy + math.sin(angle) * rad))
    draw.polygon(pts, fill=color)


def build_badge(char_img):
    """Compose the 1024x1024 starry indigo rounded badge with bust close-up."""
    S = 1024
    # Locate tight character foreground bounds.
    arr = np.array(char_img)
    ys, xs = np.where(arr[:, :, 3] > 20)
    x0, x1 = int(xs.min()), int(xs.max())
    y0, y1 = int(ys.min()), int(ys.max())
    fg_w = x1 - x0
    fg_h = y1 - y0
    cx = (x0 + x1) * 0.5

    # Crop bust/head-and-shoulders close-up: ahoge down to chest ribbon/collar.
    crop_h = int(fg_h * 0.66)
    crop_w = crop_h
    cy_top = max(0, y0 - 22)
    cx_left = int(cx - crop_w * 0.5)
    bust = char_img.crop((cx_left, cy_top, cx_left + crop_w, cy_top + crop_h))

    # Badge geometry (leaves tiny headroom above for ahoge pop-out & drop shadow below).
    left, top, right, bottom = 52, 68, S - 52, S - 44
    radius = 216

    # 1) Rounded badge mask + shadow base.
    badge_mask = Image.new("L", (S, S), 0)
    ImageDraw.Draw(badge_mask).rounded_rectangle([left, top, right, bottom], radius=radius, fill=255)

    shadow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    shadow_draw = ImageDraw.Draw(shadow)
    shadow_draw.rounded_rectangle([left, top + 14, right, bottom + 14], radius=radius, fill=(8, 10, 28, 130))
    shadow = shadow.filter(ImageFilter.GaussianBlur(22))

    # 2) Diagonal starry indigo-violet sky gradient.
    yy, xx = np.mgrid[0:S, 0:S].astype(np.float32)
    t_diag = np.clip(((xx - left) / (right - left) * 0.45 + (yy - top) / (bottom - top) * 0.55), 0.0, 1.0)
    # Stop 0: #141936 (20,25,54) -> Stop 0.55: #1D244D (29,36,77) -> Stop 1.0: #2C2559 (44,37,89)
    sky = np.zeros((S, S, 4), dtype=np.float32)
    t1 = np.clip(t_diag / 0.55, 0.0, 1.0)
    t2 = np.clip((t_diag - 0.55) / 0.45, 0.0, 1.0)
    r_sky = np.where(t_diag <= 0.55, 20.0 + 9.0 * t1, 29.0 + 15.0 * t2)
    g_sky = np.where(t_diag <= 0.55, 25.0 + 11.0 * t1, 36.0 + 1.0 * t2)
    b_sky = np.where(t_diag <= 0.55, 54.0 + 23.0 * t1, 77.0 + 12.0 * t2)

    # Radial moonlight + subtle warm apricot glow behind character center.
    hx, hy = S * 0.50, S * 0.48
    dist_h = np.sqrt(((xx - hx) / 360.0) ** 2 + ((yy - hy) / 360.0) ** 2)
    moon_glow = np.exp(-dist_h * dist_h * 1.45)
    apricot_dist = np.sqrt(((xx - S * 0.56) / 240.0) ** 2 + ((yy - S * 0.46) / 220.0) ** 2)
    warm_glow = np.exp(-apricot_dist * apricot_dist * 1.8)

    r_sky += moon_glow * (89.0 - 29.0) * 0.72 + warm_glow * 46.0
    g_sky += moon_glow * (93.0 - 36.0) * 0.72 + warm_glow * 34.0
    b_sky += moon_glow * (158.0 - 77.0) * 0.72 + warm_glow * 18.0

    sky[:, :, 0] = np.clip(r_sky, 0, 255)
    sky[:, :, 1] = np.clip(g_sky, 0, 255)
    sky[:, :, 2] = np.clip(b_sky, 0, 255)
    sky[:, :, 3] = 255.0

    sky_img = Image.fromarray(sky.astype(np.uint8), mode="RGBA")

    # Apply star dust + crescent moon + 4-point sparkles inside badge sky.
    star_layer = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    sd = ImageDraw.Draw(star_layer)
    rng = random.Random(2026)
    for _ in range(38):
        sx = rng.randint(left + 40, right - 40)
        sy = rng.randint(top + 40, bottom - 40)
        sr = rng.uniform(1.6, 3.8)
        sa = rng.randint(95, 210)
        sd.ellipse([sx - sr, sy - sr, sx + sr, sy + sr], fill=(215, 228, 255, sa))

    # Crescent moon at upper-left.
    moon = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    md = ImageDraw.Draw(moon)
    mcx, mcy, mr = left + 148, top + 144, 58
    md.ellipse([mcx - mr, mcy - mr, mcx + mr, mcy + mr], fill=(248, 223, 166, 245))
    md.ellipse([mcx - mr + 28, mcy - mr - 16, mcx + mr + 24, mcy + mr - 20], fill=(0, 0, 0, 0))
    star_layer = Image.alpha_composite(star_layer, moon)

    # Prominent 4-point sparkles.
    sd = ImageDraw.Draw(star_layer)
    draw_star(sd, right - 140, top + 140, 28, 7, (255, 240, 196, 245))
    draw_star(sd, right - 195, top + 205, 14, 3.5, (196, 216, 255, 220))
    draw_star(sd, left + 128, top + 285, 18, 4.5, (255, 240, 196, 230))
    draw_star(sd, right - 120, bottom - 260, 16, 4.0, (196, 216, 255, 200))
    draw_star(sd, left + 225, top + 108, 12, 3.0, (255, 240, 196, 210))

    sky_img = Image.alpha_composite(sky_img, star_layer)

    # Inner subtle warm-gold frame and outer glass specular border.
    frame_draw = ImageDraw.Draw(sky_img)
    frame_draw.rounded_rectangle(
        [left + 16, top + 16, right - 16, bottom - 16],
        radius=radius - 16,
        outline=(232, 198, 136, 160),
        width=6,
    )
    frame_draw.rounded_rectangle(
        [left + 2, top + 2, right - 2, bottom - 2],
        radius=radius - 2,
        outline=(195, 208, 255, 90),
        width=4,
    )

    # Mask sky + frame cleanly to badge rounded square.
    clipped_sky = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    clipped_sky.paste(sky_img, (0, 0), badge_mask)

    canvas = Image.alpha_composite(shadow, clipped_sky)

    # 3) Scale and composite Xiaosiyou bust: collar/ribbon anchored cleanly at bottom, ahoge rising near top border!
    target_w = int((right - left) * 0.90)
    target_h = int(target_w * (bust.height / float(bust.width)))
    bust_resized = bust.resize((target_w, target_h), Image.LANCZOS)

    char_layer = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    paste_x = (S - target_w) // 2 + 4
    paste_y = bottom - target_h + 18
    char_layer.paste(bust_resized, (paste_x, paste_y), bust_resized)

    # Build pop-out mask: inside badge everywhere below top+190, plus above top for ahoge!
    pop_mask = Image.new("L", (S, S), 0)
    pm_draw = ImageDraw.Draw(pop_mask)
    pm_draw.rectangle([left + 40, 0, right - 40, top + 240], fill=255)
    char_clip = Image.fromarray(np.maximum(np.array(badge_mask), np.array(pop_mask)), mode="L")

    char_clipped = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    char_clipped.paste(char_layer, (0, 0), char_clip)

    # Soft dark rim shadow behind character on badge for extra pop.
    char_shadow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    alpha_ch = char_clipped.split()[3]
    dark_sil = Image.new("RGBA", (S, S), (8, 10, 26, 110))
    char_shadow.paste(dark_sil, (0, 12), alpha_ch)
    char_shadow = char_shadow.filter(ImageFilter.GaussianBlur(14))
    shadow_masked = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    shadow_masked.paste(char_shadow, (0, 0), badge_mask)

    canvas = Image.alpha_composite(canvas, shadow_masked)
    canvas = Image.alpha_composite(canvas, char_clipped)
    return canvas


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    src = os.path.normpath(os.path.join(here, "..", "references", "canonical-base.png"))
    ico_path = os.path.join(here, "Xiaosiyou.ico")

    char_img = cutout_character(src)
    master = build_badge(char_img)

    sizes = [256, 128, 64, 48, 32, 24, 16]
    # Save multi-size ICO explicitly providing resized frames for maximum crispness.
    frames = [master.resize((sz, sz), Image.LANCZOS) for sz in sizes]
    frames[0].save(
        ico_path,
        format="ICO",
        sizes=[(sz, sz) for sz in sizes],
        append_images=frames[1:],
    )

    # Save inspection contact sheet into conversation scratch directory if present.
    scratch_dir = r"C:\Users\a1852\.gemini\antigravity\brain\0bf3a76c-81c8-4c2c-84f7-9307a84d0ca1\scratch"
    os.makedirs(scratch_dir, exist_ok=True)
    preview_path = os.path.join(scratch_dir, "icon_preview.png")

    strip = Image.new("RGBA", (540, 300), (242, 240, 235, 255))
    # Dark right panel so contrast is tested on both light & dark desktop wallpapers.
    ImageDraw.Draw(strip).rectangle([270, 0, 540, 300], fill=(24, 26, 36, 255))
    big = master.resize((220, 220), Image.LANCZOS)
    strip.paste(big, (25, 40), big)
    strip.paste(master.resize((64, 64), Image.LANCZOS), (295, 48), master.resize((64, 64), Image.LANCZOS))
    strip.paste(master.resize((48, 48), Image.LANCZOS), (378, 56), master.resize((48, 48), Image.LANCZOS))
    strip.paste(master.resize((32, 32), Image.LANCZOS), (444, 64), master.resize((32, 32), Image.LANCZOS))
    strip.paste(master.resize((16, 16), Image.LANCZOS), (492, 72), master.resize((16, 16), Image.LANCZOS))
    # Also place another 220px big badge on dark right bottom half.
    med = master.resize((150, 150), Image.LANCZOS)
    strip.paste(med, (330, 130), med)
    strip.save(preview_path, "PNG")

    check = Image.open(ico_path)
    print("ICO saved:", ico_path, "sizes=", check.info.get("sizes"))
    print("Preview saved:", preview_path)


if __name__ == "__main__":
    main()
