"""生成连续摸头、戳脸、拨呆毛、投喂与靠近探头五类细腻互动帧，四套衣装反应各异。"""

from math import cos, exp, pi, sin

import cv2
import numpy as np
from PIL import Image, ImageDraw

from ledge_frames import (blink_eyes_copy, draw_petal, draw_star_spark,
                          solve_elbow)
from standing_frames import (CHEEK, CHEST, HIP, INK, SCALE, SIZE, SKIN, STYLES,
                             X, Y, arm, bare_torso, ease, envelope, face, oval,
                             point, pose_arm, posture, stroke)


# 各套立绘头顶呆毛的局部坐标中心，用于局部弹簧弯折与回弹。
AHOGE_ANCHOR = {
    "original": (95.0, 26.0),
    "white": (96.0, 22.0),
    "navy": (94.0, 24.0),
    "star": (95.0, 23.0),
}


def draw_heart(draw, x, y, r, color="#ff8598"):
    """摸头或投喂满足时冒出的柔和小心心。"""
    if r < 1.0:
        return
    oval(draw, x - r * 0.48, y - r * 0.2, r * 0.55, r * 0.55, color)
    oval(draw, x + r * 0.48, y - r * 0.2, r * 0.55, r * 0.55, color)
    draw.polygon([point(x - r * 0.98, y - r * 0.05),
                  point(x + r * 0.98, y - r * 0.05),
                  point(x, y + r * 1.05)], fill=color)


def local_warp(image, dx_map, dy_map):
    """按局部偏移场做双线性重采样，只影响目标区域，不压扁整体。"""
    src_x = (X - dx_map).astype(np.float32)
    src_y = (Y - dy_map).astype(np.float32)
    pixels = cv2.remap(np.asarray(image.convert("RGBa")), src_x, src_y, cv2.INTER_LINEAR)
    return Image.frombytes("RGBa", SIZE, pixels.tobytes()).convert("RGBA")


def headpat_frames(idle, blink, outfit, count):
    """连续摸头：轻抬闭眼蹭手享受，松手后自然睁眼回正。"""
    style = STYLES[outfit]
    resting = bare_torso(idle, style, (-1, 1))
    blinking = blink_eyes_copy(resting, blink, style)
    frames = [idle]
    for i in range(1, count - 1):
        t = i / (count - 1)
        # 进入(0..0.16) -> 闭眼持续蹭手(0.16..0.78) -> 松开自然睁眼(0.78..1.0)。
        amount = envelope(t, 0.16, 0.80)
        closed = (0.14 <= t <= 0.78)
        rub = sin(4 * pi * max(0.0, min(1.0, (t - 0.14) / 0.64))) if closed else 0.0

        if outfit == "original":
            tilt = (4.5 + 5.0 * rub) * amount
            nod = (-2.0 + 1.8 * abs(rub)) * amount
            mood = "享受" if closed else "微笑"
        elif outfit == "white":
            tilt = (-3.0 + 3.2 * rub) * amount
            nod = (3.5 + 1.2 * abs(rub)) * amount
            mood = "享受" if closed else "害羞"
        elif outfit == "navy":
            # 前段略傲娇侧头，中段忍不住闭眼轻蹭，松手后故作淡定睁眼。
            tilt = (-5.5 if t < 0.28 else 3.5 * rub) * amount
            nod = (1.5 if closed else -1.0) * amount
            mood = "享受" if (closed and t > 0.28) else ("害羞" if t < 0.28 else "微笑")
        else:
            tilt = (6.5 * rub + 2.5) * amount
            nod = (-1.5 + 2.0 * cos(4 * pi * t)) * amount
            mood = "享受" if closed else "微笑"

        source = blinking if closed else resting
        portrait = face(source, style, mood, amount, closed)
        body = posture(portrait, style, nod, tilt, 0)

        layer = Image.new("RGBA", point(*SIZE))
        draw = ImageDraw.Draw(layer)
        shift = nod * 0.7
        if outfit == "original":
            pose_arm(draw, style, -1, amount, shift, 14, 120, 26, 134)
            pose_arm(draw, style, 1, amount, shift, 14, 120, 26, 134)
        elif outfit == "white":
            pose_arm(draw, style, -1, amount, shift, *CHEST)
            pose_arm(draw, style, 1, amount, shift, *CHEST)
        elif outfit == "navy":
            pose_arm(draw, style, -1, amount, shift, *HIP)
            pose_arm(draw, style, 1, amount, shift, 14, 126, 26, 134)
        else:
            pose_arm(draw, style, -1, amount, shift, 38 + 4 * rub, 128, 32, 132, 36)
            pose_arm(draw, style, 1, amount, shift, 38 - 4 * rub, 128, 32, 132, 36)

        # 摸头氛围小特效：仅在享受中段轻柔浮起。
        if 0.22 < t < 0.78:
            u = (t - 0.22) / 0.56
            fade = sin(pi * u)
            if outfit == "original":
                draw_heart(draw, style.center + 34, 48 - 16 * u, 5.2 * fade)
            elif outfit == "white":
                draw_petal(draw, style.center + 32 + 8 * sin(3 * pi * u), 44 - 10 * u, 4.4 * fade, angle=u * 3)
            elif outfit == "navy" and t > 0.34:
                draw_heart(draw, style.center - 34, 52 - 14 * u, 4.2 * fade, color="#ff96a8")
            elif outfit == "star":
                draw_star_spark(draw, style.center + 36, 46 - 14 * u, 4.8 * fade, angle=u * 5)

        body.alpha_composite(layer.resize(SIZE, Image.Resampling.LANCZOS))
        frames.append(body)
    return frames + [idle]


