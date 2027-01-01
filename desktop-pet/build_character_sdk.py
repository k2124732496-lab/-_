"""生成小丝侑第三方完整角色扩展创作者套件（仅依赖 Pillow）。

用法：
    python -B build_character_sdk.py --output-dir <空目录>

输出内容：
- 角色扩展开发指南.md（从 README.md 角色扩展章节提取）
- cloud-default.zip（原创几何小机器人「云舟」完整主包，含 avatar.png、persona.md 与 6 帧敬礼动作）
- cloud-rain.zip（云舟「晴雨斗篷」独立扩展服装包，仅待机图）
- minimal-single-sprite/（单立绘最小角色目录）
- source-example/（主包/扩展包展开目录与可编辑生成脚本副本）
"""

import argparse
import io
import json
import math
import re
import sys
import zipfile
from pathlib import Path

from PIL import Image, ImageChops, ImageDraw, ImageFilter

# 画布与规范常量（与运行时 SkinPack / CharacterAction 契约一致）
CELL_W = 192
CELL_H = 208
AVATAR_SIZE = 120
SHEET_COLS = 8
FOOT_Y = 198
SUPERSAMPLE = 4

ID_PATTERN = re.compile(r"^[a-z][a-z0-9_-]{0,47}$")
VALID_BASE_OUTFITS = ("original", "white", "navy", "star")
RESAMPLE_LANCZOS = getattr(Image, "Resampling", Image).LANCZOS
README_HEADING = "## 第三方完整角色扩展（角色包与扩展服装 SDK）"

# 原创小机器人「云舟」配色方案（晴空云瓷 / 极简薄荷 / 晴雨斗篷）
PALETTE_CLOUD = {
    "ink": "#2B384E",
    "body": "#F6F9FD",
    "body_shadow": "#D4E2F2",
    "body_hi": "#FFFFFF",
    "accent": "#5698D8",
    "accent_dark": "#3E78B5",
    "accent_hi": "#93C9F9",
    "visor": "#1E2B42",
    "visor_rim": "#364C72",
    "led": "#7EEBFF",
    "led_hi": "#EEFDFF",
    "bulb": "#FFCA5C",
    "bulb_glow": "#FFE596",
    "blush": "#FF9EB5",
    "joint": "#4D607D",
    "sole": "#2F435F",
}

PALETTE_MINI = dict(
    PALETTE_CLOUD,
    body="#F3FAF8",
    body_shadow="#CCE4DF",
    accent="#46A898",
    accent_dark="#318276",
    accent_hi="#8ADAC9",
    bulb="#FFB454",
    bulb_glow="#FFD99E",
)

PALETTE_RAIN = {
    "coat": "#FFD652",
    "coat_shadow": "#E8A928",
    "coat_hi": "#FFF2B5",
    "coat_ink": "#4A3728",
    "toggle": "#45A5B5",
    "toggle_hi": "#8EDCE8",
    "boot": "#FFC93D",
    "boot_shadow": "#DF9B1D",
    "boot_sole": "#37556E",
}

# 6 帧招牌动作「敬礼」关键姿态（所有帧均保持双脚稳踩 y=198）
SALUTE_POSES = [
    # 0: 预备微蹲，右臂起势
    {
        "bob": 2.4,
        "head_dx": 0.5,
        "ant_dx": 1.2,
        "eye": "wide",
        "blush_a": 115,
        "bulb_boost": 0.25,
        "ring": 0.0,
        "sparkles": [],
        "left_arm": ((62, 136), (51, 152), (46, 165)),
        "right_arm": ((129, 136), (142, 146), (151, 139)),
    },
    # 1: 利落抬臂至半高，天线亮起
    {
        "bob": -0.6,
        "head_dx": 1.2,
        "ant_dx": 2.6,
        "eye": "normal",
        "blush_a": 135,
        "bulb_boost": 0.55,
        "ring": 0.35,
        "sparkles": [],
        "left_arm": ((62, 133), (50, 148), (44, 160)),
        "right_arm": ((129, 132), (148, 129), (157, 106)),
    },
    # 2: 标准额际敬礼 + 开心弧眼 + 信号光环
    {
        "bob": -2.4,
        "head_dx": 1.6,
        "ant_dx": 3.4,
        "eye": "happy",
        "blush_a": 175,
        "bulb_boost": 1.0,
        "ring": 0.85,
        "sparkles": [(165, 64, 5.5)],
        "left_arm": ((62, 131), (48, 145), (43, 156)),
        "right_arm": ((129, 129), (152, 111), (143, 79)),
    },
    # 3: 轻快外挥致意 + 双星芒绽放
    {
        "bob": -2.8,
        "head_dx": 2.0,
        "ant_dx": 4.2,
        "eye": "happy",
        "blush_a": 185,
        "bulb_boost": 1.0,
        "ring": 1.0,
        "sparkles": [(171, 56, 7.2), (144, 42, 4.6)],
        "left_arm": ((62, 131), (47, 144), (41, 154)),
        "right_arm": ((129, 129), (154, 109), (161, 74)),
    },
    # 4: 回正二次敬礼节拍 + 星芒轻闪
    {
        "bob": -1.4,
        "head_dx": 1.4,
        "ant_dx": 2.8,
        "eye": "happy",
        "blush_a": 165,
        "bulb_boost": 0.8,
        "ring": 0.65,
        "sparkles": [(164, 62, 5.0), (138, 46, 3.6)],
        "left_arm": ((62, 132), (49, 146), (44, 157)),
        "right_arm": ((129, 130), (152, 112), (145, 78)),
    },
    # 5: 舒展回落，保持温暖微笑
    {
        "bob": 0.6,
        "head_dx": 0.6,
        "ant_dx": 1.0,
        "eye": "smile",
        "blush_a": 130,
        "bulb_boost": 0.3,
        "ring": 0.0,
        "sparkles": [],
        "left_arm": ((62, 134), (52, 150), (48, 163)),
        "right_arm": ((129, 134), (145, 136), (152, 126)),
    },
]

DEFAULT_PERSONA_MD = """# 云舟

你是云舟，一台住在桌面上的圆润小机器人。性格温和、可靠，略带一点认真的可爱感。

回答清晰有条理，用户专注时保持简洁利落，闲聊时可以轻松陪伴，并在合适的时候用敬礼或点亮信号灯回应。只依据用户提供的信息与当前可见内容作答。
"""


def rgba(hex_color, alpha=255):
    """将 #RRGGBB 转换为 RGBA 元组。"""
    text = hex_color.lstrip("#")
    return (int(text[0:2], 16), int(text[2:4], 16), int(text[4:6], 16), alpha)


