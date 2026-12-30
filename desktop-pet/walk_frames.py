"""用原有侧身立绘绘制交叉摆臂的慢走，输出动作帧和各帧对应的位移。"""

import math
from dataclasses import dataclass

import cv2
import numpy as np
from PIL import Image, ImageDraw
from gesture_identity import head_landmarks


@dataclass
class Outfit:
    step: float
    swing: float
    hem: tuple
    shoulder: tuple
    arm: tuple
    hip: tuple
    shoe: str
    sleeve: str


# 描点取自各套侧身立绘的第二格。裙边以下的双腿单独绘制。
OUTFITS = {
    "original": Outfit(54, 22, ((56,166),(70,153),(88,162),(111,161),(124,154),(138,167)),
                       (94,110), ((89,106),(99,107),(105,115),(109,145),(108,153),(99,155),(89,152),(84,146),(84,128)),
                       (97,149), "#e7a632", "#dfaf8e"),
    "white": Outfit(46, 10, ((51,165),(69,164),(85,175),(110,173),(132,164),(147,163)),
                    (95,116), ((91,116),(103,116),(108,132),(114,141),(114,149),(108,155),(97,155),(93,148),(95,141),(91,128)),
                    (99,160), "#f3e4e6", "#f8e7e7"),
    "navy": Outfit(58, 31, ((51,165),(71,164),(91,164),(111,164),(129,157),(145,164)),
                   (93,111), ((88,109),(97,109),(106,115),(106,147),(104,154),(97,159),(88,159),(80,154),(79,145),(81,122)),
                   (96,151), "#d89a32", "#383547"),
    "star": Outfit(51, 20, ((51,162),(68,158),(87,166),(111,163),(132,155),(145,158)),
                   (105,136), ((102,128),(112,126),(118,132),(120,141),(116,152),(108,157),(99,155),(94,149),(94,141)),
                   (99,155), "#694087", "#563a75"),
}

LEAD = 8
CYCLE = 32
TAIL = 9
GROUND = 198
INK = "#402a29"
SKIN = "#f9ddc8"
SUPERSAMPLE = 3


def smooth(value):
    return value * value * (3 - 2 * value)


def foot_at(phase, stride, running):
    """支撑阶段鞋底保持在桌面同一位置，摆动阶段平滑越过另一只脚。"""
    phase %= 1
    stance = .39 if running else .60
    if phase < stance:
        return stride * (stance / 2 - phase), 0
    swing = (phase - stance) / (1 - stance)
    return stride * (stance / 2 - phase + smooth(swing)), (19 if running else 11) * math.sin(math.pi * swing) ** 2


def palette(color, far):
    if not far:
        return color
    rgb = [int(color[index:index+2], 16) for index in (1, 3, 5)]
    return tuple(round(channel * factor) for channel, factor in zip(rgb, (.79, .75, .77)))


def draw_leg(canvas, hip, foot, outfit, far):
    """同一条腿从髋关节解算到脚踝，屈膝只发生在跨步侧。"""
    scale = SUPERSAMPLE
    x, ground = foot
    ankle = np.array((x, ground - (9 if outfit == "star" else 7)))
    hip = np.array(hip)
    axis = ankle - hip
    length = np.linalg.norm(axis)
    # 迈过支撑脚时伸直双腿，只有抬脚侧屈膝。
    straight_half = (GROUND - 7 - OUTFITS[outfit].hip[1]) / 2
    bend = math.sqrt(max(0., straight_half**2 - (length / 2) ** 2))
    knee = (hip + ankle) / 2 + bend * np.array((axis[1], -axis[0])) / length
    sock_color = "#7d559b" if outfit == "star" else "#fff7eb"
    sock_top = knee * .77 + ankle * .23
    draw = ImageDraw.Draw(canvas)

    def points(coordinates):
        return [(round(px * scale), round(py * scale)) for px, py in coordinates]

    draw.line(points([hip, knee, ankle]), fill=INK, width=15*scale, joint="curve")
    draw.line(points([hip, knee, ankle]), fill=palette(SKIN, far), width=12*scale, joint="curve")
    draw.line(points([sock_top, ankle]), fill=INK, width=15*scale)
    inside = sock_top * .94 + ankle * .06
    draw.line(points([inside, ankle]), fill=palette(sock_color, far), width=12*scale)
    if outfit == "star":
        cx, cy = (inside + ankle) / 2
        draw.polygon(points([(cx,cy-4),(cx+2,cy-1),(cx+4,cy),(cx+2,cy+1),
                             (cx,cy+4),(cx-2,cy+1),(cx-4,cy),(cx-2,cy-1)]),
                     fill=palette("#e9bd6f", far))
    shoe = OUTFITS[outfit].shoe
    outline = [(x-8,ground-9),(x-1,ground-8),(x+4,ground-7),(x+9,ground-6),
               (x+11,ground-4),(x+10,ground-1),(x+7,ground),(x-7,ground),(x-9,ground-2)]
    draw.polygon(points(outline), fill=palette(shoe, far), outline=INK, width=2*scale)
    draw.line(points([(x-6,ground-2),(x+7,ground-2)]), fill=palette("#fff1da", far), width=scale)
    if outfit == "white":
        draw.line(points([(x-5,ground-7),(x+1,ground-3),(x+4,ground-7)]),
                  fill=palette("#ab808a", far), width=scale)


