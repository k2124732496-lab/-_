"""用同一套待机立绘、眨眼帧和关节轨迹制作原地表情与动作。"""

from dataclasses import dataclass
from math import cos, sin, pi, radians

import cv2
import numpy as np
from PIL import Image, ImageDraw


@dataclass
class Costume:
    center: float
    mouth: float
    eye: float
    shoulder: tuple
    arm_edge: tuple
    sleeve: str
    trim: str
    wave: float


# 左臂内侧轮廓按各套立绘描点，右侧由躯干中心对称得到。
STYLES = {
    "original": Costume(93.5, 95, 82, (76, 114),
                        ((69,109),(75,113),(76,122),(68,150),(64,157)),
                        "#e3ac80", "#fff9f2", 1.0),
    "white": Costume(95, 89, 76, (76, 119),
                     ((68,121),(81,121),(79,131),(72,142),(67,154)),
                     "#fff1e7", "#fffafa", .84),
    "navy": Costume(93.5, 93, 80, (76, 114),
                    ((69,109),(76,114),(76,123),(69,147),(66,156)),
                    "#39384c", "#fef8ef", 1.07),
    "star": Costume(94.5, 90, 77, (73, 121),
                    ((56,140),(73,139),(71,151),(67,156)),
                    "#563675", "#ffe0af", .92),
}
INK = "#422a25"
SKIN = "#ffeddd"
SCALE = 3
SIZE = (192, 208)
Y, X = np.indices(SIZE[::-1], dtype=np.float32)


def ease(t):
    t = max(0., min(1., t))
    return t*t*(3-2*t)


def envelope(t, rise, release):
    return ease(t/rise) * ease((1-t)/(1-release))


def point(x, y):
    return round(SCALE*x), round(SCALE*y)


def oval(draw, x, y, rx, ry, color, outline=None, weight=1.5):
    draw.ellipse([point(x-rx, y-ry), point(x+rx, y+ry)], fill=color,
                 outline=outline, width=round(weight*SCALE))


def stroke(draw, points, color, width):
    draw.line([point(x, y) for x, y in points], fill=color, width=round(width*SCALE), joint="curve")


def bare_torso(image, style, sides):
    """只在需要抬手时拆出袖子，留下原来的衣领、胸花、裙摆和鞋。"""
    layer = image.copy()
    mask = layer.getchannel("A")
    draw = ImageDraw.Draw(mask)
    outline = ImageDraw.Draw(layer)
    for side in sides:
        sign = -side
        edge = style.arm_edge
        border = [(round(style.center+sign*(x-style.center)), y) for x,y in edge]
        outside = 0 if sign == 1 else SIZE[0]
        draw.polygon([(outside,edge[0][1]), *border, (outside,edge[-1][1])], fill=0)
        border = [(x+sign,y) for x,y in border[1:]]
        outline.line(border,fill=INK,width=2)
        draw.line(border,fill=255,width=2)
    layer.putalpha(mask)
    return layer