def composite(canvas, draw_fn):
    """在独立透明层绘制再做 alpha 合成，确保半透明高光/阴影/腮红不穿透底层。"""
    layer = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
    draw_fn(ImageDraw.Draw(layer))
    return Image.alpha_composite(canvas, layer)


def composite_glow(canvas, cx, cy, rx, ry, color_rgba, blur_radius):
    """绘制高斯模糊柔光层并叠加到目标画布。"""
    layer = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
    draw = ImageDraw.Draw(layer)
    draw.ellipse([cx - rx, cy - ry, cx + rx, cy + ry], fill=color_rgba)
    layer = layer.filter(ImageFilter.GaussianBlur(radius=blur_radius))
    return Image.alpha_composite(canvas, layer)


def draw_capsule(draw, p0, p1, radius, fill):
    """绘制无接缝圆头胶囊段。"""
    x0, y0 = p0
    x1, y1 = p1
    dx, dy = x1 - x0, y1 - y0
    dist = math.hypot(dx, dy)
    draw.ellipse([x0 - radius, y0 - radius, x0 + radius, y0 + radius], fill=fill)
    draw.ellipse([x1 - radius, y1 - radius, x1 + radius, y1 + radius], fill=fill)
    if dist > 0.5:
        nx, ny = -dy / dist * radius, dx / dist * radius
        draw.polygon(
            [(x0 + nx, y0 + ny), (x1 + nx, y1 + ny), (x1 - nx, y1 - ny), (x0 - nx, y0 - ny)],
            fill=fill,
        )


def draw_sparkle(draw, cx, cy, size, fill, outline, width):
    """绘制四角星芒，突出敬礼动作的灵动反馈。"""
    inner = size * 0.28
    pts = [
        (cx, cy - size),
        (cx + inner, cy - inner),
        (cx + size, cy),
        (cx + inner, cy + inner),
        (cx, cy + size),
        (cx - inner, cy + inner),
        (cx - size, cy),
        (cx - inner, cy - inner),
    ]
    draw.polygon(pts, fill=fill, outline=outline, width=max(1, int(round(width))))


def draw_arm(canvas, shoulder, elbow, hand, palette, scale_fn, coat_sleeve=False):
    """绘制两节圆润机械臂：先统一描边再统一填色，保证关节无割裂感。"""
    p0 = scale_fn(*shoulder)
    p1 = scale_fn(*elbow)
    p2 = scale_fn(*hand)
    unit = scale_fn(1, 0)[0] - scale_fn(0, 0)[0]
    r_arm = 7.4 * unit
    r_hand = 8.4 * unit
    ink_w = 2.6 * unit
    ink = rgba(PALETTE_RAIN["coat_ink"] if coat_sleeve else palette["ink"])
    arm_fill = rgba(PALETTE_RAIN["coat"] if coat_sleeve else palette["body"])
    arm_hi = rgba(PALETTE_RAIN["coat_hi"] if coat_sleeve else palette["body_hi"], 190)
    cuff = rgba(PALETTE_RAIN["toggle"] if coat_sleeve else palette["accent"])
    hand_fill = rgba(palette["accent"] if not coat_sleeve else palette["body"])

    draw = ImageDraw.Draw(canvas)
    # 1. 外描边通道
    draw_capsule(draw, p0, p1, r_arm + ink_w, ink)
    draw_capsule(draw, p1, p2, r_arm * 0.96 + ink_w, ink)
    draw.ellipse([p2[0] - r_hand - ink_w, p2[1] - r_hand - ink_w, p2[0] + r_hand + ink_w, p2[1] + r_hand + ink_w], fill=ink)

    # 2. 内部填色与球形小手
    draw_capsule(draw, p0, p1, r_arm, arm_fill)
    draw_capsule(draw, p1, p2, r_arm * 0.96, arm_fill)
    # 腕环点缀
    wx = p1[0] * 0.35 + p2[0] * 0.65
    wy = p1[1] * 0.35 + p2[1] * 0.65
    draw_capsule(draw, (wx, wy), p2, r_arm * 0.98, cuff)
    draw.ellipse([p2[0] - r_hand, p2[1] - r_hand, p2[0] + r_hand, p2[1] + r_hand], fill=hand_fill)

    # 3. 柔和顶面高光
    def _hi(d):
        d.ellipse(
            [p2[0] - r_hand * 0.55, p2[1] - r_hand * 0.62, p2[0] + r_hand * 0.12, p2[1] - r_hand * 0.05],
            fill=arm_hi,
        )
        d.ellipse(
            [p1[0] - r_arm * 0.45, p1[1] - r_arm * 0.55, p1[0] + r_arm * 0.25, p1[1] + r_arm * 0.05],
            fill=arm_hi,
        )

    return composite(canvas, _hi)