def poke_cheek_frames(idle, blink, outfit, count):
    """戳脸：局部右颊先轻陷再鼓腮害羞，不扭曲眼鼻与头型。"""
    style = STYLES[outfit]
    resting = bare_torso(idle, style, (-1, 1))
    blinking = blink_eyes_copy(resting, blink, style)
    cx, cy = style.center + 19.0, style.mouth - 2.0
    r2 = ((X - cx) / 14.0) ** 2 + ((Y - cy) / 11.0) ** 2
    cheek_field = np.exp(-r2)
    frames = [idle]
    for i in range(1, count - 1):
        t = i / (count - 1)
        # 先被戳轻凹(0.05..0.28)，随即鼓腮害羞(0.24..0.78)，末段回正。
        indent = sin(pi * max(0.0, min(1.0, (t - 0.04) / 0.24)))
        puff = envelope(t, 0.26, 0.78)
        amount = envelope(t, 0.14, 0.80)

        dx_map = (-3.6 * indent + 4.2 * puff) * cheek_field
        dy_map = (0.8 * indent - 0.9 * puff) * cheek_field

        closed = (outfit == "white" and 0.28 < t < 0.62) or (outfit == "original" and 0.14 < t < 0.26)
        source = blinking if closed else resting
        warped = local_warp(source, dx_map, dy_map)
        mood = "微嗔" if (outfit == "navy" and t > 0.36) else "鼓腮"
        portrait = face(warped, style, mood, max(amount, puff), closed)

        tilt = {"original": -6.0 * indent + 4.5 * puff,
                "white": -4.0 * indent - 4.0 * puff,
                "navy": -3.5 * indent + 2.0 * puff,
                "star": -7.0 * indent + 6.5 * puff}[outfit]
        nod = (3.5 if outfit == "white" else 1.5) * puff
        body = posture(portrait, style, nod, tilt, 0)

        layer = Image.new("RGBA", point(*SIZE))
        draw = ImageDraw.Draw(layer)
        shift = nod * 0.7
        if outfit == "original":
            pose_arm(draw, style, -1, puff, shift, *CHEEK)
            pose_arm(draw, style, 1, puff, shift, *CHEEK)
        elif outfit == "white":
            pose_arm(draw, style, -1, amount, shift, *CHEST)
            pose_arm(draw, style, 1, amount, shift, *CHEEK)
        elif outfit == "navy":
            pose_arm(draw, style, -1, amount, shift, *HIP)
            pose_arm(draw, style, 1, puff, shift, 24, 106, 32, 128)
        else:
            pose_arm(draw, style, -1, puff, shift, *CHEEK)
            pose_arm(draw, style, 1, puff, shift, 26, 104, 33, 127)
            if 0.15 < t < 0.65:
                u = (t - 0.15) / 0.50
                draw_star_spark(draw, style.center + 38, 66 - 10 * u, 4.0 * sin(pi * u), angle=u * 4)

        body.alpha_composite(layer.resize(SIZE, Image.Resampling.LANCZOS))
        frames.append(body)
    return frames + [idle]