def face(image, style, action, amount, closed, phase=0.0):
    """表情只动眉、嘴、腮红和少量特效，眼形和刘海取自桌宠自己的睁眼或闭眼图。"""
    x, y = style.center, style.mouth
    layer = Image.new("RGBA", point(*SIZE))
    draw = ImageDraw.Draw(layer)
    if action in ("害羞", "微笑", "开心", "挥手告别", "生气", "吃糕点", "享受", "鼓腮", "微嗔", "慌张", "晕眩", "张嘴", "咀嚼", "探头"):
        strength = 155 if action in ("害羞", "鼓腮") else 135 if action == "享受" else 95 if action in ("微嗔", "晕眩", "咀嚼") else 72
        alpha = max(0, min(255, round(strength * amount)))
        if alpha > 0:
            for sign in (-1, 1):
                extra = 1.25 if (action == "鼓腮" and sign == 1) else 1.0
                oval(draw, x+20*sign, y-4, 5.5*extra, 2.5*extra, (255,126,122, min(255, round(alpha*extra))))
    if action == "生气" and amount > .2:
        for sign in (-1, 1):
            stroke(draw, [(x+sign*8,style.eye-6),(x+sign*20,style.eye-8-4*amount)], INK, 2.2)
        oval(draw, x,y,4.5,2.5,SKIN)
        stroke(draw, [(x-3,y+1),(x,y-.3),(x+3,y+1)],INK,1.3)
    elif action == "微嗔" and amount > .15:
        stroke(draw, [(x-19, style.eye-9), (x-8, style.eye-6-2.5*amount)], INK, 2.0)
        stroke(draw, [(x+8, style.eye-7-1.5*amount), (x+19, style.eye-10)], INK, 2.0)
        oval(draw, x, y, 4.6, 2.6, SKIN)
        stroke(draw, [(x-3.2, y+1.2), (x, y-0.5), (x+3.2, y+1.2)], INK, 1.35)
    elif action == "鼓腮" and amount > .15:
        for sign in (-1, 1):
            stroke(draw, [(x+sign*9, style.eye-8-1.5*amount), (x+sign*19, style.eye-6.5)], INK, 1.7)
        oval(draw, x, y, 4.8, 2.8, SKIN)
        stroke(draw, [(x-2.6, y+0.6), (x, y-0.7), (x+2.6, y+0.6)], INK, 1.3)
        # 右颊鼓起小弧线，让鼓腮轮廓在缩略尺寸下也清晰可读。
        puff = [(x+23.5+1.8*amount*sin(pi*u), y-5+7*u) for u in np.linspace(0, 1, 7)]
        stroke(draw, puff, "#d27c74", 1.15)
    elif action == "慌张" and amount > .15:
        for sign in (-1, 1):
            stroke(draw, [(x+sign*8, style.eye-9-2*amount), (x+sign*20, style.eye-6.5)], INK, 1.8)
        oval(draw, x, y, 5.0, 3.0, SKIN)
        oval(draw, x, y+0.5, 1.4+2.6*amount, 1.4+3.2*amount, "#ee9382", INK, 1.2)
        # 太阳穴旁淡蓝冷汗滴。
        drop_x = x - 24
        drop_y = style.eye - 8 + 2.5 * sin(phase)
        draw.polygon([point(drop_x, drop_y-5), point(drop_x+3.2, drop_y+1), point(drop_x-3.2, drop_y+1)],
                     fill="#9bd8ff", outline="#4a78a8", width=2)
        oval(draw, drop_x, drop_y+1.5, 3.2, 3.0, "#9bd8ff", "#4a78a8", 0.9)
    elif action == "晕眩" and amount > .15:
        for sign in (-1, 1):
            eye_x, eye_y = x + sign * 15, style.eye
            oval(draw, eye_x, eye_y+0.8, 9.4, 5.8, SKIN)
            pts = []
            for k in range(26):
                u = k / 25.0
                r = 0.7 + 5.3 * u
                ang = phase * sign + u * 4.4 * pi
                pts.append((eye_x + r * cos(ang), eye_y + r * 0.72 * sin(ang)))
            stroke(draw, pts, INK, 1.55)
        oval(draw, x, y, 5.2, 2.8, SKIN)
        wave = [(x + u * 4.4, y + 1.1 * sin(pi * u * 2 + phase * 0.4)) for u in np.linspace(-1, 1, 13)]
        stroke(draw, wave, INK, 1.3)
    elif action == "张嘴" and amount > .15:
        oval(draw, x, y, 5.0, 2.8, SKIN)
        oval(draw, x, y+0.6, 1.5+3.2*amount, 1.5+4.2*amount, "#f49383", INK, 1.2)
    elif action == "咀嚼" and amount > .15:
        munch = 0.5 + 0.5 * sin(phase)
        oval(draw, x, y, 5.0, 2.8, SKIN)
        if munch > 0.45:
            h = 1.6 + 2.2 * munch * amount
            w = 3.4 + 1.3 * amount
            lip = [(x+u*w, y-h*0.55+h*1.45*(1-u*u)**0.65) for u in np.linspace(-1, 1, 15)]
            draw.polygon([point(*p) for p in lip], fill="#f49383")
            stroke(draw, lip+[lip[0]], INK, 1.1)
        else:
            stroke(draw, [(x-3.5, y+0.2), (x-1.5, y+1.5), (x, y+0.1), (x+1.5, y+1.5), (x+3.5, y+0.2)], INK, 1.3)
    elif action in ("享受", "探头") and amount > .15:
        oval(draw, x, y, 4.8, 2.5, SKIN)
        if action == "享受":
            stroke(draw, [(x-3.8, y-0.1), (x-1.6, y+1.5), (x, y+0.1), (x+1.6, y+1.5), (x+3.8, y-0.1)], INK, 1.35)
        else:
            stroke(draw, [(x-3.2, y+0.1), (x, y+1.5*amount), (x+3.2, y+0.1)], INK, 1.25)
    elif action in ("打哈欠","被吓一跳") and amount > .2:
        oval(draw, x, y, 4.8, 2.5, SKIN)
        oval(draw, x, y, 1+amount*3, 1+amount*(4 if action=="打哈欠" else 3),
             "#ee9382", INK, 1.2)
    elif action in ("微笑", "开心", "挥手告别", "吃糕点"):
        height = (4.4 if action == "开心" else 3.2)*amount
        if height > .8:
            oval(draw,x,y,5,2.5,SKIN)
            # 上唇略平，下唇弯起，和受惊、哈欠的圆嘴区分开。
            width = 3.3+amount*1.9
            lip = [(x+u*width, y-height*.63+height*1.55*(1-u*u)**.65)
                   for u in np.linspace(-1,1,17)]
            draw.polygon([point(*p) for p in lip],fill="#f49383")
            stroke(draw,lip+[lip[0]],INK,1.15)
    if closed and action in ("开心","微笑","吃糕点","挥手告别","享受","咀嚼"):
        for sign in (-1,1):
            eye_x = x + sign*15
            eye_y = style.eye
            oval(draw,eye_x,eye_y+1,9.2,5.3,SKIN)
            curve = .072 if action == "享受" else .066
            stroke(draw, [(eye_x+i, eye_y-.7+curve*i*i) for i in range(-7,8)], INK,2.6)
    return Image.alpha_composite(image,layer.resize(SIZE,Image.Resampling.LANCZOS))