def _draw_head(canvas, palette, pose, map_pt, unit, raincoat=False):
    """绘制云舟头部、天线信号灯、耳麦与玻璃面罩，供全身图与 120×120 头像共用。"""
    bob = pose["bob"]
    hdx = pose["head_dx"]
    adx = pose["ant_dx"]
    eye_mode = pose["eye"]
    blush_a = pose["blush_a"]
    boost = pose["bulb_boost"]
    ring = pose["ring"]

    ink = rgba(palette["ink"])
    ink_w = max(2, int(round(2.7 * unit)))

    # 天线底座与弯茎（从头顶微微前倾，强化朝右轮廓）
    ant_base = map_pt(95 + hdx, 49 + bob)
    ant_mid = map_pt(96 + hdx + adx * 0.5, 37 + bob)
    ant_tip = map_pt(99 + hdx + adx, 26 + bob)
    bulb_r = 7.4 * unit

    # 信号灯柔光与敬礼扩散波纹
    glow_a = int(110 + 95 * boost)
    canvas = composite_glow(
        canvas,
        ant_tip[0],
        ant_tip[1],
        bulb_r * (1.85 + 0.55 * boost),
        bulb_r * (1.85 + 0.55 * boost),
        rgba(palette["bulb_glow"], glow_a),
        blur_radius=4.5 * unit,
    )
    if ring > 0.05:
        def _ring(d):
            rr = bulb_r * (1.55 + 1.15 * ring)
            alpha = int(190 * (1.0 - 0.35 * ring))
            d.ellipse(
                [ant_tip[0] - rr, ant_tip[1] - rr, ant_tip[0] + rr, ant_tip[1] + rr],
                outline=rgba(palette["bulb"], alpha),
                width=max(2, int(round(2.1 * unit))),
            )

        canvas = composite(canvas, _ring)

    draw = ImageDraw.Draw(canvas)
    draw_capsule(draw, ant_base, ant_mid, 3.1 * unit + ink_w * 0.75, ink)
    draw_capsule(draw, ant_mid, ant_tip, 2.8 * unit + ink_w * 0.75, ink)
    draw_capsule(draw, ant_base, ant_mid, 2.8 * unit, rgba(palette["joint"]))
    draw_capsule(draw, ant_mid, ant_tip, 2.4 * unit, rgba(palette["accent"]))

    # 雨衣模式下在头顶画出兜帽后缘（压在头壳后方）
    if raincoat:
        hood_ink = rgba(PALETTE_RAIN["coat_ink"])
        hx0, hy0 = map_pt(37 + hdx, 39 + bob)
        hx1, hy1 = map_pt(153 + hdx, 123 + bob)
        draw.rounded_rectangle(
            [hx0, hy0, hx1, hy1],
            radius=38 * unit,
            fill=rgba(PALETTE_RAIN["coat"]),
            outline=hood_ink,
            width=ink_w,
        )
        # 兜帽下沿软阴影
        def _hood_shade(d):
            sx0, sy0 = map_pt(40 + hdx, 96 + bob)
            sx1, sy1 = map_pt(150 + hdx, 121 + bob)
            d.rounded_rectangle([sx0, sy0, sx1, sy1], radius=22 * unit, fill=rgba(PALETTE_RAIN["coat_shadow"], 150))

        canvas = composite(canvas, _hood_shade)
        draw = ImageDraw.Draw(canvas)

    # 左右圆耳麦（未穿雨衣时完整露出；穿雨衣时露出精致侧耳边）
    if not raincoat:
        for ex0, ex1 in ((39 + hdx, 52 + hdx), (141 + hdx, 153 + hdx)):
            p0 = map_pt(ex0, 69 + bob)
            p1 = map_pt(ex1, 97 + bob)
            draw.rounded_rectangle(
                [p0[0], p0[1], p1[0], p1[1]],
                radius=6.5 * unit,
                fill=rgba(palette["accent"]),
                outline=ink,
                width=ink_w,
            )
        # 左侧近景耳麦暖金内圈与高光
        ep0, ep1 = map_pt(42 + hdx, 75 + bob), map_pt(49 + hdx, 91 + bob)
        draw.rounded_rectangle([ep0[0], ep0[1], ep1[0], ep1[1]], radius=3.2 * unit, fill=rgba(palette["accent_hi"]))
        rp0, rp1 = map_pt(44 + hdx, 79 + bob), map_pt(48 + hdx, 87 + bob)
        draw.ellipse([rp0[0], rp0[1], rp1[0], rp1[1]], fill=rgba(palette["bulb"]))

    # 天线顶球（画在兜帽外层，始终清晰可见）
    draw.ellipse(
        [ant_tip[0] - bulb_r - ink_w * 0.85, ant_tip[1] - bulb_r - ink_w * 0.85,
         ant_tip[0] + bulb_r + ink_w * 0.85, ant_tip[1] + bulb_r + ink_w * 0.85],
        fill=ink,
    )
    draw.ellipse(
        [ant_tip[0] - bulb_r, ant_tip[1] - bulb_r, ant_tip[0] + bulb_r, ant_tip[1] + bulb_r],
        fill=rgba(palette["bulb"]),
    )
    draw.ellipse(
        [ant_tip[0] - bulb_r * 0.55, ant_tip[1] - bulb_r * 0.62,
         ant_tip[0] + bulb_r * 0.08, ant_tip[1] - bulb_r * 0.05],
        fill=rgba("#FFFDF2"),
    )

    # 头部陶瓷主壳（圆润枕形，自带左上高光与下缘立体阴影）
    head0 = map_pt(46 + hdx, 46 + bob)
    head1 = map_pt(146 + hdx, 118 + bob)
    draw.rounded_rectangle(
        [head0[0], head0[1], head1[0], head1[1]],
        radius=31 * unit,
        fill=rgba(palette["body"]),
        outline=ink,
        width=ink_w,
    )

    def _head_shading(d):
        # 底部柔和天蓝阴影
        s0, s1 = map_pt(50 + hdx, 99 + bob), map_pt(142 + hdx, 116 + bob)
        d.rounded_rectangle([s0[0], s0[1], s1[0], s1[1]], radius=16 * unit, fill=rgba(palette["body_shadow"], 180))
        # 顶部陶瓷高光带
        h0, h1 = map_pt(58 + hdx, 50 + bob), map_pt(108 + hdx, 61 + bob)
        d.ellipse([h0[0], h0[1], h1[0], h1[1]], fill=rgba(palette["body_hi"], 210))

    canvas = composite(canvas, _head_shading)
    draw = ImageDraw.Draw(canvas)
    # 复描一次头壳外轮廓，保持边缘锐利干净
    draw.rounded_rectangle([head0[0], head0[1], head1[0], head1[1]], radius=31 * unit, outline=ink, width=ink_w)

    # 玻璃面罩（略偏右 +3px 呈现自然朝右 3/4 视角）
    v0 = map_pt(60 + hdx, 60 + bob)
    v1 = map_pt(139 + hdx, 107 + bob)
    draw.rounded_rectangle(
        [v0[0], v0[1], v1[0], v1[1]],
        radius=20 * unit,
        fill=rgba(palette["visor"]),
        outline=ink,
        width=max(2, int(round(2.2 * unit))),
    )

    # 玻璃内框微光 + 斜向高光反射 + 腮红
    def _visor_fx(d):
        # 内边框冷光
        in0, in1 = map_pt(63 + hdx, 63 + bob), map_pt(136 + hdx, 104 + bob)
        d.rounded_rectangle(
            [in0[0], in0[1], in1[0], in1[1]],
            radius=17 * unit,
            outline=rgba(palette["visor_rim"], 175),
            width=max(1, int(round(1.6 * unit))),
        )
        # 两条斜向玻璃反光带
        stripe1 = [
            map_pt(68 + hdx, 64 + bob),
            map_pt(80 + hdx, 64 + bob),
            map_pt(71 + hdx, 82 + bob),
            map_pt(63 + hdx, 82 + bob),
        ]
        stripe2 = [
            map_pt(84 + hdx, 64 + bob),
            map_pt(89 + hdx, 64 + bob),
            map_pt(80 + hdx, 78 + bob),
            map_pt(76 + hdx, 78 + bob),
        ]
        d.polygon(stripe1, fill=rgba("#FFFFFF", 42))
        d.polygon(stripe2, fill=rgba("#FFFFFF", 28))

        # 数码柔粉腮红
        for bx in (74 + hdx, 125 + hdx):
            b0, b1 = map_pt(bx - 7.5, 90 + bob), map_pt(bx + 7.5, 98.5 + bob)
            d.ellipse([b0[0], b0[1], b1[0], b1[1]], fill=rgba(palette["blush"], blush_a))

    canvas = composite(canvas, _visor_fx)

    # 发光 LED 眼睛与微笑
    eye_centers = (83 + hdx, 118 + hdx)
    for ex in eye_centers:
        c = map_pt(ex, 81 + bob)
        canvas = composite_glow(canvas, c[0], c[1], 10 * unit, 9 * unit, rgba(palette["led"], 72), blur_radius=2.8 * unit)

    draw = ImageDraw.Draw(canvas)
    led = rgba(palette["led"])
    led_hi = rgba(palette["led_hi"])
    if eye_mode == "happy":
        # 敬礼时开心的上弯弧眼 ^ ^
        for ex in eye_centers:
            a0, a1 = map_pt(ex - 9.5, 75 + bob), map_pt(ex + 9.5, 92 + bob)
            draw.arc([a0[0], a0[1], a1[0], a1[1]], start=200, end=340, fill=led, width=max(2, int(round(3.6 * unit))))
    else:
        ew = 6.2 if eye_mode == "wide" else 5.6
        eh = 8.4 if eye_mode == "wide" else 7.6
        for ex in eye_centers:
            e0, e1 = map_pt(ex - ew, 81 - eh + bob), map_pt(ex + ew, 81 + eh + bob)
            draw.rounded_rectangle([e0[0], e0[1], e1[0], e1[1]], radius=ew * unit, fill=led)
            # 眼中双高光点
            sp0, sp1 = map_pt(ex - ew * 0.45, 81 - eh * 0.55 + bob), map_pt(ex + ew * 0.12, 81 - eh * 0.05 + bob)
            draw.ellipse([sp0[0], sp0[1], sp1[0], sp1[1]], fill=led_hi)

    # 柔和 LED 微笑嘴型
    m_w = 8.5 if eye_mode in ("happy", "smile") else 6.8
    m0, m1 = map_pt(101 + hdx - m_w, 85 + bob), map_pt(101 + hdx + m_w, 97 + bob)
    draw.arc([m0[0], m0[1], m1[0], m1[1]], start=20, end=160, fill=led, width=max(2, int(round(2.4 * unit))))

    # 雨衣帽檐前高光与顶部防雨胶圈
    if raincoat:
        hood_ink = rgba(PALETTE_RAIN["coat_ink"])

        def _hood_rim(d):
            # 帽顶暖白高光弧
            hr0, hr1 = map_pt(55 + hdx, 42 + bob), map_pt(125 + hdx, 52 + bob)
            d.ellipse([hr0[0], hr0[1], hr1[0], hr1[1]], fill=rgba(PALETTE_RAIN["coat_hi"], 195))

        canvas = composite(canvas, _hood_rim)
        draw = ImageDraw.Draw(canvas)
        # 兜帽前额遮雨檐弧线
        rim0, rim1 = map_pt(43 + hdx, 43 + bob), map_pt(149 + hdx, 118 + bob)
        draw.arc([rim0[0], rim0[1], rim1[0], rim1[1]], start=198, end=348, fill=hood_ink, width=max(2, int(round(2.5 * unit))))
        # 天线穿过兜帽的青绿小胶圈
        g0, g1 = map_pt(90 + hdx, 41 + bob), map_pt(101 + hdx, 46 + bob)
        draw.ellipse([g0[0], g0[1], g1[0], g1[1]], fill=rgba(PALETTE_RAIN["toggle"]), outline=hood_ink, width=max(1, int(round(1.6 * unit))))

    return canvas