def torso_and_arm(side, style):
    arm_mask = Image.new("L", side.size)
    ImageDraw.Draw(arm_mask).polygon(style.arm, fill=255)
    alpha = np.asarray(side.getchannel("A"))
    arm = side.copy()
    arm.putalpha(Image.fromarray(np.minimum(alpha, np.asarray(arm_mask))))
    # 衣袖转开后，源图被袖子挡住的衣面取周围衣料补齐。
    pixels = np.asarray(side)
    mask = cv2.dilate(np.asarray(arm_mask), np.ones((3, 3), np.uint8))
    mask[alpha < 16] = 0
    rgb = cv2.inpaint(pixels[:,:,:3].copy(), mask, 3, cv2.INPAINT_TELEA)
    torso = Image.fromarray(np.dstack((rgb, alpha)))
    cut = Image.new("L", side.size)
    ImageDraw.Draw(cut).polygon(((0,0),(192,0),(192,150),*reversed(style.hem),(0,155)), fill=255)
    torso.putalpha(Image.fromarray(np.minimum(alpha, np.asarray(cut))))
    return torso, arm


def sway_clothing(torso, outfit, phase, blend, running=False):
    if outfit not in ("white", "star"):
        return torso
    yy, xx = np.indices((208, 192), dtype=np.float32)
    # 裙摆随步伐轻摆，斗篷响应稍慢，肩线和脸的位置固定；小跑时略增顺风后摆。
    lag = .12 if outfit == "star" else .04
    wave = blend * math.sin(4 * math.pi * (phase - lag))
    lower = np.clip((yy-119)/45, 0, 1)
    amp = (3.6 if outfit == "star" else 2.6) if running else (3 if outfit == "star" else 2)
    trail = (-2.0 if outfit == "star" else -1.2) * blend if running else 0
    hem_offset = (amp * wave + trail) * lower**2
    pixels = np.asarray(torso.convert("RGBa"))
    moved = cv2.remap(pixels, xx-hem_offset, yy, cv2.INTER_LINEAR)
    return Image.fromarray(moved, "RGBa").convert("RGBA")


def paint_side(layers, outfit, phase, blend, running=False):
    style = OUTFITS[outfit]
    torso, arm = layers
    # 礼裙小步平移，学院装抬膝迈步，斗篷在脚尖蹬地后多弹起一点。
    bounce, knee = {"original":(2,1), "white":(1,.72), "navy":(2,1.35), "star":(4,1.16)}[outfit]
    # 小跑在蹬地后腾空，支撑脚落地时身体下沉；白裙与斗篷按重心收敛颠簸。
    if running:
        bounce += {"original":4, "white":2.8, "navy":4, "star":3.2}[outfit]
    bob = -bounce * blend * math.sin(2 * math.pi * (phase - (.19 if running else 0))) ** 2
    canvas = Image.new("RGBA", (192*SUPERSAMPLE, 208*SUPERSAMPLE))
    # 近侧与远侧错半周期；摆臂与对应脚的朝向相反。
    arm_angle = (style.swing + (15 if running else 0)) * math.cos(2 * math.pi * (phase - .08)) * blend
    for far in (True, False):
        offset = .5 if far else 0
        travel, lift = foot_at(phase + offset, stride(outfit, running), running)
        hip_x, hip_y = style.hip
        rest_x = hip_x + (6 if far else -3)
        foot_x = rest_x + travel * blend
        draw_leg(canvas, (rest_x, hip_y+bob), (foot_x, GROUND-lift*knee*blend-(2 if far else 0)), outfit, far)

    # 远侧袖口藏在身体后面，手向前摆到轮廓之外时才会露出。
    shoulder_x, shoulder_y = style.shoulder
    reach = math.sin(math.radians(arm_angle))
    sleeve_x = shoulder_x + (5 if outfit == "star" else 9)
    sleeve_y = shoulder_y + bob
    arm_length = 23 if outfit == "star" else 32
    sleeve_end = (sleeve_x + 1.3*arm_length*reach, sleeve_y + arm_length*(1-.27*abs(reach)))
    arm_draw = ImageDraw.Draw(canvas)
    line = [(round(x*SUPERSAMPLE),round(y*SUPERSAMPLE))
            for x,y in ((sleeve_x,sleeve_y),sleeve_end)]
    arm_draw.line(line, fill=INK, width=13*SUPERSAMPLE)
    arm_draw.line(line, fill=palette(style.sleeve, True), width=10*SUPERSAMPLE)
    hand_x, hand_y = line[-1]
    radius = 6*SUPERSAMPLE
    arm_draw.ellipse((hand_x-radius,hand_y-radius,hand_x+radius,hand_y+radius),
                     fill=palette(SKIN, True), outline=INK, width=2*SUPERSAMPLE)
    torso = sway_clothing(torso, outfit, phase, blend, running)
    canvas.alpha_composite(torso.resize(canvas.size, Image.Resampling.BICUBIC),
                           (0, round(bob*SUPERSAMPLE)))
    near = arm.rotate(-arm_angle, Image.Resampling.BICUBIC, center=style.shoulder)
    canvas.alpha_composite(near.resize(canvas.size, Image.Resampling.BICUBIC),
                           (0, round(bob*SUPERSAMPLE)))
    pose = canvas.resize((192,208), Image.Resampling.LANCZOS)
    if running:
        # 脚底保持原位，蹬地时肩部先前倾，发梢与衣领随重心向前。
        from companion_frames import sample
        from standing_frames import X, Y
        lean = (7 + math.sin(4*math.pi*phase))*blend
        pose = sample(pose, X-lean*np.clip((162-Y)/108, 0, 1), Y)
    return pose