def posture(image, style, nod, tilt, lift):
    """头部绕颈部转动，衣领随肩下沉，脚底固定。"""
    neck = style.mouth + 7
    head = np.clip((neck+8-Y)/12,0,1)
    trunk = np.clip((164-Y)/(164-neck),0,1)
    angle = radians(tilt)*head
    dx = X-style.center
    dy = Y+lift-neck-nod*trunk
    source_x = style.center + np.cos(angle)*dx + np.sin(angle)*dy
    source_y = neck - np.sin(angle)*dx + np.cos(angle)*dy
    data = cv2.remap(np.asarray(image.convert("RGBa")), source_x.astype("float32"),
                     source_y.astype("float32"), cv2.INTER_LINEAR)
    return Image.frombytes("RGBa",SIZE,data.tobytes()).convert("RGBA")


# 下颌和发尾的下边缘，按原立绘分出会遮住肩部的头发。
BOW_EDGE = {
    "original": [(56,105),(69,110),(75,105),(85,102),(97,103),(112,101),(122,110),(139,111)],
    "white": [(50,115),(68,115),(71,104),(77,102),(89,97),(96,97),(105,96),(116,101),(119,103),(122,115),(139,115)],
    "navy": [(56,105),(69,109),(78,104),(88,102),(100,102),(112,101),(123,110),(138,110)],
    "star": [(56,104),(69,107),(77,102),(91,100),(104,100),(114,98),(120,105),(139,106)],
}