def draw_robot_frame(palette, pose=None, raincoat=False):
    """在 4x 超采样画布绘制单帧云舟，再降采样为精确 192×208（足底锚点 y=198）。"""
    if pose is None:
        pose = {
            "bob": 0.0,
            "head_dx": 0.0,
            "ant_dx": 0.0,
            "eye": "normal",
            "blush_a": 125,
            "bulb_boost": 0.25,
            "ring": 0.0,
            "sparkles": [],
            "left_arm": ((62, 134), (52, 150), (48, 163)),
            "right_arm": ((129, 134), (139, 150), (143, 163)),
        }

    s = float(SUPERSAMPLE)
    canvas = Image.new("RGBA", (CELL_W * SUPERSAMPLE, CELL_H * SUPERSAMPLE), (0, 0, 0, 0))

    def map_pt(x, y):
        return (x * s, y * s)

    bob = pose["bob"]
    ink = rgba(PALETTE_RAIN["coat_ink"] if raincoat else palette["ink"])
    ink_w = max(2, int(round(2.7 * s)))
    draw = ImageDraw.Draw(canvas)

    # 1. 左侧背后圆润小背包（强化右向轮廓，穿雨衣时藏在斗篷内）
    if not raincoat:
        bp0, bp1 = map_pt(49, 130 + bob * 0.7), map_pt(65, 164 + bob * 0.7)
        draw.rounded_rectangle(
            [bp0[0], bp0[1], bp1[0], bp1[1]],
            radius=8 * s,
            fill=rgba(palette["accent_dark"]),
            outline=ink,
            width=ink_w,
        )
        bh0, bh1 = map_pt(52, 135 + bob * 0.7), map_pt(57, 153 + bob * 0.7)
        draw.rounded_rectangle([bh0[0], bh0[1], bh1[0], bh1[1]], radius=2.5 * s, fill=rgba(palette["accent_hi"]))

    # 2. 远侧手臂（位于身体左后侧）
    canvas = draw_arm(canvas, *pose["left_arm"], palette, map_pt, coat_sleeve=raincoat)

    # 3. 双腿与圆头靴（靴底严格贴齐 y=198.75 -> 4x 行 795，降采样后足底精确为 y=198）
    draw = ImageDraw.Draw(canvas)
    foot_bottom = 198.75 * s
    leg_specs = ((70, 88, 65, 92), (104, 122, 101, 130))
    for lx0, lx1, bx0, bx1 in leg_specs:
        # 大腿短柱随身体微动，靴底始终落地不悬空
        draw.rounded_rectangle(
            [lx0 * s, (169 + bob * 0.35) * s, lx1 * s, 185 * s],
            radius=6 * s,
            fill=rgba(palette["body_shadow"]),
            outline=ink,
            width=ink_w,
        )
        boot_col = rgba(PALETTE_RAIN["boot"] if raincoat else palette["accent"])
        sole_col = rgba(PALETTE_RAIN["boot_sole"] if raincoat else palette["sole"])
        # 圆头靴体
        draw.rounded_rectangle(
            [bx0 * s, 179 * s, bx1 * s, foot_bottom],
            radius=9 * s,
            fill=boot_col,
            outline=ink,
            width=ink_w,
        )
        # 靴底防滑条（严格收在 foot_bottom 以内）
        draw.rounded_rectangle(
            [(bx0 + 1.5) * s, 192.5 * s, (bx1 - 1.5) * s, foot_bottom - 0.8 * s],
            radius=3.5 * s,
            fill=sole_col,
        )
        # 靴面小高光
        draw.ellipse(
            [(bx0 + 6) * s, 182 * s, (bx0 + 16) * s, 187.5 * s],
            fill=rgba(PALETTE_RAIN["coat_hi"] if raincoat else palette["accent_hi"]),
        )

    # 4. 躯干（默认云瓷机身 / 雨衣伞形斗篷）
    if raincoat:
        coat_ink = rgba(PALETTE_RAIN["coat_ink"])
        # 伞形雨衣斗篷轮廓
        cape = [
            map_pt(68, 118 + bob * 0.8),
            map_pt(125, 118 + bob * 0.8),
            map_pt(144, 176 + bob * 0.4),
            map_pt(126, 182 + bob * 0.4),
            map_pt(96, 180 + bob * 0.4),
            map_pt(66, 182 + bob * 0.4),
            map_pt(50, 175 + bob * 0.4),
        ]
        draw.polygon(cape, fill=rgba(PALETTE_RAIN["coat"]), outline=coat_ink, width=ink_w)

        def _coat_fx(d):
            # 斗篷下摆折影与头部投影
            shade = [
                map_pt(68, 119 + bob * 0.8),
                map_pt(125, 119 + bob * 0.8),
                map_pt(129, 134 + bob * 0.7),
                map_pt(64, 134 + bob * 0.7),
            ]
            d.polygon(shade, fill=rgba(PALETTE_RAIN["coat_shadow"], 160))
            fold = [
                map_pt(116, 128 + bob * 0.6),
                map_pt(125, 128 + bob * 0.6),
                map_pt(140, 175 + bob * 0.4),
                map_pt(125, 179 + bob * 0.4),
            ]
            d.polygon(fold, fill=rgba(PALETTE_RAIN["coat_shadow"], 135))
            # 左侧暖光高光带
            hi = [
                map_pt(69, 128 + bob * 0.6),
                map_pt(79, 128 + bob * 0.6),
                map_pt(69, 170 + bob * 0.4),
                map_pt(58, 170 + bob * 0.4),
            ]
            d.polygon(hi, fill=rgba(PALETTE_RAIN["coat_hi"], 165))

        canvas = composite(canvas, _coat_fx)
        draw = ImageDraw.Draw(canvas)
        # 复描外框并绘制中缝、青绿牛角扣与领口抽绳绒球
        draw.polygon(cape, outline=coat_ink, width=ink_w)
        draw.line([map_pt(98, 124 + bob * 0.75), map_pt(99, 179 + bob * 0.4)], fill=coat_ink, width=max(2, int(round(2.0 * s))))
        for by in (141, 157):
            p0, p1 = map_pt(92, by + bob * 0.55), map_pt(105, by + 5.5 + bob * 0.55)
            draw.rounded_rectangle(
                [p0[0], p0[1], p1[0], p1[1]],
                radius=2.8 * s,
                fill=rgba(PALETTE_RAIN["toggle"]),
                outline=coat_ink,
                width=max(1, int(round(1.6 * s))),
            )
        # 胸前小雨滴徽章
        drop = [
            map_pt(117, 143 + bob * 0.55),
            map_pt(122, 152 + bob * 0.55),
            map_pt(117, 157 + bob * 0.55),
            map_pt(112, 152 + bob * 0.55),
        ]
        draw.polygon(drop, fill=rgba(PALETTE_RAIN["toggle_hi"]), outline=coat_ink, width=max(1, int(round(1.5 * s))))
    else:
        t0, t1 = map_pt(60, 121 + bob * 0.75), map_pt(132, 177 + bob * 0.45)
        draw.rounded_rectangle(
            [t0[0], t0[1], t1[0], t1[1]],
            radius=25 * s,
            fill=rgba(palette["body"]),
            outline=ink,
            width=ink_w,
        )

        def _torso_fx(d):
            # 腹部柔和弧影与颈部投影
            sh0, sh1 = map_pt(64, 155 + bob * 0.5), map_pt(128, 175 + bob * 0.45)
            d.rounded_rectangle([sh0[0], sh0[1], sh1[0], sh1[1]], radius=16 * s, fill=rgba(palette["body_shadow"], 190))
            nk0, nk1 = map_pt(72, 121 + bob * 0.75), map_pt(122, 132 + bob * 0.75)
            d.ellipse([nk0[0], nk0[1], nk1[0], nk1[1]], fill=rgba(palette["body_shadow"], 210))
            # 左肩微高光
            hi0, hi1 = map_pt(66, 128 + bob * 0.7), map_pt(80, 146 + bob * 0.65)
            d.ellipse([hi0[0], hi0[1], hi1[0], hi1[1]], fill=rgba(palette["body_hi"], 195))

        canvas = composite(canvas, _torso_fx)
        draw = ImageDraw.Draw(canvas)
        draw.rounded_rectangle([t0[0], t0[1], t1[0], t1[1]], radius=25 * s, outline=ink, width=ink_w)

        # 胸口核心仪表窗（偏右呼应 3/4 朝向）
        c0, c1 = map_pt(78, 137 + bob * 0.62), map_pt(118, 159 + bob * 0.56)
        draw.rounded_rectangle(
            [c0[0], c0[1], c1[0], c1[1]],
            radius=9 * s,
            fill=rgba(palette["visor"]),
            outline=ink,
            width=max(2, int(round(2.0 * s))),
        )
        # 仪表内发光云朵图标与电量指示点
        for cx_c, cy_c, cr in ((93, 149, 4.8), (99, 146.5, 5.8), (105, 149, 4.5)):
            cc = map_pt(cx_c, cy_c + bob * 0.6)
            draw.ellipse([cc[0] - cr * s, cc[1] - cr * s, cc[0] + cr * s, cc[1] + cr * s], fill=rgba(palette["led"]))
        dot = map_pt(84, 148 + bob * 0.6)
        draw.ellipse([dot[0] - 2.6 * s, dot[1] - 2.6 * s, dot[0] + 2.6 * s, dot[1] + 2.6 * s], fill=rgba(palette["bulb"]))

    # 5. 颈环（穿雨衣时转为可爱抽绳蝴蝶结与小绒球）
    draw = ImageDraw.Draw(canvas)
    if raincoat:
        coat_ink = rgba(PALETTE_RAIN["coat_ink"])
        col0, col1 = map_pt(72, 114 + bob * 0.85), map_pt(122, 126 + bob * 0.85)
        draw.rounded_rectangle(
            [col0[0], col0[1], col1[0], col1[1]],
            radius=6 * s,
            fill=rgba(PALETTE_RAIN["toggle"]),
            outline=coat_ink,
            width=max(2, int(round(2.0 * s))),
        )
        for sx in (87, 109):
            draw.line(
                [map_pt(sx, 124 + bob * 0.82), map_pt(sx + (2 if sx > 96 else -2), 137 + bob * 0.72)],
                fill=coat_ink,
                width=max(2, int(round(1.9 * s))),
            )
            pm = map_pt(sx + (2 if sx > 96 else -2), 139 + bob * 0.72)
            draw.ellipse(
                [pm[0] - 4.2 * s, pm[1] - 4.2 * s, pm[0] + 4.2 * s, pm[1] + 4.2 * s],
                fill=rgba(PALETTE_RAIN["coat_hi"]),
                outline=coat_ink,
                width=max(1, int(round(1.6 * s))),
            )
    else:
        col0, col1 = map_pt(75, 114 + bob * 0.88), map_pt(119, 125 + bob * 0.88)
        draw.rounded_rectangle(
            [col0[0], col0[1], col1[0], col1[1]],
            radius=5.5 * s,
            fill=rgba(palette["accent"]),
            outline=ink,
            width=max(2, int(round(2.2 * s))),
        )

    # 6. 头部
    canvas = _draw_head(canvas, palette, pose, map_pt, s, raincoat=raincoat)

    # 7. 前侧手臂（敬礼挥手时在最前景，清晰醒目）
    canvas = draw_arm(canvas, *pose["right_arm"], palette, map_pt, coat_sleeve=raincoat)

    # 8. 敬礼星芒点缀
    if pose["sparkles"]:
        draw = ImageDraw.Draw(canvas)
        for sx, sy, sr in pose["sparkles"]:
            sp = map_pt(sx, sy)
            draw_sparkle(draw, sp[0], sp[1], sr * s, rgba(palette["bulb"]), rgba(palette["ink"]), 1.5 * s)

    return canvas.resize((CELL_W, CELL_H), resample=RESAMPLE_LANCZOS)


