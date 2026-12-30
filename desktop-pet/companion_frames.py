"""按服装生成休息、专注和鼠标互动帧，沿用站姿的脸和关节。"""
from math import pi, sin, cos

import cv2
import numpy as np
from PIL import Image, ImageDraw

from standing_frames import (STYLES, SIZE, X, Y, INK, HIP, CHEST, CHEEK,
                             point, pose_arm, posture, stroke, oval)


def sample(image, x, y):
    pixels = cv2.remap(np.asarray(image.convert("RGBa")), x.astype("float32"),
                       y.astype("float32"), cv2.INTER_LINEAR)
    return Image.frombytes("RGBa", SIZE, pixels.tobytes()).convert("RGBA")


def jump_frames(base, idle, outfit, action):
    """四套服装独立的多阶段起跳与落地缓冲：保留完整脸发衣饰，不整张压扁、手脚无断层。"""
    from gesture_identity import cell
    from ledge_frames import (HIP_Y, billow_hem, blend_arm_fk,
                              blink_eyes_copy, compose_rig,
                              draw_leg_articulated, draw_petal,
                              draw_star_spark, map_joint, solve_elbow,
                              strip_legs, warp_rigid)
    from standing_frames import arm, bare_torso, ease, face

    style = STYLES[outfit]
    blink = cell(base, 3 if outfit == "original" else 1)
    torso_base = strip_legs(bare_torso(idle, style, (-1, 1)), outfit)
    torso_blink = blink_eyes_copy(torso_base, blink, style)
    pivot = (style.center, 116.0)

    def bend(amount, landing_phase=False):
        """只下沉重心并屈膝，头部与脸部保持刚性比例，鞋底稳停 y=198。"""
        if amount <= 0.001:
            return idle
        drop = (7.5 if outfit == "white" else 9.5) * amount
        tilt = {"original": -3.0, "white": 2.5, "navy": -4.0, "star": 3.5}[outfit] * amount
        src = torso_blink if (landing_phase and amount > 0.75 and outfit == "white") else torso_base
        body = face(src, style, "微笑", amount * 0.8, landing_phase and amount > 0.75 and outfit == "white")
        body = billow_hem(body, outfit,
                          flare=(0.10 if outfit in ("white", "star") else 0.05) * amount,
                          sway=1.8 * amount if outfit == "star" else 0.0)
        body = warp_rigid(body, pivot, tx=0.0, ty=drop, angle_deg=tilt)

        l_sh = map_joint((style.shoulder[0], style.shoulder[1]), pivot, 0, drop, tilt)
        r_sh = map_joint((2 * style.center - style.shoulder[0], style.shoulder[1]), pivot, 0, drop, tilt)
        l_hip = map_joint((style.center - 10, HIP_Y[outfit]), pivot, 0, drop, tilt)
        r_hip = map_joint((style.center + 10, HIP_Y[outfit]), pivot, 0, drop, tilt)

        def draw_legs(draw):
            # 脚踝固定在 y=191（鞋底 y=198），膝盖随下蹲自然向外前方微屈。
            for side, hip in ((-1, l_hip), (1, r_hip)):
                ankle = np.array((style.center + side * (11.5 + 1.5 * amount), 191.5))
                mid_y = (hip[1] + ankle[1]) * 0.5
                knee = np.array((hip[0] + side * (4.5 * amount), mid_y + 1.5 * amount))
                draw_leg_articulated(draw, hip, knee, ankle, outfit, far=False, toe_dir=side * 0.4 + 0.5)

        def draw_arms(draw):
            l_rest = np.array((style.center - 30.0, 148.0 + drop))
            r_rest = np.array((style.center + 30.0, 148.0 + drop))
            if outfit == "original":
                l_tgt = np.array((style.center - 44.0, 138.0 + drop))
                r_tgt = np.array((style.center + 44.0, 138.0 + drop))
            elif outfit == "white":
                l_tgt = np.array((style.center - 27.0, 150.0 + drop))
                r_tgt = np.array((style.center + 27.0, 150.0 + drop))
            elif outfit == "navy":
                l_tgt = np.array((style.center - 38.0, 144.0 + drop))
                r_tgt = np.array((style.center + 36.0, 132.0 + drop))
            else:
                l_tgt = np.array((style.center - 48.0, 136.0 + drop))
                r_tgt = np.array((style.center + 48.0, 136.0 + drop))
            lw = l_rest + (l_tgt - l_rest) * amount
            rw = r_rest + (r_tgt - r_rest) * amount
            # 下垂手臂法线恒朝左，左正右负使双肘自然微外弯并在近站姿平顺接回 idle。
            bend_amt = 0.26 + 0.16 * amount
            arm(draw, style, l_sh, solve_elbow(l_sh, lw, bend_amt), lw)
            arm(draw, style, r_sh, solve_elbow(r_sh, rw, -bend_amt), rw)

        return compose_rig(body, draw_legs, draw_arms)

    landing = [bend(a, True) for a in (0, .55, .92, 1, .83, .56, .28, .08, 0)]
    if action == "落地":
        return landing

    frames = [bend(a, False) for a in (0, .37, .85, 1, .48)]
    for i in range(10):
        u = i / 9.0
        apex = sin(pi * u)
        rise = cos(pi * u)
        ty = -6.5 * apex
        tilt = {"original": 5.5 * rise, "white": -3.5 * apex + 2.0 * rise,
                "navy": 6.0 * rise - 2.0 * apex, "star": -5.0 * apex + 4.0 * rise}[outfit]
        closed = (outfit in ("original", "white") and 0.30 < u < 0.70)
        src = torso_blink if closed else torso_base
        mood = "开心" if outfit in ("original", "star") else "微笑"
        body = face(src, style, mood, 0.55 + 0.45 * apex, closed)
        body = billow_hem(body, outfit,
                          flare=(0.15 if outfit == "star" else 0.10 if outfit == "white" else 0.06) * apex,
                          sway=(-4.5 if outfit == "star" else 1.8) * rise,
                          lift=4.0 * apex * (1.2 if outfit in ("white", "star") else 0.8))
        body = warp_rigid(body, pivot, tx=0.0, ty=ty, angle_deg=tilt)

        l_sh = map_joint((style.shoulder[0], style.shoulder[1]), pivot, 0, ty, tilt)
        r_sh = map_joint((2 * style.center - style.shoulder[0], style.shoulder[1]), pivot, 0, ty, tilt)
        l_hip = map_joint((style.center - 10, HIP_Y[outfit]), pivot, 0, ty, tilt)
        r_hip = map_joint((style.center + 10, HIP_Y[outfit]), pivot, 0, ty, tilt)

        def draw_air_legs(draw):
            if outfit == "original":
                # 元气跨跳：左膝上提，右小腿欢快后勾。
                lk = l_hip + (-6 * apex, 16 - 8 * apex)
                la = lk + (-3 * apex, 17 - 4 * apex)
                rk = r_hip + (5 * apex, 17 - 3 * apex)
                ra = rk + (9 * apex, 14 - 5 * apex)
                draw_leg_articulated(draw, l_hip, lk, la, outfit, far=False, toe_dir=-0.4)
                draw_leg_articulated(draw, r_hip, rk, ra, outfit, far=True, toe_dir=0.8)
            elif outfit == "white":
                # 白裙优雅并腿轻收，脚尖微垂。
                for side, hip in ((-1, l_hip + (2, 0)), (1, r_hip - (2, 0))):
                    k = hip + (side * 2 * apex, 16 - 4 * apex)
                    a = k + (side * 3 * apex - 3 * rise, 16 - 4 * apex)
                    draw_leg_articulated(draw, hip, k, a, outfit, far=(side == -1), toe_dir=0.5)
            elif outfit == "navy":
                # 学院装利落纵跃：右膝高抬、左腿舒展蹬伸。
                lk = l_hip + (-5 * apex, 19 - 2 * apex)
                la = lk + (-4 * apex, 18)
                rk = r_hip + (8 * apex, 14 - 10 * apex)
                ra = rk + (1 * apex, 16 - 5 * apex)
                draw_leg_articulated(draw, l_hip, lk, la, outfit, far=True, toe_dir=0.7)
                draw_leg_articulated(draw, r_hip, rk, ra, outfit, far=False, toe_dir=1.0)
            else:
                # 星夜斗篷轻浮悬跃，双脚俏皮微交叠。
                lk = l_hip + (-2 * apex, 17 - 5 * apex)
                la = lk + (6 * apex, 16 - 4 * apex)
                rk = r_hip + (2 * apex, 17 - 5 * apex)
                ra = rk + (-6 * apex, 16 - 4 * apex)
                draw_leg_articulated(draw, l_hip, lk, la, outfit, far=True, toe_dir=0.5)
                draw_leg_articulated(draw, r_hip, rk, ra, outfit, far=False, toe_dir=-0.5)

        def draw_air_arms(draw):
            if outfit == "original":
                l_w = np.array((style.center - 50, 90 - 6 * apex + ty))
                r_w = np.array((style.center + 50, 90 - 6 * apex + ty))
                arm(draw, style, l_sh, solve_elbow(l_sh, l_w, -0.7), l_w, -22, 0.85 * apex)
                arm(draw, style, r_sh, solve_elbow(r_sh, r_w, 0.7), r_w, 22, 0.85 * apex)
            elif outfit == "white":
                # 左手轻压礼裙裙摆保持微外弯；右手空中前后各约 4 帧过渡举起/放下并保留顶点招手。
                l_w = np.array((style.center - 27.0, 149.0 + ty))
                arm(draw, style, l_sh, solve_elbow(l_sh, l_w, 0.42), l_w)
                raise_amt = ease(min((i + 1) / 4.5, (10 - i) / 4.5))
                r_down = np.array((style.center + 28.0, 149.0 + ty))
                r_up = np.array((style.center + 44.0, 108.0 - 8.0 * apex + ty))
                r_el, r_w = blend_arm_fk(r_sh, solve_elbow(r_sh, r_down, -0.35), r_down,
                                         solve_elbow(r_sh, r_up, 0.7), r_up, raise_amt)
                palm_open = 0.7 * ease((raise_amt - 0.55) / 0.45) * apex
                arm(draw, style, r_sh, r_el, r_w, 38 if palm_open > 0.01 else None, palm_open)
            elif outfit == "navy":
                # 右臂前上轻挥，左臂后摆保持平衡且自然外弯。
                l_w = np.array((style.center - 44, 132 + 6 * apex + ty))
                r_w = np.array((style.center + 42, 92 - 6 * apex + ty))
                arm(draw, style, l_sh, solve_elbow(l_sh, l_w, 0.42), l_w)
                arm(draw, style, r_sh, solve_elbow(r_sh, r_w, 0.7), r_w, 20, 0.5 * apex)
            else:
                # 双臂舒展如乘风漂浮。
                l_w = np.array((style.center - 54, 108 - 8 * apex + ty))
                r_w = np.array((style.center + 54, 108 - 8 * apex + ty))
                arm(draw, style, l_sh, solve_elbow(l_sh, l_w, -0.5), l_w, -45, 0.85 * apex)
                arm(draw, style, r_sh, solve_elbow(r_sh, r_w, 0.5), r_w, 45, 0.85 * apex)

        def draw_air_fx(draw):
            if outfit == "white":
                draw_petal(draw, style.center - 30 + 18 * u, 140 - 24 * apex, 3.8 * apex, angle=u * 5)
                draw_petal(draw, style.center + 34 - 12 * u, 154 - 18 * apex, 3.2 * apex, angle=-u * 4)
            elif outfit == "star":
                draw_star_spark(draw, style.center - 40, 146 - 16 * apex, 4.4 * apex, angle=u * 6)
                draw_star_spark(draw, style.center + 42, 134 - 20 * apex, 3.8 * apex, angle=-u * 5)

        frames.append(compose_rig(body, draw_air_legs, draw_air_arms, draw_air_fx))
    return frames + [bend(a, True) for a in (.3, .88, 1, .62, .2, 0)]