def bow_frames(idle, blinking, outfit, count):
    """先行手礼再低头，头发自然遮住靠近衣领的手。"""
    style = STYLES[outfit]
    chin = style.mouth + 7
    waist = 143 if outfit == "white" else 148
    edge_x, edge_y = zip(*BOW_EDGE[outfit])
    edge = np.interp(X, edge_x, edge_y)
    head_mask = np.clip(edge + .5 - Y, 0, 1).astype("float32")
    # 礼裙轻提裙边，学院装单手抚胸，斗篷向一侧展开。
    poses = {"original": {}, "white": {-1:(29,143), 1:(29,143)},
             "navy": {-1:(6,119)}, "star": {-1:(12,128), 1:(53,133)}}
    targets = poses[outfit]
    depth, rise, release = {"original": (1,.49,.51), "white": (.87,.43,.58),
                            "navy": (1.08,.40,.54), "star": (.76,.46,.53)}[outfit]
    upright = np.asarray(bare_torso(idle,style,targets).convert("RGBa")).copy()
    upright[head_mask >= .5] = 0
    faces = [np.asarray(image.convert("RGBa")) for image in (idle, blinking)]
    frames = [idle]
    for index in range(1, count-1):
        t = index / (count-1)
        lean = depth*envelope(t, rise, release)
        pitch = depth*envelope(t, rise-.03, release+.03)
        # 正面投影下，肩部收向腰线。袖口只略微下垂，裙摆以下保持原位。
        shoulder_drop = 9 * lean
        sleeve_drop = 3 * lean
        body_y = np.interp(Y, [shoulder_drop, chin+shoulder_drop, waist+sleeve_drop, 165, 208],
                           [0, chin, waist, 165, 208]).astype("float32")
        body = cv2.remap(upright, X, body_y, cv2.INTER_LINEAR)
        if targets:
            hands = Image.new("RGBA",point(*SIZE))
            draw = ImageDraw.Draw(hands)
            for side, (reach, height) in targets.items():
                pose_arm(draw, style, side, envelope(t,.29,.70), shoulder_drop*.8,
                         reach, height-4*lean, 31, 131)
            back = Image.frombytes("RGBa", SIZE, body.tobytes()).convert("RGBA")
            back.alpha_composite(hands.resize(SIZE,Image.Resampling.LANCZOS))
            body = np.asarray(back.convert("RGBa"))

        # 低头时先露出头顶，刘海顺着额头前移，闭眼和下巴逐渐靠近。
        source = np.array([0, chin-75, chin-49, style.eye, chin, 118, 208])
        target = source + 18*lean + pitch*np.array([3, 0, 9, 12, 6, 6, 6])
        head_y = np.interp(Y, target, source, left=-1).astype("float32")
        head_x = style.center + (X-style.center)/(1+.025*pitch)
        portrait = faces[int(.15 <= t <= .83)]
        head = cv2.remap(portrait, head_x, head_y, cv2.INTER_LINEAR)
        mask = cv2.remap(head_mask, head_x, head_y, cv2.INTER_LINEAR)[:, :, None]
        front = head * mask
        pixels = front + body * (1-front[:, :, 3:4]/255)
        frames.append(Image.frombytes("RGBa", SIZE, np.rint(pixels).astype("uint8").tobytes()).convert("RGBA"))
    return frames + [idle]


