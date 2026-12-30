"""生成窗沿、悬挂、下落与甩动晕眩等物理姿势，统一右向基准并保持四套衣装差异。"""

from math import atan2, cos, pi, radians, sin, sqrt

import cv2
import numpy as np
from PIL import Image, ImageDraw

from standing_frames import (INK, SCALE, SIZE, SKIN, STYLES, X, Y, arm,
                             bare_torso, ease, envelope, face, oval, point,
                             posture, stroke)
from walk_frames import OUTFITS as SIDE_OUTFITS, prepare as walk_prepare, torso_and_arm, turn_head


# 四套服装的裙摆/衣摆基准线、真实髋部锚点、手臂固定两段骨长与配饰配色。
HEM_Y = {"original": 161, "white": 173, "navy": 160, "star": 163}
HIP_Y = {"original": 151, "white": 154, "navy": 150, "star": 153}
SIT_TY = {"original": -3.0, "white": -4.0, "navy": -2.0, "star": -5.0}
# 侧身攀爬单次发力上升量（源像素）与双步完整周期总上升量，须与 PetPhysics.cs 严格一致。
CLIMB_STEP_PX = 25.0
CLIMB_CYCLE_PX = 2.0 * CLIMB_STEP_PX
SIDE_PIVOT = (98.0, 114.0)
SIDE_WALL_PALM_X = 167.8
SIDE_WALL_TOE_X = 173.0
# 侧身抓墙、攀爬与翻窗共用的四套肩/髋原始描点与微后仰参数（变换后肩约 132~135、髋约 137~140、头最右 <=163）。
SIDE_CLIMB_CFG = {
    "original": {"tx": 34.0, "angle": -14.0, "tilt": 1.6,
                 "near_sh": (99.0, 112.0), "far_sh": (103.0, 110.0),
                 "near_hip": (95.0, 150.0), "far_hip": (98.0, 148.0),
                 "hand_top": 98.0, "toe_top": 162.0},
    "white": {"tx": 34.0, "angle": -12.8, "tilt": 1.0,
              "near_sh": (99.5, 117.0), "far_sh": (103.5, 115.0),
              "near_hip": (95.0, 155.0), "far_hip": (98.0, 153.0),
              "hand_top": 102.5, "toe_top": 167.0},
    "navy": {"tx": 34.0, "angle": -13.5, "tilt": 1.4,
             "near_sh": (99.0, 112.0), "far_sh": (103.0, 110.0),
             "near_hip": (94.5, 151.0), "far_hip": (97.5, 149.0),
             "hand_top": 98.0, "toe_top": 163.0},
    "star": {"tx": 34.0, "angle": -14.2, "tilt": 1.6,
             "near_sh": (100.0, 120.0), "far_sh": (104.0, 118.0),
             "near_hip": (95.5, 154.0), "far_hip": (98.5, 152.0),
             "hand_top": 105.0, "toe_top": 166.0},
}
# 固定上臂/前臂骨长（像素，与原立绘及挥手比例对齐，约 17~19px/段）。
ARM_BONES = {
    "original": (18.5, 18.0),
    "white": (17.8, 17.2),
    "navy": (18.5, 18.0),
    "star": (18.0, 17.5),
}
STRAP_PALETTE = {
    "original": {"strap": "#d99b66", "stripe": "#fff4e2", "ring": "#e8b85c", "clasp": "#b9863a"},
    "white": {"strap": "#f3dce3", "stripe": "#fff9fb", "ring": "#e5c88e", "clasp": "#b38c67"},
    "navy": {"strap": "#3b3e58", "stripe": "#f6efe2", "ring": "#d8c495", "clasp": "#7c725e"},
    "star": {"strap": "#67438a", "stripe": "#f3d27c", "ring": "#efc86e", "clasp": "#9e7b42"},
}
LEG_PALETTE = {
    "original": {"sock": "#fff7eb", "shoe": "#e7a632", "trim": "#fff1da"},
    "white": {"sock": "#fff7eb", "shoe": "#f3e4e6", "trim": "#ab808a"},
    "navy": {"sock": "#fff7eb", "shoe": "#d89a32", "trim": "#fff1da"},
    "star": {"sock": "#7d559b", "shoe": "#694087", "trim": "#e9bd6f"},
}


def shade(hex_color, factor=0.84):
    """远侧肢体轻微压暗，增强前后层次。"""
    r = int(hex_color[1:3], 16)
    g = int(hex_color[3:5], 16)
    b = int(hex_color[5:7], 16)
    return (round(r * factor), round(g * factor), round(b * factor))


def strip_legs(image, outfit):
    """沿裙摆自然弧线移除站姿直腿，保留完整上半身、脸发与衣饰。"""
    style = STYLES[outfit]
    hem = HEM_Y[outfit]
    curve = hem + 2.5 * np.cos(np.clip((X - style.center) / 36.0, -1.0, 1.0) * (pi / 2.0))
    keep = np.clip((curve + 1.0 - Y) / 1.8, 0.0, 1.0)
    data = np.asarray(image.convert("RGBA")).copy()
    data[:, :, 3] = np.rint(data[:, :, 3].astype(np.float32) * keep).astype(np.uint8)
    return Image.fromarray(data, "RGBA")


def warp_rigid(image, pivot, tx=0.0, ty=0.0, angle_deg=0.0, scale=1.0):
    """等比刚体变换，避免整张压扁，保证头部与五官比例自然。"""
    rad = radians(angle_deg)
    c, s = cos(rad), sin(rad)
    inv_scale = 1.0 / max(0.2, float(scale))
    dx = (X - (pivot[0] + tx)) * inv_scale
    dy = (Y - (pivot[1] + ty)) * inv_scale
    src_x = (pivot[0] + c * dx + s * dy).astype(np.float32)
    src_y = (pivot[1] - s * dx + c * dy).astype(np.float32)
    pixels = cv2.remap(np.asarray(image.convert("RGBa")), src_x, src_y, cv2.INTER_LINEAR)
    return Image.frombytes("RGBa", SIZE, pixels.tobytes()).convert("RGBA")


def map_joint(pt, pivot, tx=0.0, ty=0.0, angle_deg=0.0, scale=1.0):
    """与 warp_rigid 严格对应的正向关节坐标映射，防止手脚与躯干断层。"""
    rad = radians(angle_deg)
    c, s = cos(rad), sin(rad)
    dx = (pt[0] - pivot[0]) * scale
    dy = (pt[1] - pivot[1]) * scale
    return np.array((pivot[0] + tx + c * dx - s * dy,
                     pivot[1] + ty + s * dx + c * dy), dtype=float)


def billow_hem(image, outfit, flare=0.0, sway=0.0, lift=0.0):
    """只让裙摆、斗篷下缘和发尾随气流或惯性摆动，面部与眼部保持固定。"""
    style = STYLES[outfit]
    neck = style.mouth + 8
    lower = np.clip((Y - (neck + 16)) / 56.0, 0.0, 1.0) ** 1.4
    hem_zone = np.clip((Y - (HEM_Y[outfit] - 32)) / 36.0, 0.0, 1.0)
    spread = 1.0 + flare * hem_zone
    src_x = style.center + (X - style.center) / np.maximum(0.65, spread) - sway * lower
    src_y = Y + lift * hem_zone * (0.35 + 0.65 * np.clip(abs(X - style.center) / 34.0, 0.0, 1.0))
    pixels = cv2.remap(np.asarray(image.convert("RGBa")), src_x.astype(np.float32),
                       src_y.astype(np.float32), cv2.INTER_LINEAR)
    return Image.frombytes("RGBa", SIZE, pixels.tobytes()).convert("RGBA")


def solve_arm_ik(shoulder, target_wrist, side, outfit="original", scale=1.0,
                 elbow_pref=None, min_ratio=0.44, max_ratio=0.96):
    """固定两段自然骨长的二连杆 IK，带腕距上下限、近距透视微缩与稳定向外/下屈肘选解。"""
    shoulder = np.asarray(shoulder, dtype=float)
    target_wrist = np.asarray(target_wrist, dtype=float)
    upper_base, lower_base = ARM_BONES[outfit]
    l1_full = upper_base * scale
    l2_full = lower_base * scale
    reach = l1_full + l2_full

    delta = target_wrist - shoulder
    raw_dist = float(np.linalg.norm(delta))
    if raw_dist < 1e-4:
        unit = np.array((0.25 * side, 0.97), dtype=float)
        unit /= float(np.linalg.norm(unit))
    else:
        unit = delta / raw_dist

    d_min = max(abs(l1_full - l2_full) + 2.5 * scale, reach * min_ratio)
    d_max = reach * max_ratio
    dist = max(d_min, min(d_max, raw_dist))
    wrist = shoulder + unit * dist

    # 近距时模拟前臂朝镜头方向的轻微透视缩短，避免锐角尖肘。
    close_t = max(0.0, min(1.0, (0.74 * reach - dist) / max(1.0, 0.36 * reach)))
    foreshorten = 1.0 - 0.24 * close_t
    l1 = max(l1_full * foreshorten, (dist + 1.4 * scale) * 0.51)
    l2 = max(l2_full * foreshorten, (dist + 1.4 * scale) * 0.49)
    # 保证总骨长略大于腕距，避免退化或数值越界。
    if l1 + l2 < dist + 0.8 * scale:
        k = (dist + 0.8 * scale) / max(1e-4, l1 + l2)
        l1 *= k
        l2 *= k

    along = (l1 * l1 - l2 * l2 + dist * dist) / (2.0 * dist)
    along = max(0.15 * dist, min(0.85 * dist, along))
    h_sq = max(0.0, l1 * l1 - along * along)
    # 限制肘部外凸上限，杜绝尖锐反折。
    height = min(sqrt(h_sq), dist * 0.68)

    normal = np.array((-unit[1], unit[0]), dtype=float)
    pref = np.asarray(elbow_pref if elbow_pref is not None else (0.74 * side, 0.67), dtype=float)
    pref_norm = float(np.linalg.norm(pref))
    if pref_norm > 1e-4:
        pref = pref / pref_norm
    sign = 1.0 if float(np.dot(normal, pref)) >= 0.0 else -1.0
    elbow = shoulder + unit * along + normal * (height * sign)
    return elbow, wrist