def flick_ahoge_frames(idle, blink, outfit, count):
    """拨呆毛：头顶呆毛局部受力弯折后阻尼回弹，四套服装呈不同小脾气/害羞反应。"""
    style = STYLES[outfit]
    resting = bare_torso(idle, style, (-1, 1))
    blinking = blink_eyes_copy(resting, blink, style)
    ax, ay = AHOGE_ANCHOR[outfit]
    # 仅作用于头顶发丝/呆毛区域，绝不波及额头与眼睛。
    ahoge_zone = np.exp(-(((X - ax) / 17.0) ** 2 + ((Y - ay) / 15.0) ** 2)) * np.clip((ay + 18.0 - Y) / 14.0, 0.0, 1.0)
    frames = [idle]
    for i in range(1, count - 1):
        t = i / (count - 1)
        amount = envelope(t, 0.16, 0.78)
        if t < 0.22:
            # 拨动按弯阶段。
            bend = ease(t / 0.22)
        else:
            # 松手阻尼弹簧回弹。
            u = (t - 0.22) / 0.78
            bend = cos(5.5 * pi * u) * exp(-3.4 * u)

        dx_map = (10.5 * bend) * ahoge_zone
        dy_map = (4.5 * abs(bend)) * ahoge_zone
        closed = (outfit == "white" and 0.35 < t < 0.56)
        source = blinking if closed else resting
        warped = local_warp(source, dx_map, dy_map)

        mood = {"original": "微嗔", "white": "害羞", "navy": "微嗔", "star": "鼓腮"}[outfit]
        portrait = face(warped, style, mood, amount, closed)
        tilt = {"original": 4.5 * bend + 3.0 * amount,
                "white": -4.0 * amount,
                "navy": 2.5 * bend,
                "star": -6.0 * amount + 3.5 * bend}[outfit]
        nod = (2.0 if outfit == "white" else -1.5 * abs(bend)) * amount
        body = posture(portrait, style, nod, tilt, 0)

        layer = Image.new("RGBA", point(*SIZE))
        draw = ImageDraw.Draw(layer)
        shift = nod * 0.7
        if outfit == "original":
            # 双手抬到头顶想按住弹回的呆毛。
            pose_arm(draw, style, -1, amount, shift, 26, 78, 36, 108)
            pose_arm(draw, style, 1, amount, shift, 26, 78, 36, 108)
        elif outfit == "white":
            pose_arm(draw, style, -1, amount, shift, 14, 140, 26, 136)
            pose_arm(draw, style, 1, amount, shift, 8, style.mouth + 8, 25, 132)
        elif outfit == "navy":
            # 左手叉腰，右手利落抚平呆毛。
            pose_arm(draw, style, -1, amount, shift, *HIP)
            pose_arm(draw, style, 1, amount, shift, 18, 72, 34, 104)
        else:
            pose_arm(draw, style, -1, amount, shift, 34, 118, 30, 132)
            pose_arm(draw, style, 1, amount, shift, 24, 82, 35, 110)

        # 回弹瞬间的小震动弧线/星屑，增强呆毛弹跳可读性。
        if 0.18 < t < 0.68:
            u = (t - 0.18) / 0.50
            fade = sin(pi * u)
            if outfit == "star":
                draw_star_spark(draw, ax + 14 + 14 * u, ay + 4 - 12 * sin(pi * u), 3.8 * fade, angle=u * 5)
            else:
                arc_x = ax + 14 * (1 if bend >= 0 else -1)
                stroke(draw, [(arc_x, ay - 6), (arc_x + 4 * (1 if bend >= 0 else -1), ay), (arc_x, ay + 6)],
                       (232, 142, 110, round(200 * fade)), 1.5)

        body.alpha_composite(layer.resize(SIZE, Image.Resampling.LANCZOS))
        frames.append(body)
    return frames + [idle]