def arm(draw, style, shoulder, elbow, wrist, palm_angle=None, opening=0, scale=1.0, side=None):
    """袖子沿肩、肘、腕连续弯曲，手腕可以独立于前臂转动，支持等比缩放与可选显式侧别。"""
    shoulder = np.asarray(shoulder, dtype=float)
    elbow = np.asarray(elbow, dtype=float)
    wrist = np.asarray(wrist, dtype=float)
    width = (9 if style is STYLES["white"] else 13) * scale
    # 前臂稍宽，肘部转角用一小段圆弧过渡。
    bend = [elbow + .32*((1-u)**2*(shoulder-elbow) + u*u*(wrist-elbow))
            for u in np.linspace(0,1,8)]
    for color, diameter in ((INK, width+3*scale), (style.sleeve, width)):
        stroke(draw,[shoulder,*bend,wrist],color,max(0.8, diameter))
        for joint in (shoulder, bend[3], wrist):
            oval(draw,*joint,diameter/2,diameter/2,color)
    vector = np.subtract(wrist,elbow)
    direction = vector / max(1.,np.linalg.norm(vector))
    if style is STYLES["white"]:
        # 袖口围绕上臂转动，手套沿着前臂延伸。
        axis = (elbow-shoulder) / max(1, np.linalg.norm(elbow-shoulder))
        center = shoulder + axis*(4*scale)
        across = np.array([-axis[1],axis[0]])
        for offset in (-4*scale,0,4*scale):
            oval(draw,*(center+across*offset),3.6*scale,3.1*scale,"#fff8f5","#996e76",max(0.8, 1*scale))
    else:
        shadow = "#be875e" if style is STYLES["original"] else "#2c243e"
        crease = (wrist+elbow)/2
        stroke(draw,[crease, crease+direction*(4*scale)+(-2*scale,1*scale)],shadow,max(0.8, 1*scale))
        perpendicular = np.array([-direction[1],direction[0]]) * (width*.49)
        center = wrist - direction*(3*scale)
        for color, thickness in ((INK,5.5*scale),(style.trim,3*scale)):
            stroke(draw,[center-perpendicular,center+perpendicular],color,max(0.8, thickness))
    if palm_angle is None or opening <= .01:
        x,y = wrist+direction*(5*scale)
        oval(draw,x,y,5.9*scale,5.8*scale,SKIN,INK,max(0.8, 1.5*scale))
        stroke(draw, [(x-3*scale,y+1*scale),(x-.5*scale,y+2*scale),(x+1*scale,y+.6*scale)],"#b67c66",max(0.7, .9*scale))
        return
    # 手掌朝外，四指分开；绕腕转动，拇指始终朝向人物。
    angle = radians(palm_angle)
    is_right = (side > 0) if side is not None else (shoulder[0] > style.center)
    def hand_point(u,v):
        if is_right:
            u = -u
        u, v = u * scale, v * scale
        return wrist + (u*cos(angle)-v*sin(angle), u*sin(angle)+v*cos(angle))
    for color, extra in ((INK,2.6*scale),(SKIN,0)):
        oval(draw,*hand_point(0,-4),(5+opening*2)*scale+extra/2,(5+opening*1.5)*scale+extra/2,color)
        for u,v,tip_x,tip_y in [(-5,-6,-8,-11),(-2,-7,-3.5,-14),(1,-7,1,-15),
                                (4,-6,5,-13),(5,-3,9,-7)]:
            end = hand_point(u+(tip_x-u)*opening, v+(tip_y-v)*opening)
            stroke(draw,[hand_point(u,v),end],color,max(0.8, 3.7*scale+extra))
            oval(draw,*end,1.85*scale+extra/2,1.85*scale+extra/2,color)