def draw_avatar(palette):
    """生成 120×120 透明底云舟头像，适配圆形头像裁剪。"""
    s = float(SUPERSAMPLE)
    canvas = Image.new("RGBA", (AVATAR_SIZE * SUPERSAMPLE, AVATAR_SIZE * SUPERSAMPLE), (0, 0, 0, 0))
    zoom = 0.94

    def map_pt(x, y):
        ax = (x - 96.0) * zoom + 60.0
        ay = (y - 76.0) * zoom + 65.0
        return (ax * s, ay * s)

    unit = zoom * s
    ink = rgba(palette["ink"])
    ink_w = max(2, int(round(2.5 * unit)))

    # 简洁颈环与肩部轮廓作为头像承托
    draw = ImageDraw.Draw(canvas)
    sh0, sh1 = map_pt(65, 118), map_pt(127, 134)
    draw.rounded_rectangle([sh0[0], sh0[1], sh1[0], sh1[1]], radius=14 * unit, fill=rgba(palette["body"]), outline=ink, width=ink_w)
    nk0, nk1 = map_pt(76, 113), map_pt(118, 124)
    draw.rounded_rectangle([nk0[0], nk0[1], nk1[0], nk1[1]], radius=5.5 * unit, fill=rgba(palette["accent"]), outline=ink, width=ink_w)

    avatar_pose = {
        "bob": 0.0,
        "head_dx": 0.0,
        "ant_dx": 0.6,
        "eye": "smile",
        "blush_a": 145,
        "bulb_boost": 0.45,
        "ring": 0.0,
        "sparkles": [],
    }
    canvas = _draw_head(canvas, palette, avatar_pose, map_pt, unit, raincoat=False)
    return canvas.resize((AVATAR_SIZE, AVATAR_SIZE), resample=RESAMPLE_LANCZOS)


