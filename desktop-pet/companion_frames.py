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
    from gesture_identity import cell
    style = STYLES[outfit]

    def bend(amount):
        if not amount:
            return idle
        weight = np.clip((199-Y)/43,0,1)
        return sample(idle,X,Y-7*amount*weight)

    landing = [bend(a) for a in (0,.55,.92,1,.83,.56,.28,.08,0)]
    if action == "落地":
        return landing
    frames = [bend(a) for a in (0,.37,.85,1,.48)]
    for i in range(10):
        pose = cell(base,33+min(2,i//3)) if outfit=="original" else cell(base,5)
        phase = pi*i/9
        frames.append(posture(pose,style,2*cos(phase),3*cos(phase),2*sin(phase)))
    return frames + [bend(a) for a in (.3,.88,1,.62,.2,0)]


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