def turn_head(pose, portrait):
    """用同套立绘里的四分之三侧脸衔接站姿与侧身，按下巴对齐衣领。"""
    center, top, width, chin = head_landmarks(pose)
    source_x, source_top, source_width, source_chin = head_landmarks(portrait)
    yy, xx = np.indices((208, 192), dtype=np.float32)
    mouth_line = (yy-top)/(chin-top)
    map_x = source_x + (xx-center) * source_width/width
    map_y = source_top + mouth_line * (source_chin-source_top)
    head = cv2.remap(np.asarray(portrait.convert("RGBa")), map_x.astype("float32"),
                     map_y.astype("float32"), cv2.INTER_LINEAR)
    body = np.asarray(pose.convert("RGBa"))
    mix = 1-np.clip((mouth_line-.92)/.11, 0, 1)
    mix *= 1-np.clip((abs(xx-center)/width-.58)/.13, 0, 1)
    pixels = np.rint(body*(1-mix[:,:,None]) + head*mix[:,:,None]).astype("uint8")
    return Image.frombytes("RGBa", pose.size, pixels.tobytes()).convert("RGBA")


def stride(outfit, running):
    return OUTFITS[outfit].step * (2.05 if running else 1.22)


def prepare(idle, running, amount, direction=1):
    """目光先行，肩膀转向，双脚靠拢。正面不翻转，保留刘海和衣饰朝向。"""
    from companion_frames import sample
    from standing_frames import X, Y
    upper = np.clip((196-Y)/88, 0, 1)
    face = np.clip(1-((Y-77)/32)**2-((X-96)/47)**2, 0, 1)
    turn = np.clip((Y-93)/58, 0, 1)
    shift = amount*direction*upper*(3+6*face)
    return sample(idle, 96+(X-96)*(1+amount*turn*.38)-shift, Y-amount*upper*(4 if running else 2))


def build_walk(side, idle, portrait, outfit, running=False):
    layers = torso_and_arm(side, OUTFITS[outfit])
    distance = stride(outfit, running)
    count = 20 if running else CYCLE
    # 先转头再迈步，回正时脚先停稳。两端的速度在接入循环时等于正常步速。
    approach = LEAD - 2
    brake = TAIL - 3
    lead = [max(0, i-2)**2 / (2*approach*count) for i in range(LEAD+1)]
    tail = [(brake**2-max(0,brake-i)**2) / (2*brake*count) for i in range(TAIL+1)]
    frames = [idle, prepare(idle, running, .5), prepare(idle, running, 1)]
    for i in range(3, LEAD):
        phase = lead[i] - lead[-1]
        body = paint_side(layers, outfit, phase, smooth((i-2)/approach), running)
        frames.append(turn_head(body, portrait) if i <= 4 else body)
    frames.extend(paint_side(layers, outfit, i/count, 1, running) for i in range(count))
    for i in range(brake):
        body = paint_side(layers, outfit, tail[i], smooth(1-i/brake), running)
        frames.append(turn_head(body, portrait) if i >= brake-2 else body)
    frames.extend([prepare(idle, running, .85), prepare(idle, running, .28), idle])
    root = {
        "lead": [round(distance*x, 3) for x in lead],
        "cycle": [round(distance*i/count, 3) for i in range(count+1)],
        "tail": [round(distance*x, 3) for x in tail],
    }
    return frames, root