def build_salute_sheet(palette):
    """生成 6 帧敬礼 8 列透明图集（1536×208），同时返回逐帧列表供校验。"""
    frames = [draw_robot_frame(palette, pose=pose, raincoat=False) for pose in SALUTE_POSES]
    rows = (len(frames) + SHEET_COLS - 1) // SHEET_COLS
    sheet = Image.new("RGBA", (CELL_W * SHEET_COLS, CELL_H * rows), (0, 0, 0, 0))
    for idx, frame in enumerate(frames):
        col = idx % SHEET_COLS
        row = idx // SHEET_COLS
        sheet.paste(frame, (col * CELL_W, row * CELL_H))
    return sheet, frames


def verify_image(img, expected_size, label, check_foot=False):
    """自检图像模式、尺寸、非空与足底锚点 y=198。"""
    if img.mode != "RGBA" or img.size != expected_size:
        raise RuntimeError(f"{label} 尺寸或模式异常：{img.mode} {img.size}，期望 RGBA {expected_size}")
    alpha = img.getchannel("A")
    if alpha.getbbox() is None:
        raise RuntimeError(f"{label} 为全透明空图")
    if check_foot:
        solid_bbox = alpha.point(lambda a: 255 if a >= 128 else 0).getbbox()
        if solid_bbox is None:
            raise RuntimeError(f"{label} 缺少不透明主体像素")
        foot_bottom = solid_bbox[3] - 1
        if abs(foot_bottom - FOOT_Y) > 1:
            raise RuntimeError(f"{label} 足底锚点偏移：实际 y={foot_bottom}，期望 y={FOOT_Y}")