def solve_arm_for_palm(shoulder, target_palm, side, outfit="original", scale=1.0,
                       elbow_pref=None, min_ratio=0.44, max_ratio=0.96):
    """以掌心目标点反推腕部并执行固定骨长两段 IK，使掌心精准贴合抓点且不拉长手臂。"""
    shoulder = np.asarray(shoulder, dtype=float)
    target_palm = np.asarray(target_palm, dtype=float)
    palm_off = 5.0 * scale
    vec = target_palm - shoulder
    dist = max(1.0, float(np.linalg.norm(vec)))
    est_wrist = target_palm - (vec / dist) * palm_off
    el0, wr0 = solve_arm_ik(shoulder, est_wrist, side, outfit, scale, elbow_pref, min_ratio, max_ratio)
    forearm = wr0 - el0
    f_len = max(1.0, float(np.linalg.norm(forearm)))
    adj_wrist = target_palm - (forearm / f_len) * palm_off
    el, wr = solve_arm_ik(shoulder, adj_wrist, side, outfit, scale, elbow_pref, min_ratio, max_ratio)
    forearm = wr - el
    f_len = max(1.0, float(np.linalg.norm(forearm)))
    palm = wr + (forearm / f_len) * palm_off
    return el, wr, palm


def solve_elbow(shoulder, wrist, bend_dir=1.0, seg_ratio=0.52):
    """根据肩腕两点解析自然弯曲的肘部坐标，保持手臂连贯。"""
    shoulder = np.asarray(shoulder, dtype=float)
    wrist = np.asarray(wrist, dtype=float)
    delta = wrist - shoulder
    dist = max(1.0, float(np.linalg.norm(delta)))
    mid = shoulder + delta * seg_ratio
    perp = np.array((-delta[1], delta[0]), dtype=float) / dist
    arch = min(14.0, max(3.0, 22.0 - dist * 0.28)) * bend_dir
    return mid + perp * arch


def draw_ik_arm(draw, style, outfit, shoulder, target_wrist, side,
                palm_angle=None, opening=0, scale=1.0, elbow_pref=None,
                min_ratio=0.44, max_ratio=0.96):
    """按固定骨长两段 IK 解析肘腕并绘制手臂，显式传入侧别防止躯干偏移后掌心/袖口错向。"""
    elbow, wrist = solve_arm_ik(shoulder, target_wrist, side, outfit, scale, elbow_pref, min_ratio, max_ratio)
    arm(draw, style, shoulder, elbow, wrist, palm_angle, opening, scale=scale, side=side)
    return elbow, wrist


def blend_arm_fk(shoulder, el_a, wr_a, el_b, wr_b, t):
    """上臂按绝对方向角最短弧插值，前臂按相对上臂的有符号弯曲角线性插值，确保换弯必经伸直不反折。"""
    u = max(0.0, min(1.0, float(t)))
    shoulder = np.asarray(shoulder, dtype=float)
    up_a = np.asarray(el_a, dtype=float) - shoulder
    up_b = np.asarray(el_b, dtype=float) - shoulder
    lo_a = np.asarray(wr_a, dtype=float) - np.asarray(el_a, dtype=float)
    lo_b = np.asarray(wr_b, dtype=float) - np.asarray(el_b, dtype=float)

    la_up = max(1e-4, float(np.linalg.norm(up_a)))
    lb_up = max(1e-4, float(np.linalg.norm(up_b)))
    la_lo = max(1e-4, float(np.linalg.norm(lo_a)))
    lb_lo = max(1e-4, float(np.linalg.norm(lo_b)))

    aa_up = atan2(up_a[1], up_a[0])
    ab_up = atan2(up_b[1], up_b[0])
    up_diff = (ab_up - aa_up + pi) % (2.0 * pi) - pi
    up_ang = aa_up + up_diff * u
    up_len = la_up + (lb_up - la_up) * u

    # 两端前臂相对上臂的有符号弯曲角（[-pi, pi]），直接线性插值以经由 0 伸直换弯。
    bend_a = atan2(up_a[0] * lo_a[1] - up_a[1] * lo_a[0], up_a[0] * lo_a[0] + up_a[1] * lo_a[1])
    bend_b = atan2(up_b[0] * lo_b[1] - up_b[1] * lo_b[0], up_b[0] * lo_b[0] + up_b[1] * lo_b[1])
    lo_ang = up_ang + bend_a + (bend_b - bend_a) * u
    lo_len = la_lo + (lb_lo - la_lo) * u

    elbow = shoulder + np.array((up_len * cos(up_ang), up_len * sin(up_ang)), dtype=float)
    wrist = elbow + np.array((lo_len * cos(lo_ang), lo_len * sin(lo_ang)), dtype=float)
    return elbow, wrist


def draw_hang_strap(draw, top_anchor, palm_center, outfit, scale=1.0):
    """绘制从顶部锚点 y=14 垂下的简洁服装色细吊带与小金属抓环，供双手自然握持。"""
    top = np.asarray(top_anchor, dtype=float)
    palm = np.asarray(palm_center, dtype=float)
    pal = STRAP_PALETTE[outfit]

    ring_r = 5.4 * scale
    vec = palm - top
    dist = max(1.0, float(np.linalg.norm(vec)))
    strap_dir = vec / dist
    # 抓环下缘穿过掌心，吊带从顶锚拉直连接抓环顶扣。
    ring_center = palm - strap_dir * (ring_r * 0.85)
    ring_top = ring_center - strap_dir * (ring_r * 0.92)
    strap_start = top + strap_dir * (1.8 * scale)

    # 顶沿小固定扣（稳稳贴合 y=14）。
    oval(draw, top[0], top[1], 3.1 * scale, 2.2 * scale, pal["clasp"], INK, max(0.8, 1.0 * scale))
    # 简洁服装色细吊带与中线高光。
    stroke(draw, [strap_start, ring_top], INK, max(1.5, 4.4 * scale))
    stroke(draw, [strap_start, ring_top], pal["strap"], max(1.0, 2.5 * scale))
    stroke(draw, [strap_start, ring_top], pal["stripe"], max(0.6, 0.8 * scale))
    # 吊带与金属环衔接扣。
    oval(draw, ring_top[0], ring_top[1], 2.5 * scale, 2.0 * scale, pal["clasp"], INK, max(0.7, 0.9 * scale))
    # 小金属拉环（先画圆环，后绘制的手掌将自然握在环下缘）。
    ring_pts = [
        (ring_center[0] + ring_r * cos(2 * pi * k / 20),
         ring_center[1] + ring_r * 0.92 * sin(2 * pi * k / 20))
        for k in range(21)
    ]
    stroke(draw, ring_pts, INK, max(1.4, 3.0 * scale))
    stroke(draw, ring_pts, pal["ring"], max(0.9, 1.5 * scale))


def draw_leg_articulated(draw, hip, knee, ankle, outfit, far=False, toe_dir=1.0, scale=1.0):
    """从裙底髋部连续绘制大腿、膝盖、小腿、袜子与小皮鞋，无断层。"""
    hip = np.asarray(hip, dtype=float)
    knee = np.asarray(knee, dtype=float)
    ankle = np.asarray(ankle, dtype=float)
    pal = LEG_PALETTE[outfit]
    skin_col = shade(SKIN, 0.84) if far else SKIN
    sock_col = shade(pal["sock"], 0.84) if far else pal["sock"]
    shoe_col = shade(pal["shoe"], 0.84) if far else pal["shoe"]
    trim_col = shade(pal["trim"], 0.84) if far else pal["trim"]

    w_out = max(1.5, 13.5 * scale)
    w_in = max(1.2, 10.5 * scale)
    stroke(draw, [hip, knee, ankle], INK, w_out)
    stroke(draw, [hip, knee, ankle], skin_col, w_in)
    for joint in (hip, knee, ankle):
        oval(draw, joint[0], joint[1], w_in * 0.49, w_in * 0.49, skin_col)

    # 袜筒覆于小腿下半段。
    sock_top = knee * 0.52 + ankle * 0.48
    stroke(draw, [sock_top, ankle], INK, w_out)
    stroke(draw, [sock_top * 0.94 + ankle * 0.06, ankle], sock_col, w_in)
    if outfit == "star":
        mx, my = (sock_top + ankle) * 0.5
        r = 2.6 * scale
        draw.polygon([point(mx, my-r), point(mx+r*0.5, my-r*0.4), point(mx+r, my),
                      point(mx+r*0.5, my+r*0.4), point(mx, my+r), point(mx-r*0.5, my+r*0.4),
                      point(mx-r, my), point(mx-r*0.5, my-r*0.4)], fill=trim_col)

    # 鞋面沿脚踝朝向延伸，兼容正面、垂腿与右向攀爬姿态。
    shin = ankle - knee
    shin_len = max(1.0, float(np.linalg.norm(shin)))
    down = shin / shin_len
    fwd = np.array((toe_dir, 0.15), dtype=float)
    fwd /= max(1.0, float(np.linalg.norm(fwd)))
    foot_center = ankle + down * (4.5 * scale) + fwd * (3.2 * scale)
    rx = 7.4 * scale
    ry = 4.6 * scale
    oval(draw, foot_center[0], foot_center[1], rx, ry, shoe_col, INK, max(0.9, 1.5 * scale))
    stroke(draw, [foot_center - fwd * (4.2 * scale) + down * (1.8 * scale),
                  foot_center + fwd * (4.6 * scale) + down * (1.8 * scale)],
           trim_col, max(0.8, 1.1 * scale))


def draw_star_spark(draw, x, y, r, color="#ffd465", angle=0.0):
    """星夜斗篷或晕眩特效用的小星芒。"""
    if r < 0.8:
        return
    pts = [point(x + (r if i % 2 == 0 else r * 0.45) * sin(i * pi / 5 + angle),
                 y - (r if i % 2 == 0 else r * 0.45) * cos(i * pi / 5 + angle))
           for i in range(10)]
    draw.polygon(pts, fill=color, outline=INK, width=max(1, round(SCALE * 0.6)))