def interact(idle, outfit, action, count):
    style = STYLES[outfit]
    frames = []
    for index in range(count):
        if action == "注视":
            dx, dy = index % 3 - 1, index // 3 - 1
            # 只移动眼睛附近的像素，头发与脸部轮廓保持独立。
            eyes = np.clip(1-((abs(X-style.center)-15)/11)**2-((Y-style.eye)/10)**2,0,1)
            face = sample(idle, X-2*dx*eyes, Y-1.5*dy*eyes)
            frames.append(posture(face,style,dy*1.5,dx*2,0))
        else:
            phase = 2*pi*index/count
            legs = np.clip((Y-166)/26,0,1)
            side = np.clip((X-style.center)/8,-1,1)
            frames.append(sample(idle, X-legs*(4*sin(phase)+side*3),
                                 Y+legs*(4+side*3*cos(phase))))
    return frames


def seated(image, style, outfit, amount, phase):
    # 臀部下沉，膝盖分开，鞋底向前翻，保持落地高度。
    hem = {"white":173,"star":163,"original":161,"navy":160}[outfit]
    drop = (185-hem)*amount
    legs = np.clip((Y-hem-drop)/(198-hem-drop),0,1)
    side = np.clip((X-style.center)/7,-1,1)
    spread = (13+1.5*sin(phase))*amount
    # 两腿分别取样，禁止跨过中线再次采到另一条腿。
    source_x = X-side*spread*legs
    source_x = np.where(abs(X-style.center) < spread*legs, -1, source_x)
    body = sample(image,source_x,Y-drop*(1-legs))
    layer = Image.new("RGBA",point(*SIZE))
    draw = ImageDraw.Draw(layer)
    for sign in (-1,1):
        x = style.center+sign*(10+spread)
        y = 193-3*amount
        oval(draw,x,y,8*amount,11*amount,style.sleeve,INK,1.8*amount)
        oval(draw,x,y+2,6*amount,7*amount,"#714642",INK,1.2*amount)
    body.alpha_composite(layer.resize(SIZE, Image.Resampling.LANCZOS))
    return body