def draw_treat(draw, x, y, outfit, bite_ratio):
    """按四套服装绘制投喂点心，bite_ratio 从 0 到 1 表示逐步吃掉。"""
    scale = max(0.0, 1.0 - bite_ratio)
    if scale < 0.15:
        return
    if outfit == "original":
        # 奶油草莓小蛋糕。
        r = 10.5 * scale
        draw.rounded_rectangle([point(x - r, y - r * 0.65), point(x + r, y + r * 0.5)],
                               radius=max(2, round(6 * scale)), fill="#f4b66d", outline=INK, width=3)
        stroke(draw, [(x - r * 0.85, y - r * 0.05), (x + r * 0.85, y - r * 0.05)], "#fff4d9", max(1.0, 2.5 * scale))
        oval(draw, x, y - r * 0.85, 3.6 * scale, 3.6 * scale, "#d94a44", INK, max(0.8, 1.0 * scale))
    elif outfit == "white":
        # 粉色双层马卡龙。
        rx, ry = 10.0 * scale, 4.4 * scale
        oval(draw, x, y - 3.2 * scale, rx, ry, "#faa8be", INK, max(0.8, 1.2 * scale))
        oval(draw, x, y + 3.2 * scale, rx, ry, "#ffc5d2", INK, max(0.8, 1.2 * scale))
        stroke(draw, [(x - rx * 0.85, y), (x + rx * 0.85, y)], "#fff7dc", max(1.0, 2.6 * scale))
    elif outfit == "navy":
        # 学院风夹心三明治。
        r = 11.0 * scale
        draw.polygon([point(x - r, y + r * 0.6), point(x + r * 0.9, y - r * 0.9), point(x + r * 0.9, y + r * 0.6)],
                     fill="#ffdc94", outline=INK, width=3)
        stroke(draw, [(x - r * 0.6, y + r * 0.15), (x + r * 0.8, y + r * 0.15)], "#86ac50", max(1.0, 2.2 * scale))
    else:
        # 星夜蜂蜜星形曲奇。
        r = 12.0 * scale
        pts = [point(x + (r if k % 2 == 0 else r * 0.52) * sin(k * pi / 5),
                     y - (r if k % 2 == 0 else r * 0.52) * cos(k * pi / 5)) for k in range(10)]
        draw.polygon(pts, fill="#ffcf5c", outline=INK, width=3)