def draw_petal(draw, x, y, r, angle=0.0):
    """白花礼裙专属飘落小花瓣。"""
    if r < 0.8:
        return
    c, s = cos(angle), sin(angle)
    pts = [point(x + c * u * r - s * v * r, y + s * u * r + c * v * r)
           for u, v in ((0, -1.0), (0.65, -0.2), (0, 1.0), (-0.65, -0.2))]
    draw.polygon(pts, fill="#ffb9cc", outline="#bd7183", width=max(1, round(SCALE * 0.55)))


def compose_rig(torso_img, legs_fn, arms_fn, fx_fn=None, back_img=None):
    """按 远侧背景层 -> 腿部 -> 躯干与脸发 -> 近侧手臂 -> 前景小特效 顺序合成，绝无断层。"""
    canvas = Image.new("RGBA", SIZE)
    if back_img is not None:
        canvas.alpha_composite(back_img)
    if legs_fn is not None:
        leg_hi = Image.new("RGBA", point(*SIZE))
        legs_fn(ImageDraw.Draw(leg_hi))
        canvas.alpha_composite(leg_hi.resize(SIZE, Image.Resampling.LANCZOS))
    canvas.alpha_composite(torso_img)
    if arms_fn is not None:
        arm_hi = Image.new("RGBA", point(*SIZE))
        arms_fn(ImageDraw.Draw(arm_hi))
        canvas.alpha_composite(arm_hi.resize(SIZE, Image.Resampling.LANCZOS))
    if fx_fn is not None:
        fx_hi = Image.new("RGBA", point(*SIZE))
        fx_fn(ImageDraw.Draw(fx_hi))
        canvas.alpha_composite(fx_hi.resize(SIZE, Image.Resampling.LANCZOS))
    return canvas


def climb_half_lift(s):
    """单次发力半周期（0..1）内的归一化上升曲线：前 22% 短蓄力顿点、中段有力上提、末段交接缓冲。"""
    surge = ease((s - 0.22) / 0.64)
    return 0.05 * s + 0.95 * surge