def companion_pose(image, style, outfit, action, t, amount):
    phase = 4*pi*t
    layer = Image.new("RGBA",point(*SIZE))
    draw = ImageDraw.Draw(layer)
    if action == "思考":
        poses = {
            "original": (CHEEK,HIP), "white": ((10,106,28,129),CHEST),
            "navy": ((21,112,31,130),(-2,136,26,136)), "star": (CHEST,(43,119,32,136)),
        }
        tilt = {"original":-7,"white":5,"navy":-2,"star":8}[outfit]
        for sign, pose in zip((-1,1),poses[outfit]):
            pose_arm(draw,style,sign,amount,0,*pose)
        if outfit == "navy":
            x = style.center-24
            y = 148-39*amount
            stroke(draw,[(x,y+9*amount),(x-amount*(7+3*sin(phase)),y-14*amount)],INK,4*amount)
            stroke(draw,[(x,y+8*amount),(x-amount*(7+3*sin(phase)),y-13*amount)],"#f0bb54",2*amount)
        if outfit == "star":
            x, y = style.center+52+5*cos(phase), 96+5*sin(phase)
            points = [point(x+amount*r*sin(i*pi/5+phase/3), y-amount*r*cos(i*pi/5+phase/3))
                      for i,r in enumerate([10,5]*5)]
            draw.polygon(points,fill="#ffd465",outline=INK,width=3)
        body = posture(image,style,2*sin(phase)*amount,(tilt+2*sin(phase))*amount,0)
    else:
        sleep = action == "睡觉"
        body = posture(image,style,(2*sin(phase)+(6 if sleep else 1))*amount,
                       (10 if sleep else 3*sin(phase))*amount,0)
        body = seated(body,style,outfit,amount,phase)
        if sleep:
            for i in range(2):
                x,y = 140+i*12,66-i*14+4*sin(phase)
                stroke(draw,[(x+u*amount,y+v*amount) for u,v in [(0,0),(9,0),(0,10),(9,10)]],
                       "#8063b8",3*amount)
    body.alpha_composite(layer.resize(SIZE,Image.Resampling.LANCZOS))
    return body