def feed_frames(idle, blink, outfit, count):
    """投喂：右侧接过糕点 -> 送嘴咬下 -> 闭眼满足咀嚼 -> 擦嘴回正。"""
    style = STYLES[outfit]
    resting = bare_torso(idle, style, (-1, 1))
    blinking = blink_eyes_copy(resting, blink, style)
    frames = [idle]
    for i in range(1, count - 1):
        t = i / (count - 1)
        # 四段：接过(0..0.24) -> 张口咬下(0.24..0.42) -> 咀嚼(0.42..0.72) -> 擦嘴(0.72..0.94)。
        if t < 0.24:
            u = ease(t / 0.24)
            mood, closed, amount = "张嘴", False, u * 0.7
            nod, tilt = -2.0 * u, 4.0 * u
            treat_x = style.center + 54.0 - 24.0 * u
            treat_y = 124.0 + 4.0 * sin(pi * u)
            bite_ratio = 0.0
        elif t < 0.42:
            u = ease((t - 0.24) / 0.18)
            mood, closed, amount = "张嘴", False, 0.7 + 0.3 * sin(pi * u)
            nod, tilt = 2.0 * u, 4.0 * (1.0 - u)
            treat_x = style.center + 30.0 * (1.0 - u)
            treat_y = 124.0 - (124.0 - (style.mouth + 5.0)) * u
            bite_ratio = max(0.0, (u - 0.55) / 0.45)
        elif t < 0.72:
            u = (t - 0.42) / 0.30
            mood, closed, amount = "咀嚼", True, 0.92
            nod = 2.4 * sin(6 * pi * u)
            tilt = (3.5 if outfit == "star" else 2.2) * sin(4 * pi * u)
            treat_x, treat_y, bite_ratio = style.center, style.mouth + 6.0, 1.0
        else:
            u = (t - 0.72) / 0.28
            wipe_env = sin(pi * min(1.0, u / 0.85))
            mood, closed, amount = "微笑", (u < 0.35), 0.75 * (1.0 - ease((u - 0.7) / 0.3))
            nod, tilt = 1.5 * wipe_env, (-3.0 if outfit == "white" else 2.5) * wipe_env
            treat_x, treat_y, bite_ratio = style.center, style.mouth + 6.0, 1.0

        source = blinking if closed else resting
        chew_phase = 8 * pi * max(0.0, (t - 0.42) / 0.30)
        portrait = face(source, style, mood, amount, closed, chew_phase)
        # 咀嚼阶段给双颊一点微小鼓动，提升生动感。
        if 0.42 <= t < 0.72:
            pulse = 1.6 * abs(sin(chew_phase * 0.5))
            c_field = (np.exp(-(((X - (style.center - 17)) / 10.0) ** 2 + ((Y - (style.mouth - 1)) / 9.0) ** 2))
                       - np.exp(-(((X - (style.center + 17)) / 10.0) ** 2 + ((Y - (style.mouth - 1)) / 9.0) ** 2)))
            portrait = local_warp(portrait, -pulse * c_field, np.zeros_like(c_field))

        body = posture(portrait, style, nod, tilt, 0)
        layer = Image.new("RGBA", point(*SIZE))
        draw = ImageDraw.Draw(layer)
        shift = nod * 0.7

        if t < 0.42:
            # 接过并送入口中。
            arm_amt = ease(t / 0.18)
            r_reach = treat_x - style.center + 8.0
            if outfit == "original":
                pose_arm(draw, style, -1, arm_amt, shift, max(8.0, 26.0 - r_reach * 0.3), treat_y + 7, 28, 132)
                pose_arm(draw, style, 1, arm_amt, shift, max(10.0, r_reach), treat_y + 6, 34, 130)
            elif outfit == "white":
                pose_arm(draw, style, -1, arm_amt, shift, *CHEST)
                pose_arm(draw, style, 1, arm_amt, shift, max(10.0, r_reach), treat_y + 6, 32, 130)
            elif outfit == "navy":
                pose_arm(draw, style, -1, arm_amt, shift, *HIP)
                pose_arm(draw, style, 1, arm_amt, shift, max(10.0, r_reach), treat_y + 5, 33, 129)
            else:
                pose_arm(draw, style, -1, arm_amt, shift, 28, 132, 30, 134)
                pose_arm(draw, style, 1, arm_amt, shift, max(10.0, r_reach), treat_y + 6, 34, 130)
            draw_treat(draw, treat_x, treat_y + shift, outfit, bite_ratio)
        elif t < 0.72:
            # 咀嚼阶段各自的自然手势与幸福氛围，尾段缓落衔接擦嘴动作。
            u = (t - 0.42) / 0.30
            chew_amt = 1.0 - 0.82 * ease((u - 0.76) / 0.24)
            if outfit == "original":
                pose_arm(draw, style, -1, chew_amt, shift, 18, 114 + 2 * sin(6 * pi * u), 28, 131)
                pose_arm(draw, style, 1, chew_amt, shift, 18, 114 - 2 * sin(6 * pi * u), 28, 131)
                draw_heart(draw, style.center + 32, 56 - 10 * u, 4.5 * sin(pi * u))
            elif outfit == "white":
                pose_arm(draw, style, -1, chew_amt, shift, *CHEST)
                pose_arm(draw, style, 1, chew_amt, shift, *CHEEK)
                draw_petal(draw, style.center + 30, 62 - 8 * u, 3.8 * sin(pi * u), angle=u * 3)
            elif outfit == "navy":
                pose_arm(draw, style, -1, chew_amt, shift, *HIP)
                pose_arm(draw, style, 1, chew_amt, shift, 14, 124, 26, 134)
            else:
                pose_arm(draw, style, -1, chew_amt, shift, 32, 124, 30, 132)
                pose_arm(draw, style, 1, chew_amt, shift, 32, 124, 30, 132)
                draw_star_spark(draw, style.center + 34, 58 - 12 * u, 4.6 * sin(pi * u), angle=u * 5)
        else:
            # 擦嘴阶段：右手轻扫嘴角（白裙额外带一块小手帕），末段自然放下。
            u = (t - 0.72) / 0.28
            wipe = envelope(u, 0.25, 0.70)
            sweep = 6.0 * sin(3 * pi * min(1.0, u / 0.85))
            if outfit == "white":
                pose_arm(draw, style, -1, wipe, shift, *CHEST)
            elif outfit == "navy":
                pose_arm(draw, style, -1, wipe, shift, *HIP)
            else:
                pose_arm(draw, style, -1, wipe * 0.5, shift, 24, 138, 28, 136)
            pose_arm(draw, style, 1, wipe, shift, 6.0 + sweep * 0.5, style.mouth + 7.0, 26, 130)
            if outfit == "white" and wipe > 0.25:
                hx = style.center + 4.0 + sweep * 0.5
                hy = style.mouth + 5.0 + shift
                draw.polygon([point(hx - 6, hy - 4), point(hx + 6, hy - 4),
                              point(hx + 4, hy + 6), point(hx - 5, hy + 5)],
                             fill="#fffdfb", outline="#cbb2ba", width=2)

        body.alpha_composite(layer.resize(SIZE, Image.Resampling.LANCZOS))
        frames.append(body)
    return frames + [idle]