def climb_cycle_progress(u):
    """双步攀爬完整周期（0..1）的累计归一化高度，与 PetPhysics.ClimbCycleProgress 严格同相位。"""
    whole = int(u // 1.0)
    frac = u - whole
    if frac < 0.5:
        return whole + 0.5 * climb_half_lift(frac * 2.0)
    return whole + 0.5 + 0.5 * climb_half_lift((frac - 0.5) * 2.0)


def shade_layer(image, factor=0.82):
    """压暗远侧手臂图层 RGB 亮度并保留透明通道，增强侧身攀爬前后层次。"""
    arr = np.asarray(image.convert("RGBA")).copy()
    arr[:, :, :3] = np.rint(arr[:, :, :3].astype(np.float32) * factor).astype(np.uint8)
    return Image.fromarray(arr, "RGBA")


def clean_side_torso(side, outfit):
    """复用走跑侧身躯干并清除原装/学院装衣襟前缘可能露出的远手皮肤残影。"""
    torso, _ = torso_and_arm(side, SIDE_OUTFITS[outfit])
    if outfit not in ("original", "navy"):
        return torso
    arr = np.asarray(torso.convert("RGBA")).copy()
    r = arr[:, :, 0]
    g = arr[:, :, 1]
    b = arr[:, :, 2]
    a = arr[:, :, 3]
    roi = (X >= 113) & (X <= 135) & (Y >= 130) & (Y <= 159)
    skin = roi & (a > 24) & (r > 215) & (g > 175) & (b > 145)
    if np.any(skin):
        mask = cv2.dilate(skin.astype(np.uint8) * 255, np.ones((5, 5), np.uint8)) > 0
        mask &= (X >= 111) & (X <= 137) & (Y >= 128) & (Y <= 161)
        arr[mask, 3] = 0
    return Image.fromarray(arr, "RGBA")


def tuck_white_climb_skirt(image):
    """白花礼裙侧身攀爬前将近墙侧（右半）裙摆柔和向左收进约 6.2px，保留花边且不超 x=174。"""
    y_w = np.clip((Y - 122.0) / 34.0, 0.0, 1.0) ** 1.3
    x_w = np.clip((X - 96.0) / 28.0, 0.0, 1.0) ** 1.2
    src_x = (X + 6.2 * y_w * x_w).astype(np.float32)
    pixels = cv2.remap(np.asarray(image.convert("RGBa")), src_x, Y, cv2.INTER_LINEAR)
    return Image.frombytes("RGBa", SIZE, pixels.tobytes()).convert("RGBA")


def draw_climb_leg(draw, hip, toe_target, outfit, far=False):
    """侧身攀爬两段固定骨长腿部 IK：膝盖朝墙前屈，鞋尖精准踩在 toe_target（<=x174）且不穿裙。"""
    hip = np.asarray(hip, dtype=float)
    toe = np.asarray(toe_target, dtype=float)
    # 鞋尖右缘严格对齐 toe[0]，脚踝自然衔接鞋背。
    foot_center = np.array((toe[0] - 6.8, toe[1] - 2.2), dtype=float)
    ankle = np.array((toe[0] - 10.2, toe[1] - 5.2), dtype=float)

    l_thigh, l_shin = 22.0, 21.5
    delta = ankle - hip
    raw_dist = max(1.0, float(np.linalg.norm(delta)))
    unit = delta / raw_dist
    dist = max(14.0, min((l_thigh + l_shin) * 0.975, raw_dist))
    ankle = hip + unit * dist
    foot_center = ankle + np.array((3.4, 3.0), dtype=float)
    if foot_center[0] + 6.8 > 173.8:
        shift_x = foot_center[0] + 6.8 - 173.8
        foot_center[0] -= shift_x
        ankle[0] -= shift_x

    along = (l_thigh * l_thigh - l_shin * l_shin + dist * dist) / (2.0 * dist)
    along = max(0.15 * dist, min(0.85 * dist, along))
    height = min(sqrt(max(0.0, l_thigh * l_thigh - along * along)), dist * 0.72)
    # 侧身朝右攀爬时膝盖始终朝右上（墙面方向）弯曲。
    normal = np.array((-unit[1], unit[0]), dtype=float)
    pref = np.array((0.88, -0.47), dtype=float)
    sign = 1.0 if float(np.dot(normal, pref)) >= 0.0 else -1.0
    knee = hip + unit * along + normal * (height * sign)
    if knee[0] > 165.0:
        knee[0] = 165.0

    pal = LEG_PALETTE[outfit]
    skin_col = shade(SKIN, 0.84) if far else SKIN
    sock_col = shade(pal["sock"], 0.84) if far else pal["sock"]
    shoe_col = shade(pal["shoe"], 0.84) if far else pal["shoe"]
    trim_col = shade(pal["trim"], 0.84) if far else pal["trim"]

    w_out, w_in = 13.0, 10.0
    stroke(draw, [hip, knee, ankle], INK, w_out)
    stroke(draw, [hip, knee, ankle], skin_col, w_in)
    for joint in (hip, knee, ankle):
        oval(draw, joint[0], joint[1], w_in * 0.49, w_in * 0.49, skin_col)

    sock_top = knee * 0.52 + ankle * 0.48
    stroke(draw, [sock_top, ankle], INK, w_out)
    stroke(draw, [sock_top * 0.94 + ankle * 0.06, ankle], sock_col, w_in)
    if outfit == "star":
        mx, my = (sock_top + ankle) * 0.5
        r = 2.5
        draw.polygon([point(mx, my - r), point(mx + r * 0.5, my - r * 0.4), point(mx + r, my),
                      point(mx + r * 0.5, my + r * 0.4), point(mx, my + r), point(mx - r * 0.5, my + r * 0.4),
                      point(mx - r, my), point(mx - r * 0.5, my - r * 0.4)], fill=trim_col)

    oval(draw, foot_center[0], foot_center[1], 6.8, 4.3, shoe_col, INK, 1.45)
    stroke(draw, [(foot_center[0] - 4.0, foot_center[1] + 1.7),
                  (foot_center[0] + 4.4, foot_center[1] + 1.7)], trim_col, 1.05)


def blink_eyes_copy(base_img, blink_img, style):
    """只替换眼周像素，避免眨眼切换时衣服抖动。"""
    eyes = (int(style.center) - 25, int(style.eye) - 10, int(style.center) + 26, int(style.eye) + 9)
    out = base_img.copy()
    out.paste(blink_img.crop(eyes), eyes)
    return out


def prepare_side_torso(side, outfit):
    """生成侧身抓墙、攀爬与翻窗共用的洁净侧身躯干；白花礼裙近墙侧裙摆柔和收进。"""
    if side is None:
        raise ValueError("侧身动作需要传入走跑侧身立绘素材")
    torso = clean_side_torso(side, outfit)
    if outfit == "white":
        torso = tuck_white_climb_skirt(torso)
    return torso


def compose_side_frame(body, style, outfit,
                       near_sh, near_el, near_wr,
                       far_sh, far_el, far_wr,
                       near_hip, near_toe, far_hip, far_toe, fx_fn=None):
    """按 压暗远臂 -> 压暗远腿 -> 近腿 -> 侧身躯干 -> 近臂 -> 点缀 合成侧身单帧。"""
    far_arm_hi = Image.new("RGBA", point(*SIZE))
    arm(ImageDraw.Draw(far_arm_hi), style, far_sh, far_el, far_wr, None, 0, side=1)
    far_arm_img = shade_layer(far_arm_hi.resize(SIZE, Image.Resampling.LANCZOS), 0.82)

    def draw_legs(draw):
        draw_climb_leg(draw, far_hip, far_toe, outfit, far=True)
        draw_climb_leg(draw, near_hip, near_toe, outfit, far=False)

    def draw_arms(draw):
        arm(draw, style, near_sh, near_el, near_wr, None, 0, side=1)

    return compose_rig(body, draw_legs, draw_arms, fx_fn, back_img=far_arm_img)


def edge_grab_frames(idle, blink, outfit, count, side=None):
    """侧身抓边：复用攀爬同源侧身躯干与分层，整段贴近攀爬 u=0 抓蹬位并叠加轻微呼吸。"""
    style = STYLES[outfit]
    torso_base = prepare_side_torso(side, outfit)
    cfg = SIDE_CLIMB_CFG[outfit]
    pivot = SIDE_PIVOT

    # 对齐攀爬 u=0 支撑位：双手掌心稳贴 x=167.8，双脚鞋尖稳贴 x=173.0（最右 <=174）。
    near_palm = np.array((SIDE_WALL_PALM_X, cfg["hand_top"]), dtype=float)
    far_palm = np.array((SIDE_WALL_PALM_X, cfg["hand_top"] + CLIMB_STEP_PX), dtype=float)
    far_toe = np.array((SIDE_WALL_TOE_X, cfg["toe_top"]), dtype=float)
    near_toe = np.array((SIDE_WALL_TOE_X, cfg["toe_top"] + CLIMB_STEP_PX), dtype=float)
    frames = []

    for i in range(count):
        u = i / count
        phase = 2.0 * pi * u
        breath = sin(phase)
        # i=0 精确对齐攀爬 u=0，其余帧仅在左侧与纵向上做轻微呼吸，绝不越过 x=174。
        tx = cfg["tx"] - 0.7 * (0.5 - 0.5 * cos(phase))
        ty = 0.8 * breath
        angle = cfg["angle"] - 0.8 * breath
        body = billow_hem(torso_base, outfit,
                          flare=0.05 if outfit == "star" else 0.02,
                          sway=(-3.0 if outfit == "star" else -1.3) * (0.55 + 0.35 * breath),
                          lift=0.8 * (0.5 + 0.5 * breath))
        body = warp_rigid(body, pivot, tx=tx, ty=ty, angle_deg=angle)

        near_sh = map_joint(cfg["near_sh"], pivot, tx, ty, angle)
        far_sh = map_joint(cfg["far_sh"], pivot, tx, ty, angle)
        near_hip = map_joint(cfg["near_hip"], pivot, tx, ty, angle)
        far_hip = map_joint(cfg["far_hip"], pivot, tx, ty, angle)

        near_el, near_wr, _ = solve_arm_for_palm(
            near_sh, near_palm, side=1, outfit=outfit, elbow_pref=(0.0, 1.0), max_ratio=0.97
        )
        far_el, far_wr, _ = solve_arm_for_palm(
            far_sh, far_palm, side=1, outfit=outfit, elbow_pref=(0.0, 1.0), max_ratio=0.97
        )

        def draw_fx(draw):
            if outfit == "star":
                draw_star_spark(draw, 94 - 4 * breath, 134 + 4 * cos(phase), 3.3 + 0.5 * breath, angle=phase)
            elif outfit == "white" and 0.2 < u < 0.8:
                s = (u - 0.2) / 0.6
                draw_petal(draw, 100 - 12 * s, 140 + 18 * s, 3.0 * sin(pi * s), angle=phase)

        frames.append(compose_side_frame(
            body, style, outfit,
            near_sh, near_el, near_wr,
            far_sh, far_el, far_wr,
            near_hip, near_toe, far_hip, far_toe, draw_fx
        ))
    return frames


def climb_frames(idle, blink, outfit, count, side=None):
    """侧身攀爬：复用四套走跑侧身立绘，双手与双脚错半周期交替锁墙蹬拉，与物理相位严格同步。"""
    style = STYLES[outfit]
    torso_base = prepare_side_torso(side, outfit)
    pivot = SIDE_PIVOT
    cfg = SIDE_CLIMB_CFG[outfit]

    stance_end = 0.56
    stance_travel = CLIMB_CYCLE_PX * climb_cycle_progress(stance_end)
    wall_palm_x = SIDE_WALL_PALM_X
    wall_toe_x = SIDE_WALL_TOE_X
    frames = []

    def hand_target(local_u):
        # 支撑期局部 y 严格按世界上升量下移，确保抓点锁死在同一世界像素；摆动期离墙收回再伸高。
        p = local_u % 1.0
        y_top = cfg["hand_top"]
        y_bot = y_top + stance_travel
        if p <= stance_end:
            return np.array((wall_palm_x, y_top + CLIMB_CYCLE_PX * climb_cycle_progress(p)), dtype=float)
        sw = (p - stance_end) / (1.0 - stance_end)
        return np.array((wall_palm_x - 8.5 * sin(pi * sw), y_bot + (y_top - y_bot) * ease(sw)), dtype=float)

    def foot_target(local_u):
        # 支撑脚与对侧支撑手同相位锁墙蹬出，摆动脚离墙提膝上移准备下一次踩点。
        p = local_u % 1.0
        y_top = cfg["toe_top"]
        y_bot = y_top + stance_travel
        if p <= stance_end:
            return np.array((wall_toe_x, y_top + CLIMB_CYCLE_PX * climb_cycle_progress(p)), dtype=float)
        sw = (p - stance_end) / (1.0 - stance_end)
        return np.array((wall_toe_x - 11.0 * sin(pi * sw), y_bot + (y_top - y_bot) * ease(sw)), dtype=float)

    for i in range(count):
        u = i / count
        phase = 2.0 * pi * u
        # 每半周期前段短蓄力微后撤，中段有力上提髋部微靠墙，无大幅横摆且不超 x=174。
        half_s = (2.0 * u) % 1.0
        gather = sin(pi * min(1.0, half_s / 0.28))
        pull_pulse = sin(pi * ease((half_s - 0.18) / 0.70))
        tx = cfg["tx"] - 0.8 * gather + 1.1 * pull_pulse
        angle = cfg["angle"] - 1.2 * gather + cfg["tilt"] * pull_pulse
        body = billow_hem(torso_base, outfit,
                          flare=0.06 if outfit == "star" else 0.025,
                          sway=(-3.4 if outfit == "star" else -1.5) * (0.4 + 0.6 * pull_pulse),
                          lift=1.8 * pull_pulse)
        body = warp_rigid(body, pivot, tx=tx, ty=0.0, angle_deg=angle)

        near_sh = map_joint(cfg["near_sh"], pivot, tx, 0.0, angle)
        far_sh = map_joint(cfg["far_sh"], pivot, tx, 0.0, angle)
        near_hip = map_joint(cfg["near_hip"], pivot, tx, 0.0, angle)
        far_hip = map_joint(cfg["far_hip"], pivot, tx, 0.0, angle)

        # 对角协同：近手 + 远脚用相位 u，远手 + 近脚用相位 u + 0.5；肘部固定向下避免分支反转。
        near_palm = hand_target(u)
        far_palm = hand_target(u + 0.5)
        far_toe = foot_target(u)
        near_toe = foot_target(u + 0.5)

        near_el, near_wr, _ = solve_arm_for_palm(
            near_sh, near_palm, side=1, outfit=outfit, elbow_pref=(0.0, 1.0), max_ratio=0.97
        )
        far_el, far_wr, _ = solve_arm_for_palm(
            far_sh, far_palm, side=1, outfit=outfit, elbow_pref=(0.0, 1.0), max_ratio=0.97
        )

        def draw_fx(draw):
            if outfit == "star":
                for k in range(2):
                    s = (u + k * 0.5) % 1.0
                    draw_star_spark(draw, 98 + 12 * k - 10 * s, 162 + 24 * s, 3.4 * (1.0 - s), angle=phase + k)
            elif outfit == "white" and 0.15 < u < 0.85:
                s = (u - 0.15) / 0.70
                draw_petal(draw, 102 - 14 * s, 146 + 24 * s, 3.0 * sin(pi * s), angle=phase)

        frames.append(compose_side_frame(
            body, style, outfit,
            near_sh, near_el, near_wr,
            far_sh, far_el, far_wr,
            near_hip, near_toe, far_hip, far_toe, draw_fx
        ))
    return frames


def sit_down_transition_frames(idle, blink, outfit, count=8):
    """翻窗落稳后的专用屈膝坐下过渡（8 帧）：由正面待机屈膝下坐、双臂摆位至垂腿坐第 0 帧，零跳变。"""
    style = STYLES[outfit]
    torso_base = strip_legs(bare_torso(idle, style, (-1, 1)), outfit)
    pivot = (style.center, 118.0)
    ty_end = SIT_TY[outfit] + 1.0
    angle_end = {"original": 0.0, "white": -2.0, "navy": -3.0, "star": 0.0}[outfit]
    mood = "探头" if outfit == "navy" else "微笑"

    l_hip_start = np.array((style.center - 10.0, float(HIP_Y[outfit])), dtype=float)
    r_hip_start = np.array((style.center + 10.0, float(HIP_Y[outfit])), dtype=float)
    l_k_start = l_hip_start + (0.0, 19.0)
    r_k_start = r_hip_start + (0.0, 19.0)
    l_a_start = np.array((style.center - 10.0, 190.5), dtype=float)
    r_a_start = np.array((style.center + 10.0, 190.5), dtype=float)

    if outfit == "white":
        l_hip_end = np.array((style.center - 9.0, 152.0), dtype=float)
        r_hip_end = np.array((style.center + 9.0, 152.0), dtype=float)
        l_k_end, r_k_end = l_hip_end + (0.0, 13.0), r_hip_end + (0.0, 13.0)
        l_a_end, r_a_end = l_k_end + (0.0, 20.0), r_k_end + (0.0, 20.0)
    elif outfit == "original":
        l_hip_end = np.array((style.center - 12.0, 152.0), dtype=float)
        r_hip_end = np.array((style.center + 12.0, 152.0), dtype=float)
        l_k_end, r_k_end = l_hip_end + (-2.5, 13.0), r_hip_end + (2.5, 13.0)
        l_a_end, r_a_end = l_k_end + (-1.5, 22.0), r_k_end + (1.5, 22.0)
    elif outfit == "navy":
        l_hip_end = np.array((style.center - 12.0, 152.0), dtype=float)
        r_hip_end = np.array((style.center + 12.0, 152.0), dtype=float)
        l_k_end, r_k_end = l_hip_end + (0.0, 13.5), r_hip_end + (-3.0, 13.0)
        l_a_end, r_a_end = l_k_end + (0.0, 23.0), l_k_end + (1.5, 17.5)
    else:
        l_hip_end = np.array((style.center - 12.0, 152.0), dtype=float)
        r_hip_end = np.array((style.center + 12.0, 152.0), dtype=float)
        l_k_end, r_k_end = l_hip_end + (-1.5, 13.0), r_hip_end + (1.5, 13.0)
        s_star = sin(1.2)
        l_a_end = l_k_end + (2.5, 22.0)
        r_a_end = r_k_end + (7.5 * s_star - 2.5, 22.0 - 2.0 * abs(s_star))

    frames = [idle]
    for j in range(1, count):
        s = ease(j / (count - 1))
        squat = sin(pi * s)
        ty = ty_end * s + 2.8 * squat
        angle = angle_end * s

        body = face(torso_base, style, mood, 0.75 * s, False, 0.0)
        body = billow_hem(body, outfit, flare=0.05 * s, sway=0.0,
                          lift=(5.5 if outfit == "white" else 0.0) * s)
        body = warp_rigid(body, pivot, tx=0.0, ty=ty, angle_deg=angle)

        l_sh = map_joint((style.shoulder[0], style.shoulder[1]), pivot, 0.0, ty, angle)
        r_sh = map_joint((2 * style.center - style.shoulder[0], style.shoulder[1]), pivot, 0.0, ty, angle)

        # 真实屈膝下坐轨迹：中段膝盖外屈缓冲、脚踝微收，末帧精准落在垂腿坐第 0 帧。
        l_hip = l_hip_start + (l_hip_end - l_hip_start) * s
        r_hip = r_hip_start + (r_hip_end - r_hip_start) * s
        l_k = l_k_start + (l_k_end - l_k_start) * s + np.array((-3.5 * squat, -5.5 * squat))
        r_k = r_k_start + (r_k_end - r_k_start) * s + np.array((3.5 * squat, -5.5 * squat))
        l_a = l_a_start + (l_a_end - l_a_start) * s + np.array((0.0, -4.0 * squat))
        r_a = r_a_start + (r_a_end - r_a_start) * s + np.array((0.0, -4.0 * squat))

        def draw_legs(draw):
            toe_l = 0.1 if outfit == "original" else (0.6 if outfit == "white" else (0.7 if outfit == "navy" else 0.5))
            toe_r = 0.9 if outfit == "original" else (0.6 if outfit == "white" else (-0.5 if outfit == "navy" else 0.5))
            draw_leg_articulated(draw, l_hip, l_k, l_a, outfit, far=(outfit != "original"), toe_dir=toe_l)
            draw_leg_articulated(draw, r_hip, r_k, r_a, outfit, far=False, toe_dir=toe_r)

        def draw_arms(draw):
            rx = 26.0 if outfit == "white" else 29.0
            l_rest = map_joint((style.center - rx, 148.0), pivot, 0.0, ty, angle)
            r_rest = map_joint((style.center + rx, 148.0), pivot, 0.0, ty, angle)
            if outfit == "original":
                l_end, r_end = np.array((style.center - 25.0, 145.0)), np.array((style.center + 25.0, 145.0))
                l_pref, r_pref = (-0.88, 0.48), (0.88, 0.48)
            elif outfit == "white":
                l_end, r_end = np.array((style.center - 8.0, 144.0)), np.array((style.center + 8.0, 144.0))
                l_pref, r_pref = (-0.86, 0.51), (0.86, 0.51)
            elif outfit == "navy":
                l_end = np.array((style.center - 25.0, 145.0))
                r_end = map_joint((style.center + 17.0, style.mouth + 2.0), pivot, 0.0, ty, angle)
                l_pref, r_pref = (-0.88, 0.48), (0.94, 0.34)
            else:
                l_end, r_end = np.array((style.center - 30.0, 145.0)), np.array((style.center + 30.0, 145.0))
                l_pref, r_pref = (-0.84, 0.54), (0.84, 0.54)

            l_r_el, l_r_wr = solve_arm_ik(l_sh, l_rest, side=-1, outfit=outfit, elbow_pref=(-0.88, 0.48))
            r_r_el, r_r_wr = solve_arm_ik(r_sh, r_rest, side=1, outfit=outfit, elbow_pref=(0.88, 0.48))
            l_e_el, l_e_wr = solve_arm_ik(l_sh, l_end, side=-1, outfit=outfit, elbow_pref=l_pref)
            r_e_el, r_e_wr = solve_arm_ik(r_sh, r_end, side=1, outfit=outfit, elbow_pref=r_pref)
            l_el, l_wr = blend_arm_fk(l_sh, l_r_el, l_r_wr, l_e_el, l_e_wr, s)
            r_el, r_wr = blend_arm_fk(r_sh, r_r_el, r_r_wr, r_e_el, r_e_wr, s)
            arm(draw, style, l_sh, l_el, l_wr, None, 0, side=-1)
            arm(draw, style, r_sh, r_el, r_wr, None, 0, side=1)

        frames.append(compose_rig(body, draw_legs, draw_arms))
    return frames


def vault_frames(idle, blink, outfit, count, side=None, turning=None, walk_tail=None):
    """翻上窗沿 36 帧分段图集：
    0..19 纯侧身短翻窗（撑手->搭膝->跨腿->侧身站稳 y=198）；
    20..23 右向回正转身（复用慢走末 4 帧）；
    24..27 左向回正转身（预烘焙左向 3/4 + 非镜像正面回正，防刘海跳变）；
    28..35 正面真实屈膝坐下过渡（专用尾段，衔接垂腿坐第 0 帧）。
    """
    style = STYLES[outfit]
    torso_base = prepare_side_torso(side, outfit)
    pivot = SIDE_PIVOT
    cfg = SIDE_CLIMB_CFG[outfit]

    side_count = 20
    lean_fwd = {"original": 6.5, "white": 4.5, "navy": 6.5, "star": 7.0}[outfit]
    frames = []

    for i in range(side_count):
        # 0..5 撑手压沿提身 -> 5..13 远膝搭角承重、近腿跨过 -> 13..19 松手起身侧身站稳 y=198。
        s_press = ease(i / 5.0)
        s_over = ease((i - 5.0) / 8.0)
        s_settle = ease((i - 13.0) / 5.0)

        tx = cfg["tx"] * (1.0 - 0.16 * s_press) * (1.0 - s_over)
        ty = -1.6 * sin(pi * s_over) + 1.4 * sin(pi * s_settle)
        angle = cfg["angle"] * (1.0 - s_press) + lean_fwd * sin(pi * ease(i / 13.0))
        body = billow_hem(torso_base, outfit,
                          flare=(0.07 if outfit == "star" else 0.03) * sin(pi * s_over),
                          sway=(-3.4 if outfit == "star" else -1.5) * (0.4 * (1.0 - s_over) + 0.6 * sin(pi * s_over)),
                          lift=1.6 * sin(pi * s_over))
        body = warp_rigid(body, pivot, tx=tx, ty=ty, angle_deg=angle)

        near_sh = map_joint(cfg["near_sh"], pivot, tx, ty, angle)
        far_sh = map_joint(cfg["far_sh"], pivot, tx, ty, angle)
        near_hip = map_joint(cfg["near_hip"], pivot, tx, ty, angle)
        far_hip = map_joint(cfg["far_hip"], pivot, tx, ty, angle)

        # 双手撑角下压（肘弯固定向下），跨过后按上下臂有符号角插值自然放手垂于身侧。
        near_press_palm = np.array((SIDE_WALL_PALM_X - 4.0 * s_press, cfg["hand_top"] + 25.0 * s_press), dtype=float)
        far_press_palm = np.array((SIDE_WALL_PALM_X - 5.0 * s_press, cfg["hand_top"] + CLIMB_STEP_PX + 7.0 * s_press), dtype=float)
        near_p_el, near_p_wr, _ = solve_arm_for_palm(
            near_sh, near_press_palm, side=1, outfit=outfit, elbow_pref=(0.0, 1.0), max_ratio=0.97
        )
        far_p_el, far_p_wr, _ = solve_arm_for_palm(
            far_sh, far_press_palm, side=1, outfit=outfit, elbow_pref=(0.0, 1.0), max_ratio=0.97
        )

        near_rest_target = map_joint((cfg["near_sh"][0] + 2.0, cfg["near_sh"][1] + 30.0), pivot, tx, ty, angle)
        far_rest_target = map_joint((cfg["far_sh"][0] + 5.0, cfg["far_sh"][1] + 29.0), pivot, tx, ty, angle)
        near_r_el, near_r_wr = solve_arm_ik(near_sh, near_rest_target, side=1, outfit=outfit, elbow_pref=(-0.82, 0.57))
        far_r_el, far_r_wr = solve_arm_ik(far_sh, far_rest_target, side=1, outfit=outfit, elbow_pref=(-0.74, 0.67))

        if s_over <= 0.0:
            near_el, near_wr = near_p_el, near_p_wr
            far_el, far_wr = far_p_el, far_p_wr
        else:
            near_el, near_wr = blend_arm_fk(near_sh, near_p_el, near_p_wr, near_r_el, near_r_wr, s_over)
            far_el, far_wr = blend_arm_fk(far_sh, far_p_el, far_p_wr, far_r_el, far_r_wr, s_over)

        # 搭膝承重 + 跨腿：远脚先提膝搭角（i=2..9）再踩稳 y=198（i=9..14），近脚随后跨过站稳（i=6..16）。
        if i <= 9:
            f_a = ease((i - 2.0) / 7.0)
            far_toe = np.array((
                SIDE_WALL_TOE_X + (120.0 - SIDE_WALL_TOE_X) * f_a,
                cfg["toe_top"] + (174.0 - cfg["toe_top"]) * f_a - 11.0 * sin(pi * f_a),
            ), dtype=float)
        else:
            f_b = ease((i - 9.0) / 5.0)
            far_toe = np.array((
                120.0 + (108.5 - 120.0) * f_b,
                174.0 + (195.5 - 174.0) * f_b,
            ), dtype=float)

        near_step = ease((i - 6.0) / 10.0)
        near_toe = np.array((
            SIDE_WALL_TOE_X + (103.5 - SIDE_WALL_TOE_X) * near_step,
            (cfg["toe_top"] + CLIMB_STEP_PX) + (195.5 - (cfg["toe_top"] + CLIMB_STEP_PX)) * near_step - 15.0 * sin(pi * near_step),
        ), dtype=float)

        def draw_fx(draw):
            if outfit == "star" and 5 <= i <= 14:
                s = (i - 5) / 9.0
                draw_star_spark(draw, 92 + 12 * s, 126 - 10 * sin(pi * s), 3.6 * sin(pi * s), angle=s * 4.0)
            elif outfit == "white" and 4 <= i <= 13:
                s = (i - 4) / 9.0
                draw_petal(draw, 108 - 14 * s, 134 + 16 * s, 3.0 * sin(pi * s), angle=s * 3.0)

        frames.append(compose_side_frame(
            body, style, outfit,
            near_sh, near_el, near_wr,
            far_sh, far_el, far_wr,
            near_hip, near_toe, far_hip, far_toe, draw_fx
        ))

    # 20..23 右向回正（复用慢走末 4 帧）；24..27 左向回正（左向 3/4 + 非镜像左向 prepare -> idle）。
    settled_side = frames[-1]
    right_turn = list(walk_tail[-4:]) if (walk_tail is not None and len(walk_tail) >= 4) else [
        turn_head(settled_side, turning) if turning is not None else settled_side,
        walk_prepare(idle, False, 0.85, 1),
        walk_prepare(idle, False, 0.28, 1),
        idle,
    ]
    left_turn = [
        right_turn[0].transpose(Image.Transpose.FLIP_LEFT_RIGHT),
        walk_prepare(idle, False, 0.85, -1),
        walk_prepare(idle, False, 0.28, -1),
        idle,
    ]
    frames.extend(right_turn)
    frames.extend(left_turn)

    # 28..35 专用屈膝坐下过渡尾段（仅用于本次翻窗带落座意图）。
    sit_count = max(1, count - len(frames))
    frames.extend(sit_down_transition_frames(idle, blink, outfit, sit_count))
    return frames[:count]


def dangle_sit_frames(idle, blink, outfit, count):
    """垂腿坐：臀部坐于 y=158 窗沿线上，双腿悬空自然晃荡。"""
    style = STYLES[outfit]
    torso_base = strip_legs(bare_torso(idle, style, (-1, 1)), outfit)
    torso_blink = blink_eyes_copy(torso_base, blink, style)
    # 保持四套坐姿臀线统一落在 y=158，长裙仅微抬裙摆自然垂过沿边。
    sit_ty = SIT_TY[outfit]
    pivot = (style.center, 118.0)
    frames = []
    for i in range(count):
        phase = 2 * pi * i / count
        sway = sin(phase)
        is_blink = (i in (11, 12))
        src = torso_blink if is_blink else torso_base
        angle = {"original": 3.5 * sway, "white": -2.0 + 1.5 * sway,
                 "navy": -3.0 + 1.2 * sin(phase), "star": 4.5 * sin(phase)}[outfit]
        mood = {"original": "微笑", "white": "微笑", "navy": "探头", "star": "微笑"}[outfit]
        body = face(src, style, mood, 0.75, is_blink and outfit in ("original", "white"), phase)
        body = billow_hem(body, outfit, flare=0.05,
                          sway=2.5 * sway if outfit == "star" else 0.8 * sway,
                          lift=5.5 if outfit == "white" else 0.0)
        bob = 1.0 * cos(2 * phase)
        body = warp_rigid(body, pivot, tx=0.0, ty=sit_ty + bob, angle_deg=angle)

        l_sh = map_joint((style.shoulder[0], style.shoulder[1]), pivot, 0, sit_ty + bob, angle)
        r_sh = map_joint((2 * style.center - style.shoulder[0], style.shoulder[1]), pivot, 0, sit_ty + bob, angle)
        # 臀沿锚点固定在 y=158，膝盖前伸并在下方摆动小腿。
        l_hip = np.array((style.center - 12.0, 152.0))
        r_hip = np.array((style.center + 12.0, 152.0))

        def draw_legs(draw):
            if outfit == "original":
                # 交替愉快大晃双腿。
                for side, hip, ph in ((-1, l_hip, phase), (1, r_hip, phase + pi)):
                    k = hip + (side * 2.5, 13.0)
                    swing = 11.0 * sin(ph)
                    a = k + (swing * 0.55 + side * 1.5, 22.0 - abs(swing) * 0.25)
                    draw_leg_articulated(draw, hip, k, a, outfit, far=False, toe_dir=0.4 * side + 0.5)
            elif outfit == "white":
                # 双腿并拢同向温柔小幅轻摆。
                swing = 6.0 * sin(phase)
                for side, hip in ((-1, l_hip + (3, 0)), (1, r_hip - (3, 0))):
                    k = hip + (swing * 0.2, 13.0)
                    a = k + (swing * 0.65, 20.0)
                    draw_leg_articulated(draw, hip, k, a, outfit, far=(side == -1), toe_dir=0.6)
            elif outfit == "navy":
                # 左腿垂晃、右腿俏皮轻搭在左踝前侧。
                lk = l_hip + (0.0, 13.5)
                la = lk + (4.0 * sin(phase), 23.0)
                rk = r_hip + (-3.0, 13.0)
                ra = lk + (1.5 + 3.5 * sin(phase), 17.5)
                draw_leg_articulated(draw, l_hip, lk, la, outfit, far=True, toe_dir=0.7)
                draw_leg_articulated(draw, r_hip, rk, ra, outfit, far=False, toe_dir=-0.5)
            else:
                # 星夜斗篷轻快小幅交叉晃动。
                for side, hip, ph in ((-1, l_hip, phase), (1, r_hip, phase + 1.2)):
                    k = hip + (side * 1.5, 13.0)
                    a = k + (7.5 * sin(ph) - side * 2.5, 22.0 - 2.0 * abs(sin(ph)))
                    draw_leg_articulated(draw, hip, k, a, outfit, far=(side == -1), toe_dir=0.5)

        def draw_arms(draw):
            if outfit == "original":
                # 双手在自然臂展内轻撑窗沿。
                l_w = np.array((style.center - 25.0, 145.0))
                r_w = np.array((style.center + 25.0, 145.0))
                draw_ik_arm(draw, style, outfit, l_sh, l_w, side=-1, elbow_pref=(-0.88, 0.48))
                draw_ik_arm(draw, style, outfit, r_sh, r_w, side=1, elbow_pref=(0.88, 0.48))
            elif outfit == "white":
                # 双手交叠轻放膝前，肘部柔和外展。
                l_w = np.array((style.center - 8.0, 144.0))
                r_w = np.array((style.center + 8.0, 144.0))
                draw_ik_arm(draw, style, outfit, l_sh, l_w, side=-1, elbow_pref=(-0.86, 0.51))
                draw_ik_arm(draw, style, outfit, r_sh, r_w, side=1, elbow_pref=(0.86, 0.51))
            elif outfit == "navy":
                # 左手轻撑窗沿，右手自然托腮。
                l_w = np.array((style.center - 25.0, 145.0))
                r_w = map_joint((style.center + 17.0, style.mouth + 2.0), pivot, 0, sit_ty + bob, angle)
                draw_ik_arm(draw, style, outfit, l_sh, l_w, side=-1, elbow_pref=(-0.88, 0.48))
                draw_ik_arm(draw, style, outfit, r_sh, r_w, side=1, elbow_pref=(0.94, 0.34))
            else:
                # 双手微撑两侧，悠闲晃腿。
                l_w = np.array((style.center - 30.0, 145.0 + 1.5 * sway))
                r_w = np.array((style.center + 30.0, 145.0 - 1.5 * sway))
                draw_ik_arm(draw, style, outfit, l_sh, l_w, side=-1, elbow_pref=(-0.84, 0.54))
                draw_ik_arm(draw, style, outfit, r_sh, r_w, side=1, elbow_pref=(0.84, 0.54))

        def draw_fx(draw):
            if outfit == "star":
                draw_star_spark(draw, style.center + 46 + 4 * cos(phase), 96 + 5 * sin(phase), 3.8, angle=phase)
            elif outfit == "white" and i < 16:
                u = i / 16.0
                draw_petal(draw, style.center + 28 + 18 * u, 92 + 46 * u, 3.6 * sin(pi * u), angle=phase)

        frames.append(compose_rig(body, draw_legs, draw_arms, draw_fx))
    return frames


def top_hang_frames(idle, blink, outfit, count):
    """顶部悬挂：两侧由 y=14 垂下服装色细吊带与金属抓环，双手在正常臂展内握环摆荡。"""
    style = STYLES[outfit]
    torso_base = strip_legs(bare_torso(idle, style, (-1, 1)), outfit)
    torso_blink = blink_eyes_copy(torso_base, blink, style)
    sc = 0.82
    pivot = (style.center, 14.0)
    # 躯干与发顶整体下移 5px，避免呆毛高出顶部锚点 y=14 被屏幕顶边裁切。
    base_ty = -9.0
    frames = []
    for i in range(count):
        phase = 2 * pi * i / count
        swing = {"original": 6.8, "white": 3.8, "navy": 4.8, "star": 6.2}[outfit] * sin(phase)
        is_blink = (i == count // 2)
        src = torso_blink if is_blink else torso_base
        mood = {"original": "慌张", "white": "害羞", "navy": "探头", "star": "微笑"}[outfit]
        body = face(src, style, mood, 0.72, is_blink and outfit == "white", phase)
        body = billow_hem(body, outfit, flare=0.07 if outfit == "star" else 0.03,
                          sway=(-5.0 if outfit == "star" else -2.0) * sin(phase - 0.35))
        body = warp_rigid(body, (style.center, 96.0), tx=0.0, ty=base_ty, angle_deg=0.0, scale=sc)
        body = warp_rigid(body, pivot, tx=0.0, ty=0.0, angle_deg=swing, scale=1.0)

        def to_hang(pt):
            p1 = map_joint(pt, (style.center, 96.0), 0.0, base_ty, 0.0, sc)
            return map_joint(p1, pivot, 0.0, 0.0, swing, 1.0)

        # 使用与躯干完全一致的肩关节变换锚点，避免袖口错位。
        l_sh = to_hang((style.shoulder[0], style.shoulder[1]))
        r_sh = to_hang((2 * style.center - style.shoulder[0], style.shoulder[1]))
        l_hip = to_hang((style.center - 10, HIP_Y[outfit]))
        r_hip = to_hang((style.center + 10, HIP_Y[outfit]))

        def draw_legs(draw):
            lag = sin(phase - 0.45)
            if outfit == "original":
                for side, hip, ph in ((-1, l_hip, phase), (1, r_hip, phase + pi)):
                    k = hip + (3 * lag + 4 * sin(ph), 16)
                    a = k + (6 * lag + 5 * sin(ph), 15)
                    draw_leg_articulated(draw, hip, k, a, outfit, far=(side == -1), toe_dir=0.4, scale=sc)
            elif outfit == "white":
                for side, hip in ((-1, l_hip + (2, 0)), (1, r_hip - (2, 0))):
                    k = hip + (3 * lag, 16)
                    a = k + (5 * lag, 15)
                    draw_leg_articulated(draw, hip, k, a, outfit, far=(side == -1), toe_dir=0.3, scale=sc)
            elif outfit == "navy":
                lk = l_hip + (2 * lag, 17)
                la = lk + (3 * lag, 16)
                rk = r_hip + (6 + 2 * lag, 13)
                ra = rk + (-3 + 3 * lag, 15)
                draw_leg_articulated(draw, l_hip, lk, la, outfit, far=True, toe_dir=0.5, scale=sc)
                draw_leg_articulated(draw, r_hip, rk, ra, outfit, far=False, toe_dir=0.6, scale=sc)
            else:
                # 星夜斗篷脚踝轻交叠摆动。
                lk = l_hip + (4 * lag, 16)
                la = lk + (6 + 5 * lag, 15)
                rk = r_hip + (4 * lag, 16)
                ra = rk + (-6 + 5 * lag, 15)
                draw_leg_articulated(draw, l_hip, lk, la, outfit, far=True, toe_dir=0.5, scale=sc)
                draw_leg_articulated(draw, r_hip, rk, ra, outfit, far=False, toe_dir=-0.5, scale=sc)

        def draw_arms(draw):
            # 两侧抓环悬在头发外侧、绕开脸部，双手在固定骨长臂展内精准握住金属环下缘。
            grip_cfg = {
                "original": ((-41.0, 90.0), (41.0, 90.0), 35.0),
                "white": ((-42.0, 95.0), (42.0, 95.0), 36.0),
                "navy": ((-41.0, 95.0), (40.0, 88.0), 35.0),
                "star": ((-43.0, 98.0), (43.0, 95.0), 36.5),
            }[outfit]
            l_grip_target = to_hang((style.center + grip_cfg[0][0], grip_cfg[0][1]))
            r_grip_target = to_hang((style.center + grip_cfg[1][0], grip_cfg[1][1]))
            top_dx = grip_cfg[2]

            l_el, l_wr, l_palm = solve_arm_for_palm(
                l_sh, l_grip_target, side=-1, outfit=outfit, scale=sc, elbow_pref=(-0.78, 0.62)
            )
            r_el, r_wr, r_palm = solve_arm_for_palm(
                r_sh, r_grip_target, side=1, outfit=outfit, scale=sc, elbow_pref=(0.78, 0.62)
            )

            # 先画顶锚 y=14 的细吊带与金属抓环，再画双手握持，层次自然无穿帮。
            draw_hang_strap(draw, (style.center - top_dx, 14.0), l_palm, outfit, scale=sc)
            draw_hang_strap(draw, (style.center + top_dx, 14.0), r_palm, outfit, scale=sc)
            arm(draw, style, l_sh, l_el, l_wr, None, 0, scale=sc, side=-1)
            arm(draw, style, r_sh, r_el, r_wr, None, 0, scale=sc, side=1)

        def draw_fx(draw):
            if outfit == "star":
                draw_star_spark(draw, style.center - 44, 122 + 5 * cos(phase), 3.4, angle=phase)

        frames.append(compose_rig(body, draw_legs, draw_arms, draw_fx))
    return frames


def fall_frames(idle, blink, outfit, count):
    """下落：空中气流托起裙摆与发尾，四套服装呈不同空中应对姿势。"""
    style = STYLES[outfit]
    torso_base = strip_legs(bare_torso(idle, style, (-1, 1)), outfit)
    pivot = (style.center, 114.0)
    frames = []
    for i in range(count):
        phase = 2 * pi * i / count
        flutter = sin(phase)
        angle = {"original": 4.5 * flutter, "white": -2.5 + 2.0 * flutter,
                 "navy": 2.5 * flutter, "star": 5.0 * sin(phase)}[outfit]
        mood = {"original": "慌张", "white": "害羞", "navy": "微嗔", "star": "微笑"}[outfit]
        body = face(torso_base, style, mood, 0.88, False, phase * 1.5)
        body = billow_hem(body, outfit,
                          flare=0.16 if outfit == "star" else 0.11,
                          sway=3.2 * flutter,
                          lift=5.5 + 2.0 * cos(phase))
        ty = -4.0 + 1.5 * flutter
        body = warp_rigid(body, pivot, tx=0.0, ty=ty, angle_deg=angle)

        l_sh = map_joint((style.shoulder[0], style.shoulder[1]), pivot, 0, ty, angle)
        r_sh = map_joint((2 * style.center - style.shoulder[0], style.shoulder[1]), pivot, 0, ty, angle)
        l_hip = map_joint((style.center - 10, HIP_Y[outfit]), pivot, 0, ty, angle)
        r_hip = map_joint((style.center + 10, HIP_Y[outfit]), pivot, 0, ty, angle)

        def draw_legs(draw):
            if outfit == "original":
                for side, hip, ph in ((-1, l_hip, phase), (1, r_hip, phase + pi)):
                    k = hip + (side * 6, 15 + 3 * sin(ph))
                    a = k + (side * 5, 16 + 4 * cos(ph))
                    draw_leg_articulated(draw, hip, k, a, outfit, far=(side == -1), toe_dir=side * 0.7)
            elif outfit == "white":
                for side, hip in ((-1, l_hip + (2, 0)), (1, r_hip - (2, 0))):
                    k = hip + (side * 2, 16)
                    a = k + (side * 3 + 2 * flutter, 15)
                    draw_leg_articulated(draw, hip, k, a, outfit, far=(side == -1), toe_dir=0.4)
            elif outfit == "navy":
                lk = l_hip + (-4, 17)
                la = lk + (-2, 17)
                rk = r_hip + (7, 11)
                ra = rk + (2, 16)
                draw_leg_articulated(draw, l_hip, lk, la, outfit, far=True, toe_dir=0.8)
                draw_leg_articulated(draw, r_hip, rk, ra, outfit, far=False, toe_dir=1.0)
            else:
                for side, hip in ((-1, l_hip), (1, r_hip)):
                    k = hip + (side * 3, 17 + 1.5 * flutter)
                    a = k + (side * 2, 17)
                    draw_leg_articulated(draw, hip, k, a, outfit, far=(side == -1), toe_dir=0.4)

        def draw_arms(draw):
            if outfit == "original":
                l_w = np.array((style.center - 42.0, 91.0 + 5.0 * flutter))
                r_w = np.array((style.center + 42.0, 91.0 - 5.0 * flutter))
                draw_ik_arm(draw, style, outfit, l_sh, l_w, side=-1, palm_angle=-22, opening=0.78, elbow_pref=(-0.74, 0.67))
                draw_ik_arm(draw, style, outfit, r_sh, r_w, side=1, palm_angle=22, opening=0.78, elbow_pref=(0.74, 0.67))
            elif outfit == "white":
                # 白裙双手急忙压住飘起的裙摆，肘部自然外展。
                l_w = np.array((style.center - 22.0, 145.0 + 2.0 * flutter))
                r_w = np.array((style.center + 22.0, 145.0 - 2.0 * flutter))
                draw_ik_arm(draw, style, outfit, l_sh, l_w, side=-1, elbow_pref=(-0.90, 0.44))
                draw_ik_arm(draw, style, outfit, r_sh, r_w, side=1, elbow_pref=(0.90, 0.44))
            elif outfit == "navy":
                l_w = np.array((style.center - 42.0, 114.0 + 4.0 * flutter))
                r_w = np.array((style.center + 42.0, 114.0 - 4.0 * flutter))
                draw_ik_arm(draw, style, outfit, l_sh, l_w, side=-1, palm_angle=-42, opening=0.68, elbow_pref=(-0.55, 0.84))
                draw_ik_arm(draw, style, outfit, r_sh, r_w, side=1, palm_angle=42, opening=0.68, elbow_pref=(0.55, 0.84))
            else:
                # 斗篷展开缓降，双臂舒展微扬且不过伸。
                l_w = np.array((style.center - 48.0, 108.0 + 4.5 * cos(phase)))
                r_w = np.array((style.center + 48.0, 108.0 + 4.5 * cos(phase)))
                draw_ik_arm(draw, style, outfit, l_sh, l_w, side=-1, palm_angle=-32, opening=0.76, elbow_pref=(-0.55, 0.84))
                draw_ik_arm(draw, style, outfit, r_sh, r_w, side=1, palm_angle=32, opening=0.76, elbow_pref=(0.55, 0.84))

        def draw_fx(draw):
            # 向上掠过的轻风线与对应服饰小元素。
            for k in range(2):
                u = (i / count + k * 0.5) % 1.0
                wx = style.center + (-56 if k == 0 else 56)
                wy = 186 - 115 * u
                stroke(draw, [(wx, wy), (wx, wy + 18)], (180, 195, 215, round(150 * sin(pi * u))), 1.3)
            if outfit == "white":
                u = i / count
                draw_petal(draw, style.center - 32 + 12 * sin(phase), 166 - 80 * u, 3.6 * sin(pi * u), angle=phase)
            elif outfit == "star":
                u = i / count
                draw_star_spark(draw, style.center + 38, 168 - 85 * u, 4.0 * sin(pi * u), angle=phase)

        frames.append(compose_rig(body, draw_legs, draw_arms, draw_fx))
    return frames


def shake_panic_frames(idle, blink, outfit, count):
    """甩动慌张：急晃拖拽中的惯性甩腿、惊慌表情与挥臂挣扎。"""
    style = STYLES[outfit]
    torso_base = strip_legs(bare_torso(idle, style, (-1, 1)), outfit)
    torso_blink = blink_eyes_copy(torso_base, blink, style)
    pivot = (style.center, 84.0)
    frames = []
    for i in range(count):
        phase = 2 * pi * i / count
        whip = sin(phase)
        lag = sin(phase - 0.42)
        angle = {"original": 14.0, "white": 10.5, "navy": 11.5, "star": 15.0}[outfit] * whip
        tx = 4.5 * whip
        closed = (outfit == "white" and abs(whip) > 0.65)
        src = torso_blink if closed else torso_base
        mood = "微嗔" if outfit == "navy" else "慌张"
        body = face(src, style, mood, 0.95, closed, phase * 2.0)
        body = billow_hem(body, outfit, flare=0.10, sway=-9.0 * lag, lift=3.5 * abs(whip))
        body = warp_rigid(body, pivot, tx=tx, ty=0.0, angle_deg=angle)

        l_sh = map_joint((style.shoulder[0], style.shoulder[1]), pivot, tx, 0, angle)
        r_sh = map_joint((2 * style.center - style.shoulder[0], style.shoulder[1]), pivot, tx, 0, angle)
        l_hip = map_joint((style.center - 10, HIP_Y[outfit]), pivot, tx, 0, angle)
        r_hip = map_joint((style.center + 10, HIP_Y[outfit]), pivot, tx, 0, angle)

        def draw_legs(draw):
            kick = 15.0 * lag
            for side, hip, sep in ((-1, l_hip, -4.0), (1, r_hip, 4.0)):
                extra = (5.0 * side * cos(phase)) if outfit == "original" else 0.0
                k = hip + (kick * 0.55 + sep, 17)
                a = k + (kick * 0.95 + extra, 16)
                draw_leg_articulated(draw, hip, k, a, outfit, far=(side == -1), toe_dir=1.0 if lag >= 0 else -1.0)

        def draw_arms(draw):
            if outfit == "original":
                l_w = map_joint((style.center - 41.0, 95.0 - 7.0 * lag), pivot, tx, 0, angle)
                r_w = map_joint((style.center + 41.0, 95.0 + 7.0 * lag), pivot, tx, 0, angle)
                draw_ik_arm(draw, style, outfit, l_sh, l_w, side=-1, palm_angle=-18, opening=0.80, elbow_pref=(-0.74, 0.67))
                draw_ik_arm(draw, style, outfit, r_sh, r_w, side=1, palm_angle=18, opening=0.80, elbow_pref=(0.74, 0.67))
            elif outfit == "white":
                # 白裙双手护胸缩身摇晃，保持温和肘角不尖折。
                l_w = map_joint((style.center - 11.0, 132.0), pivot, tx, 0, angle)
                r_w = map_joint((style.center + 11.0, 134.0), pivot, tx, 0, angle)
                draw_ik_arm(draw, style, outfit, l_sh, l_w, side=-1, elbow_pref=(-0.86, 0.51))
                draw_ik_arm(draw, style, outfit, r_sh, r_w, side=1, elbow_pref=(0.86, 0.51))
            elif outfit == "navy":
                # 学院装一手护头一手张开稳重心。
                l_w = map_joint((style.center - 20.0, 94.0), pivot, tx, 0, angle)
                r_w = map_joint((style.center + 44.0, 118.0 + 6.0 * lag), pivot, tx, 0, angle)
                draw_ik_arm(draw, style, outfit, l_sh, l_w, side=-1, elbow_pref=(-0.92, 0.39))
                draw_ik_arm(draw, style, outfit, r_sh, r_w, side=1, palm_angle=36, opening=0.68, elbow_pref=(0.55, 0.84))
            else:
                l_w = map_joint((style.center - 46.0, 112.0 + 8.0 * lag), pivot, tx, 0, angle)
                r_w = map_joint((style.center + 46.0, 112.0 - 8.0 * lag), pivot, tx, 0, angle)
                draw_ik_arm(draw, style, outfit, l_sh, l_w, side=-1, palm_angle=-34, opening=0.76, elbow_pref=(-0.55, 0.84))
                draw_ik_arm(draw, style, outfit, r_sh, r_w, side=1, palm_angle=34, opening=0.76, elbow_pref=(0.55, 0.84))

        def draw_fx(draw):
            # 速度弧线强化急晃感。
            side = -1 if whip > 0 else 1
            for k in (-1, 1):
                ax = style.center + side * (56 + 6 * k)
                ay = 86 + 18 * k
                stroke(draw, [(ax, ay - 9), (ax + side * 4, ay), (ax, ay + 9)], (235, 130, 120, 180), 1.7)
            if outfit == "star":
                draw_star_spark(draw, style.center - 46 * whip, 74 + 14 * cos(phase), 4.2, angle=phase * 2)
            elif outfit == "white":
                draw_petal(draw, style.center - 42 * whip, 84 + 16 * sin(phase), 3.8, angle=phase * 2)

        frames.append(compose_rig(body, draw_legs, draw_arms, draw_fx))
    return frames


def dizzy_frames(idle, blink, outfit, count):
    """晕眩：落地后蚊香眼摇晃、头顶绕星，末段自然回神回到待机。"""
    style = STYLES[outfit]
    resting = bare_torso(idle, style, (-1, 1))
    blinking = blink_eyes_copy(resting, blink, style)
    frames = [idle]
    for i in range(1, count - 1):
        t = i / (count - 1)
        amount = envelope(t, 0.14, 0.78)
        phase = 4 * pi * t
        sway_tilt = {"original": 8.5, "white": 5.5, "navy": 5.0, "star": 7.5}[outfit] * sin(phase) * amount
        nod = (2.5 + 2.0 * cos(phase * 2)) * amount
        source = blinking if (outfit == "white" and 0.25 < t < 0.55) else resting
        portrait = face(source, style, "晕眩", amount, False, phase * 1.8)
        body = posture(portrait, style, nod, sway_tilt, 0)
        layer = Image.new("RGBA", point(*SIZE))
        draw = ImageDraw.Draw(layer)
        shift = nod * 0.7

        l_sh = np.array((style.shoulder[0], style.shoulder[1] + shift), dtype=float)
        r_sh = np.array((2 * style.center - style.shoulder[0], style.shoulder[1] + shift), dtype=float)
        if outfit == "original":
            # 双手抱头晕乎摇晃。
            l_w = np.array((style.center - 24.0, 96.0 + shift))
            r_w = np.array((style.center + 24.0, 96.0 + shift))
        elif outfit == "white":
            # 左手轻扶颊侧、右手轻按胸口，保持柔和弯曲不尖折。
            l_w = np.array((style.center - 21.0, 102.0 + shift))
            r_w = np.array((style.center + 11.0, 134.0 + shift))
        elif outfit == "navy":
            # 左手叉腰稳下盘，右手扶额忍晕。
            l_w = np.array((style.center - 21.0, 136.0 + shift))
            r_w = np.array((style.center + 15.0, 88.0 + shift))
        else:
            # 斗篷双手微张画圈轻晃。
            l_w = np.array((style.center - 42.0, 122.0 + 4.5 * sin(phase) + shift))
            r_w = np.array((style.center + 42.0, 122.0 - 4.5 * sin(phase) + shift))

        # 手臂过渡延长至约 8 帧抬手/收手，双端分别解 IK 后用上下臂角度插值平滑衔接。
        arm_amount = envelope(t, 0.35, 0.65)
        l_rest = np.array((style.center - (26.0 if outfit == "white" else 29.0), 148.0 + shift))
        r_rest = np.array((style.center + (26.0 if outfit == "white" else 29.0), 148.0 + shift))
        l_pref = (-0.55, 0.84) if outfit == "star" else (-0.88, 0.48)
        r_pref = (0.55, 0.84) if outfit == "star" else (0.88, 0.48)
        l_rest_el, l_rest_wr = solve_arm_ik(l_sh, l_rest, side=-1, outfit=outfit, elbow_pref=(-0.88, 0.48))
        r_rest_el, r_rest_wr = solve_arm_ik(r_sh, r_rest, side=1, outfit=outfit, elbow_pref=(0.88, 0.48))
        l_pose_el, l_pose_wr = solve_arm_ik(l_sh, l_w, side=-1, outfit=outfit, elbow_pref=l_pref)
        r_pose_el, r_pose_wr = solve_arm_ik(r_sh, r_w, side=1, outfit=outfit, elbow_pref=r_pref)
        l_el, l_wr = blend_arm_fk(l_sh, l_rest_el, l_rest_wr, l_pose_el, l_pose_wr, arm_amount)
        r_el, r_wr = blend_arm_fk(r_sh, r_rest_el, r_rest_wr, r_pose_el, r_pose_wr, arm_amount)
        arm(draw, style, l_sh, l_el, l_wr, None, 0, side=-1)
        arm(draw, style, r_sh, r_el, r_wr, None, 0, side=1)

        # 头顶绕圈晕眩星环，按服装切换配色与粒子。
        if amount > 0.12:
            ring_y = 26.0 + shift * 0.5
            star_col = {"original": "#ffaa44", "white": "#ffb8cf",
                        "navy": "#7ec6ff", "star": "#ffd966"}[outfit]
            for k in range(3):
                ang = phase * 1.4 + k * 2 * pi / 3
                sx = style.center + 28.0 * cos(ang)
                sy = ring_y + 7.5 * sin(ang)
                rad = (3.4 + 1.1 * sin(ang)) * amount
                if outfit == "white" and k == 1:
                    draw_petal(draw, sx, sy, rad * 1.1, angle=ang)
                else:
                    draw_star_spark(draw, sx, sy, rad, color=star_col, angle=ang)
        body.alpha_composite(layer.resize(SIZE, Image.Resampling.LANCZOS))
        frames.append(body)
    return frames + [idle]


LEDGE_ACTIONS = {
    "抓边": edge_grab_frames,
    "攀爬": climb_frames,
    "翻上窗沿": vault_frames,
    "垂腿坐": dangle_sit_frames,
    "顶部悬挂": top_hang_frames,
    "下落": fall_frames,
    "甩动慌张": shake_panic_frames,
    "晕眩": dizzy_frames,
}


def ledge_frames(idle, blink, outfit, action, count, side=None, turning=None, walk_tail=None):
    """分派窗沿与物理系列动作生成；抓边、攀爬与翻上窗沿统一使用走跑侧身立绘素材。"""
    if action == "抓边":
        return edge_grab_frames(idle, blink, outfit, count, side=side)
    if action == "攀爬":
        return climb_frames(idle, blink, outfit, count, side=side)
    if action == "翻上窗沿":
        return vault_frames(idle, blink, outfit, count, side=side, turning=turning, walk_tail=walk_tail)
    return LEDGE_ACTIONS[action](idle, blink, outfit, count)