def cake(draw, x, y, outfit):
    if outfit == "white":
        for offset, color in ((-4,"#faa9be"),(4,"#ffc3cf")):
            oval(draw,x,y+offset,11,5,color,INK,1.3)
        stroke(draw,[(x-10,y),(x+10,y)],"#fff6d8",3)
        return
    if outfit == "navy":
        draw.polygon([point(x-13,y+7),point(x+11,y-12),point(x+11,y+7)],
                     fill="#ffdb92",outline=INK,width=5)
        stroke(draw,[(x-8,y+2),(x+10,y+2)],"#87ac50",3)
        stroke(draw,[(x-4,y-1),(x+10,y-1)],"#fb9581",2)
        return
    if outfit == "star":
        points = [point(x+r*sin(i*pi/5),y-r*cos(i*pi/5))
                  for i,r in enumerate([15,8]*5)]
        draw.polygon(points,fill="#ffcc58",outline=INK,width=5)
        oval(draw,x-2,y-2,2,2,"#fff8be")
        return
    draw.rounded_rectangle([point(x-12,y-8),point(x+12,y+5)],radius=8,
                           fill="#f3b46a",outline=INK,width=4)
    stroke(draw,[(x-10,y-1),(x+10,y-1)],"#fff2d3",3)
    oval(draw,x,y-7,11,3,"#fff8df",INK,1)
    oval(draw,x,y-11,4,4,"#d64841",INK,1)
    oval(draw,x-1,y-12,1,1,"#ffddd0")
    oval(draw,x,y+6,15,2.6,"#fff9eb",INK,1)


def draw_wave(draw, style, t, amount, shift, side, cycles):
    """先抬肘、再展开手掌。两次摆腕逐渐收小，最后沿原弧线收手。"""
    shoulder = np.array(style.shoulder,dtype=float) + (0,shift)
    progress = min(1., max(0., (t-.25)/.50))
    swing = sin(2*pi*cycles*progress) * (1-.24*progress)
    height = 38 if style is STYLES["white"] else 70 if style is STYLES["navy"] else 57
    upper = radians(18 + amount*(height+3*swing))
    lower = radians(12 + amount*(146+11*swing*style.wave))
    length = 19.5 - (1-amount)*(style.shoulder[1]-114)*.5
    elbow = shoulder + length*np.array([-sin(upper),cos(upper)])
    wrist = elbow + length*np.array([-sin(lower),cos(lower)])
    palm = -157 + amount*(142+20*swing*style.wave)
    if side == 1:
        for joint in (shoulder,elbow,wrist):
            joint[0] = 2*style.center-joint[0]
        palm = -palm
    arm(draw,style,shoulder,elbow,wrist,palm,ease((amount-.15)/.55))


# 每套服装按画面左、右手分别给出腕部横距、高度、肘部横距、高度、掌心角度。
# 空位保留待机原袖；两侧共用的姿势由同一个关节轨迹驱动。
CHEST = (10, 122, 25, 134)
HIP = (21, 134, 35, 133)
CHEEK = (23, 105, 31, 128)
COVER = (5, 9, 25, 133)  # 高度相对嘴部
STRETCH = (51, 90, 38, 106, 24)
SPREAD = (56, 122, 37, 123, 62)
POSES = {
    "original": {
        "伸懒腰": (STRETCH,STRETCH),
        "微笑": (None,None), "开心": (STRETCH,STRETCH),
        "被吓一跳": ((34,115,25,133,14),)*2, "生气": (HIP,HIP),
        "害羞": (CHEST,CHEST), "打哈欠": (COVER,None),
        "挥手告别": ("wave",None),
    },
    "white": {
        "伸懒腰": (CHEST,STRETCH),
        "微笑": (CHEST,None), "开心": ((13,111,27,130),)*2,
        "被吓一跳": (COVER,CHEST), "生气": ((9,129,26,134),(8,120,24,133)),
        "害羞": (CHEEK,CHEEK), "打哈欠": (COVER,CHEST),
        "挥手告别": (CHEST,"wave"),
    },
    "navy": {
        "伸懒腰": (STRETCH,HIP),
        "微笑": (None,HIP), "开心": ((44,85,37,108),HIP),
        "被吓一跳": (SPREAD,(14,118,29,131)), "生气": ((-3,124,25,130),(-3,135,26,136)),
        "害羞": (HIP,CHEEK), "打哈欠": (STRETCH,COVER),
        "挥手告别": ("wave",HIP),
    },
    "star": {
        "伸懒腰": (SPREAD,STRETCH),
        "微笑": (CHEEK,SPREAD), "开心": (SPREAD,STRETCH),
        "被吓一跳": ((43,94,32,116,20),)*2, "生气": ((29,109,33,129),)*2,
        "害羞": (COVER,(14,128,26,135)), "打哈欠": (STRETCH,STRETCH),
        "挥手告别": ("wave","wave"),
    },
}