def peek_frames(idle, blink, outfit, count):
    """靠近探头：久未互动时从右侧贴边探身张望，吸引注意后缓步退回。"""
    style = STYLES[outfit]
    resting = bare_torso(idle, style, (-1, 1))
    blinking = blink_eyes_copy(resting, blink, style)
    frames = [idle]
    for i in range(1, count - 1):
        t = i / (count - 1)
        amount = envelope(t, 0.22, 0.78)
        closed = (0.48 < t < 0.56)
        source = blinking if closed else resting
        portrait = face(source, style, "探头", amount, closed)

        # 躯干微靠右沿，头部顺势向左内侧探出并轻轻歪头。
        lean = {"original": -11.0, "white": -7.5, "navy": -8.5, "star": -12.5}[outfit] * amount
        nod = (2.5 + 1.2 * sin(4 * pi * t)) * amount
        body = posture(portrait, style, nod, lean, 0)
        # 水平微偏右再令上身轻向内探，呼应右侧边缘探头基准。
        shift_x = (16.0 - 5.0 * sin(pi * t)) * amount
        upper = np.clip((164.0 - Y) / 68.0, 0.0, 1.0)
        body = local_warp(body, shift_x * (1.0 - 0.35 * upper), np.zeros_like(Y))

        layer = Image.new("RGBA", point(*SIZE))
        draw = ImageDraw.Draw(layer)
        shift = nod * 0.7
        l_sh = np.array((style.shoulder[0] + shift_x * 0.72, style.shoulder[1] + shift), dtype=float)
        r_sh = np.array((2 * style.center - style.shoulder[0] + shift_x * 0.72, style.shoulder[1] + shift), dtype=float)
        l_rest = np.array((style.center - 30.0 + shift_x * 0.72, 148.0 + shift), dtype=float)
        r_rest = np.array((style.center + 30.0 + shift_x * 0.72, 148.0 + shift), dtype=float)

        if outfit == "original":
            # 双手轻扒右侧边缘，好奇歪头探望。
            l_tgt = np.array((style.center + 18 + shift_x, 126 + shift))
            r_tgt = np.array((min(168.0, style.center + 54 + shift_x), 114 + shift))
            l_w = l_rest + (l_tgt - l_rest) * amount
            r_w = r_rest + (r_tgt - r_rest) * amount
            arm(draw, style, l_sh, solve_elbow(l_sh, l_w, -0.7), l_w)
            arm(draw, style, r_sh, solve_elbow(r_sh, r_w, 0.7), r_w)
        elif outfit == "white":
            # 左手轻抵脸颊/胸口，右手轻扶右沿羞怯探头。
            l_tgt = np.array((style.center - 6 + shift_x * 0.65, 114 + shift))
            r_tgt = np.array((min(168.0, style.center + 52 + shift_x), 124 + shift))
            l_w = l_rest + (l_tgt - l_rest) * amount
            r_w = r_rest + (r_tgt - r_rest) * amount
            arm(draw, style, l_sh, solve_elbow(l_sh, l_w, -0.8), l_w)
            arm(draw, style, r_sh, solve_elbow(r_sh, r_w, 0.7), r_w)
        elif outfit == "navy":
            # 左手叉腰，右手稳扶右沿专注打量。
            l_tgt = np.array((style.center - 20 + shift_x * 0.7, 136 + shift))
            r_tgt = np.array((min(168.0, style.center + 54 + shift_x), 112 + shift))
            l_w = l_rest + (l_tgt - l_rest) * amount
            r_w = r_rest + (r_tgt - r_rest) * amount
            arm(draw, style, l_sh, solve_elbow(l_sh, l_w, -0.8), l_w)
            arm(draw, style, r_sh, solve_elbow(r_sh, r_w, 0.7), r_w)
        else:
            # 星夜斗篷左手在脸侧俏皮轻挥招手，右手扶边。
            wave = sin(6 * pi * t)
            l_tgt = np.array((style.center - 30 + shift_x * 0.65 + 4 * wave, 102 + shift))
            r_tgt = np.array((min(168.0, style.center + 52 + shift_x), 120 + shift))
            l_w = l_rest + (l_tgt - l_rest) * amount
            r_w = r_rest + (r_tgt - r_rest) * amount
            arm(draw, style, l_sh, solve_elbow(l_sh, l_w, -0.7), l_w, -25 + 12 * wave, 0.85 * amount)
            arm(draw, style, r_sh, solve_elbow(r_sh, r_w, 0.7), r_w)
            if amount > 0.4:
                draw_star_spark(draw, style.center - 36 + shift_x * 0.5, 68 + 4 * wave, 4.2 * amount, angle=t * 6)

        body.alpha_composite(layer.resize(SIZE, Image.Resampling.LANCZOS))
        frames.append(body)
    return frames + [idle]


TOUCH_ACTIONS = {
    "连续摸头": headpat_frames,
    "戳脸": poke_cheek_frames,
    "拨呆毛": flick_ahoge_frames,
    "投喂": feed_frames,
    "靠近探头": peek_frames,
}


def touch_frames(idle, blink, outfit, action, count):
    """分派互动类精细动作生成。"""
    return TOUCH_ACTIONS[action](idle, blink, outfit, count)