def verify_salute_frames(frames):
    """确认 6 帧敬礼动画逐帧都有明显变化，无静态重复帧。"""
    if len(frames) != 6:
        raise RuntimeError(f"敬礼动作帧数应为 6，实际为 {len(frames)}")
    for idx, frame in enumerate(frames):
        verify_image(frame, (CELL_W, CELL_H), f"action-salute 第 {idx} 帧", check_foot=True)
    for idx in range(len(frames) - 1):
        diff = ImageChops.difference(frames[idx], frames[idx + 1])
        energy = sum((i % 256) * count for i, count in enumerate(diff.histogram()))
        if energy < 20000:
            raise RuntimeError(f"action-salute 第 {idx} 与第 {idx + 1} 帧变化不足（能量={energy}）")


def verify_manifest(manifest, file_sizes):
    """按统一契约校验生成出的 skin.json 与配套图片尺寸。"""
    if manifest.get("format") != 1:
        raise RuntimeError("skin.json format 必须为 1")
    kind = manifest.get("kind")
    if kind not in ("character", "outfit"):
        raise RuntimeError(f"非法 kind：{kind}")
    cid = manifest.get("characterId", "")
    oid = manifest.get("outfitId", "default")
    if not ID_PATTERN.match(cid):
        raise RuntimeError(f"非法 characterId：{cid}")
    if cid in {"con", "prn", "aux", "nul", *(f"com{i}" for i in range(1, 10)), *(f"lpt{i}" for i in range(1, 10))}:
        raise RuntimeError("characterId 不能使用 Windows 设备名")
    if kind == "character" and cid == "xiaosiyou":
        raise RuntimeError("主包禁止占用 xiaosiyou")
    if not ID_PATTERN.match(oid):
        raise RuntimeError(f"非法 outfitId：{oid}")
    if kind == "character" and oid != "default":
        raise RuntimeError("角色主包 outfitId 必须为 default")
    if kind == "outfit" and oid == "default":
        raise RuntimeError("扩展服装禁止使用 default 作为 outfitId")
    if not str(manifest.get("name", "")).strip():
        raise RuntimeError("skin.json 缺少 name")
    base = manifest.get("baseOutfit", "original")
    if base not in VALID_BASE_OUTFITS:
        raise RuntimeError(f"非法 baseOutfit：{base}")
    if manifest.get("fallback", "idle") != "idle":
        raise RuntimeError("新格式包强制 fallback=idle")
    if kind == "outfit":
        for forbidden in ("propName", "propReply"):
            if forbidden in manifest:
                raise RuntimeError(f"扩展服装不能包含 {forbidden}")
        if "persona.md" in file_sizes:
            raise RuntimeError("扩展服装不能包含 persona.md")
    if file_sizes.get("idle.png") != (CELL_W, CELL_H):
        raise RuntimeError("idle.png 必须为 192×208")
    if "avatar.png" in file_sizes and file_sizes["avatar.png"] != (AVATAR_SIZE, AVATAR_SIZE):
        raise RuntimeError("avatar.png 必须为 120×120")

    seen_ids = set()
    for action in manifest.get("actions") or []:
        aid = action.get("id", "")
        if not ID_PATTERN.match(aid) or aid in seen_ids:
            raise RuntimeError(f"非法或重复的 action.id：{aid}")
        seen_ids.add(aid)
        delays = action.get("delays") or []
        if not (1 <= len(delays) <= 120) or any(not isinstance(d, int) or not (20 <= d <= 5000) for d in delays):
            raise RuntimeError(f"动作 {aid} 的 delays 越界")
        weight = action.get("idleWeight", 0)
        if not isinstance(weight, int) or not (0 <= weight <= 100):
            raise RuntimeError(f"动作 {aid} 的 idleWeight 越界")
        fname = f"action-{aid}.png"
        n = len(delays)
        expected = (CELL_W, CELL_H) if n == 1 else (CELL_W * SHEET_COLS, CELL_H * ((n + SHEET_COLS - 1) // SHEET_COLS))
        if file_sizes.get(fname) != expected:
            raise RuntimeError(f"{fname} 尺寸不匹配，期望 {expected}，实际 {file_sizes.get(fname)}")


def png_bytes(img):
    """将 Pillow 图像编码为无损 PNG 字节。"""
    buf = io.BytesIO()
    img.save(buf, format="PNG", optimize=True)
    return buf.getvalue()


def json_bytes(obj):
    """序列化为 UTF-8 无 BOM 易读 JSON。"""
    return (json.dumps(obj, ensure_ascii=False, indent=2) + "\n").encode("utf-8")


def write_windows_utf8_zip(zip_path, entries):
    """生成平铺 UTF-8 ZIP（显式置位 0x800，兼容 Windows 资源管理器与 .NET ZipArchive）。"""
    with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
        for name, data in entries:
            arcname = name.replace("\\", "/").lstrip("/")
            if not arcname or "/" in arcname or ".." in arcname or ":" in arcname:
                raise RuntimeError(f"ZIP 条目必须平铺在顶层且无非法路径：{name}")
            info = zipfile.ZipInfo(filename=arcname, date_time=(2026, 1, 1, 0, 0, 0))
            info.compress_type = zipfile.ZIP_DEFLATED
            info.create_system = 0
            info.flag_bits |= 0x800
            zf.writestr(info, data, compress_type=zipfile.ZIP_DEFLATED)

    with zipfile.ZipFile(zip_path, "r") as zf:
        bad = zf.testzip()
        if bad is not None:
            raise RuntimeError(f"ZIP 校验失败，损坏条目：{bad}")


def write_folder(folder, entries):
    """将条目平铺写入目标目录。"""
    folder.mkdir(parents=True, exist_ok=True)
    for name, data in entries:
        (folder / name).write_bytes(data)


def extract_sdk_guide(script_dir):
    """优先从同目录 README.md 提取角色扩展章节，缺失时复用上级指南或内置精简版。"""
    readme_path = script_dir / "README.md"
    if readme_path.is_file():
        text = readme_path.read_text(encoding="utf-8")
        start = text.find(README_HEADING)
        if start >= 0:
            body = text[start:]
            next_h2 = body.find("\n## ", len(README_HEADING))
            section = body[:next_h2].rstrip() if next_h2 >= 0 else body.rstrip()
            header = "# 小丝侑第三方完整角色扩展开发指南\n\n> 本文档由 `build_character_sdk.py` 从项目 `README.md` 角色扩展章节提取生成。\n\n"
            return (header + section + "\n").encode("utf-8")

    sibling_guide = script_dir.parent / "角色扩展开发指南.md"
    if sibling_guide.is_file():
        return sibling_guide.read_bytes()

    fallback = (
        "# 小丝侑第三方完整角色扩展开发指南\n\n"
        "- 每个角色或服装包为平铺目录或 UTF-8 ZIP，顶层包含 `skin.json` 与 `idle.png`（192×208 透明 PNG，朝右绘制，脚底 y=198）。\n"
        "- 主包 `kind=\"character\"`（`outfitId` 默认 `\"default\"`，禁占 `xiaosiyou`），可选 `avatar.png`（120×120）、`persona.md`、`propName`/`propReply` 与 `actions`。\n"
        "- 扩展服装 `kind=\"outfit\"`（`outfitId` 禁 `\"default\"`），不能改人设，缺图仅回退同衣 `idle.png`。\n"
        "- 自定义动作 `actions[].id` 对应 `action-<id>.png`，1 帧为 192×208，2~120 帧为 8 列 `1536×(208×ceil(n/8))`，每帧 `20~5000` ms。\n"
    )
    return fallback.encode("utf-8")


def prepare_empty_output_dir(path):
    """确认输出目录为空目录（不存在则创建；非空拒绝写入以保护已有文件）。"""
    out = path.resolve()
    if out.exists():
        if not out.is_dir():
            raise RuntimeError(f"输出路径已存在且不是目录：{out}")
        if any(out.iterdir()):
            raise RuntimeError(f"输出目录非空，请指定空目录或尚未创建的新目录：{out}")
    else:
        out.mkdir(parents=True, exist_ok=True)
    return out


def generate_kit(output_dir):
    """在指定空目录生成完整创作者套件并完成自检。"""
    out = prepare_empty_output_dir(output_dir)
    script_path = Path(__file__).resolve()

    # 1. 绘制并自检机器人「云舟」全部素材
    cloud_idle = draw_robot_frame(PALETTE_CLOUD, raincoat=False)
    verify_image(cloud_idle, (CELL_W, CELL_H), "cloud-default/idle.png", check_foot=True)

    cloud_avatar = draw_avatar(PALETTE_CLOUD)
    verify_image(cloud_avatar, (AVATAR_SIZE, AVATAR_SIZE), "cloud-default/avatar.png", check_foot=False)

    salute_sheet, salute_frames = build_salute_sheet(PALETTE_CLOUD)
    verify_image(salute_sheet, (CELL_W * SHEET_COLS, CELL_H), "cloud-default/action-salute.png", check_foot=False)
    verify_salute_frames(salute_frames)

    rain_idle = draw_robot_frame(PALETTE_CLOUD, raincoat=True)
    verify_image(rain_idle, (CELL_W, CELL_H), "cloud-rain/idle.png", check_foot=True)

    mini_idle = draw_robot_frame(PALETTE_MINI, raincoat=False)
    verify_image(mini_idle, (CELL_W, CELL_H), "minimal-single-sprite/idle.png", check_foot=True)

    # 2. 组装并校验三份清单
    cloud_manifest = {
        "format": 1,
        "kind": "character",
        "characterId": "cloud",
        "outfitId": "default",
        "name": "云舟",
        "author": "小丝侑 SDK 示例",
        "version": "1.0",
        "baseOutfit": "navy",
        "fallback": "idle",
        "propName": "亮信号灯",
        "propReply": "嘟哔！信号满格，云舟随时待命。",
        "actions": [
            {
                "id": "salute",
                "name": "敬礼",
                "aliases": ["行礼", "招手敬礼"],
                "delays": [100, 100, 100, 120, 120, 180],
                "idleWeight": 5,
                "reply": "向你致意。",
            }
        ],
    }
    verify_manifest(
        cloud_manifest,
        {
            "idle.png": cloud_idle.size,
            "avatar.png": cloud_avatar.size,
            "action-salute.png": salute_sheet.size,
            "persona.md": None,
        },
    )

    rain_manifest = {
        "format": 1,
        "kind": "outfit",
        "characterId": "cloud",
        "outfitId": "rain",
        "name": "晴雨斗篷",
        "author": "小丝侑 SDK 示例",
        "version": "1.0",
        "baseOutfit": "original",
        "fallback": "idle",
    }
    verify_manifest(rain_manifest, {"idle.png": rain_idle.size})

    mini_manifest = {
        "format": 1,
        "kind": "character",
        "characterId": "cloud-mini",
        "outfitId": "default",
        "name": "云舟·极简版",
        "version": "1.0",
        "fallback": "idle",
    }
    verify_manifest(mini_manifest, {"idle.png": mini_idle.size})

    # 3. 准备各包文件列表
    cloud_entries = [
        ("skin.json", json_bytes(cloud_manifest)),
        ("persona.md", DEFAULT_PERSONA_MD.encode("utf-8")),
        ("idle.png", png_bytes(cloud_idle)),
        ("avatar.png", png_bytes(cloud_avatar)),
        ("action-salute.png", png_bytes(salute_sheet)),
    ]
    rain_entries = [
        ("skin.json", json_bytes(rain_manifest)),
        ("idle.png", png_bytes(rain_idle)),
    ]
    mini_entries = [
        ("skin.json", json_bytes(mini_manifest)),
        ("idle.png", png_bytes(mini_idle)),
    ]

    # 4. 写出创作者套件
    (out / "角色扩展开发指南.md").write_bytes(extract_sdk_guide(script_path.parent))
    write_windows_utf8_zip(out / "cloud-default.zip", cloud_entries)
    write_windows_utf8_zip(out / "cloud-rain.zip", rain_entries)
    write_folder(out / "minimal-single-sprite", mini_entries)

    src_root = out / "source-example"
    write_folder(src_root / "cloud-default", cloud_entries)
    write_folder(src_root / "cloud-rain", rain_entries)
    (src_root / script_path.name).write_bytes(script_path.read_bytes())
    # Use the host's authoritative loader for offline validation of user-created packs.
    validator = script_path.parent / "Validate-CharacterPack.ps1"
    if not validator.is_file():
        validator = script_path.parent.parent / "Validate-CharacterPack.ps1"
    if not validator.is_file():
        raise RuntimeError("缺少 Validate-CharacterPack.ps1")
    (out / validator.name).write_bytes(validator.read_bytes())

    return out


def main(argv=None):
    parser = argparse.ArgumentParser(description="生成小丝侑第三方完整角色扩展创作者套件（仅依赖 Pillow）。")
    parser.add_argument("--output-dir", required=True, help="输出目录路径（须为空目录或新建目录）。")
    args = parser.parse_args(argv)
    try:
        out = generate_kit(Path(args.output_dir))
    except Exception as exc:
        print(f"生成失败：{exc}", file=sys.stderr)
        return 1
    print(f"已生成角色扩展创作者套件：{out}")
    print("包含：角色扩展开发指南.md、cloud-default.zip、cloud-rain.zip、minimal-single-sprite/、source-example/")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