def pose_arm(draw, style, side, amount, shift, reach, height, elbow_x, elbow_y, palm=None):
    x = style.center
    shoulder = np.array((x+side*(x-style.shoulder[0]), style.shoulder[1]+shift))
    wrist = np.array((x+side*30,148+shift)) + np.array((side*(reach-30),height-148))*amount
    elbow = np.array((x+side*25,133+shift)) + np.array((side*(elbow_x-25),elbow_y-133))*amount
    # 随前臂上抬逐渐打开手掌，避免抬手途中手指折回袖口。
    angle = None if palm is None else side*(145+(palm-145)*amount)
    arm(draw,style,shoulder,elbow,wrist,angle,ease((amount-.42)/.58))


def draw_snack(layer, outfit, t, amount, shift):
    style = STYLES[outfit]
    # 原装托盘，礼裙单手小口品尝，学院装另一手叉腰，斗篷把饼干从侧面送到嘴边。
    rise, release, offset = {"original": (.38,.66,0), "white": (.46,.59,-10),
                             "navy": (.31,.70,9), "star": (.42,.58,19)}[outfit]
    bite = envelope(t-.12,rise-.12,release-.12)
    food_y = 139 - (125-style.mouth)*bite + 1.6*sin(8*pi*t)*bite
    food_x = offset*(1-bite)
    draw = ImageDraw.Draw(layer)
    for side in (-1,1):
        if outfit=="white" and side==1:
            pose_arm(draw,style,side,amount,shift,*CHEST)
        elif outfit=="navy" and side==-1:
            pose_arm(draw,style,side,amount,shift,*HIP)
        else:
            grip = {"original":18, "white":12, "navy":13, "star":14}[outfit]
            pose_arm(draw,style,side,amount,shift,side*food_x+grip,
                     food_y+7,25+side*food_x*.5,133-10*bite)
    if amount>.25:
        plate = Image.new("RGBA",point(*SIZE))
        cake(ImageDraw.Draw(plate),style.center+food_x,food_y+shift+9*(1-amount),outfit)
        opacity = ease((amount-.25)/.55)
        plate.putalpha(plate.getchannel("A").point(lambda a: round(a*opacity)))
        layer.alpha_composite(plate)


def draw_pose(layer, outfit, action, t, amount, shift, poses):
    if action=="吃糕点":
        draw_snack(layer,outfit,t,amount,shift)
        return
    draw = ImageDraw.Draw(layer)
    style = STYLES[outfit]
    for side, pose in poses.items():
        if pose=="wave":
            phase = 1-t if outfit=="star" and side==1 else t
            cycles = {"original":2,"white":1,"navy":3,"star":2}[outfit]
            draw_wave(draw,style,phase,amount,shift,side,cycles)
            continue
        reach, height, elbow_x, elbow_y, *palm = pose
        if pose is COVER:
            height += style.mouth
        if action in ("开心","被吓一跳"):
            height += (side*5 if outfit=="star" else 2)*sin(6*pi*t)
        elif action=="生气" and outfit=="star":
            height += side*6*sin(6*pi*t)
        pose_arm(draw,style,side,amount,shift,reach,height,elbow_x,elbow_y,*palm)


def standing_frames(idle, blink, outfit, action, count):
    from companion_frames import companion_pose, interact
    from prop_frames import prop_pose
    if action in ("注视","拖动"):
        return interact(idle,outfit,action,count)
    style = STYLES[outfit]
    pair = POSES[outfit].get(action, (None,None))
    poses = {side:pose for side,pose in zip((-1,1),pair) if pose is not None}
    sides = (-1,1) if action in ("吃糕点","思考","专属道具") else tuple(poses)
    # 眨眼图还有呼吸位移，只取眼周，避免笑起来时衣角和鞋跟跟着跳动。
    resting = bare_torso(idle,style,sides) if sides else idle
    eyes = (int(style.center)-25,int(style.eye)-10,int(style.center)+26,int(style.eye)+9)
    blinking = resting.copy()
    blinking.paste(blink.crop(eyes),eyes)
    if action == "呼吸":
        # 肩颈随呼吸上抬，鞋跟留在基线。眨眼只换眼部区域。
        return [posture(blinking if i == 23 else idle, style,
                        -1.8*sin(pi*i/count)**2, .55*sin(2*pi*i/count), 0)
                for i in range(count)]
    if action == "鞠躬":
        return bow_frames(idle, blinking, outfit, count)
    images = [resting, blinking]
    frames = [idle]
    for i in range(1,count-1):
        t = i/(count-1)
        if action == "专属道具":
            frames.append(prop_pose(images,style,outfit,t))
            continue
        if action in ("坐下","睡觉","思考"):
            amount = envelope(t,.21,.79)
            closed = (.17<t<.82) if action=="睡觉" else (.54<t<.60)
            frames.append(companion_pose(images[int(closed)],style,outfit,action,t,amount))
            continue
        rise, release = {"original":(.26,.74),"white":(.34,.64),
                         "navy":(.21,.70),"star":(.29,.76)}[outfit]
        amount = envelope(t,rise,release)
        nod = 1.6*sin(2*pi*t)*amount
        tilt = lift = 0
        closed = False
        if action=="挥手告别":
            tilt = (4.5 + .8*sin(4*pi*t))*amount*style.wave
            closed = .38<t<.53
        elif action=="伸懒腰":
            amount = envelope(t, .38, .65)
            tilt = -5*amount*style.wave
            nod = -3*amount
            closed = .26<t<.71
        elif action=="微笑":
            tilt = -6*sin(pi*t)**2
            closed = .32<t<.74
        elif action=="开心":
            amount = envelope(t-.06,rise,.55)
            # 脚跟落下时屈膝缓冲，抬头的幅度收在呆毛上方的留白内。
            lift = 5*envelope(t-.24,.18,.30)
            nod = 2.2*sin(4*pi*t)*sin(pi*t)
            closed = .24<t<.77
        elif action=="被吓一跳":
            amount = envelope(t,.16,.57)
            lift = 5*envelope(t,.14,.23)
            tilt = 3*sin(5*pi*t)*amount
            closed = .68<t<.78
        elif action=="害羞":
            nod = (5+sin(4*pi*t))*amount
            tilt = -7*amount*style.wave
            closed = .27<t<.63
        elif action=="生气":
            tilt = 3.5*sin(4*pi*t+.30)*amount
            nod = 2*amount
        elif action=="打哈欠":
            closed = .16<t<.83
            nod = -3*sin(pi*t)
            tilt = 4*sin(pi*t)
        elif action=="吃糕点":
            closed = .40<t<.67
            nod = 2.2*sin(8*pi*t+.25)*amount
        if outfit=="white":
            lift *= .35
            nod = .6*nod + 2.5*amount
            tilt = -.7*tilt + 2*amount
        elif outfit=="navy":
            tilt = .35*tilt
            nod += 3*sin(pi*t)**4
            if action=="微笑":
                closed = .42<t<.56
        elif outfit=="star":
            tilt = .55*tilt + 6*sin(2*pi*t)*amount
            if action=="开心":
                lift = 4*sin(2*pi*t)**2
        source = images[int(closed)]
        portrait = face(source,style,action,amount,closed)
        body = posture(portrait,style,nod,tilt,lift)
        if sides:
            layer = Image.new("RGBA",point(*SIZE))
            shift = nod*.7-lift
            draw_pose(layer,outfit,action,t,amount,shift,poses)
            body.alpha_composite(layer.resize(SIZE,Image.Resampling.LANCZOS))
        frames.append(body)
    return frames + [idle]
