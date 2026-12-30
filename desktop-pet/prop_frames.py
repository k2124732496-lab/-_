"""按服装绘制手持道具，手腕、道具和视线共用动作时间轴。"""
from math import cos, pi, sin

from PIL import Image, ImageDraw

from standing_frames import (INK, SIZE, ease, envelope, face, oval, point,
                             pose_arm, posture, stroke)


def polygon(draw, points, color, edge=INK):
    draw.polygon([point(*p) for p in points], fill=color, outline=edge, width=4)


def orange(draw, x, y, t):
    # 每次接住后手腕下沉缓冲，再向上送出。
    for start, duration, height in ((.20,.30,60),(.55,.24,39)):
        if start < t < start+duration:
            u = (t-start)/duration
            y -= height*4*u*(1-u)
            x += 8*sin(pi*u)
    oval(draw,x,y,12,11,"#ff972e",INK,1.8)
    oval(draw,x-4,y-4,3,2,"#ffe098")
    polygon(draw,[(x,y-10),(x+3,y-16),(x+11,y-16),(x+7,y-10)],"#91c657")
    for dx in (-4,4):
        oval(draw,x+dx,y,1,1.6,INK)
    stroke(draw,[(x-2,y+3),(x,y+4),(x+2,y+3)],INK,1)


def bouquet(draw, x, y, t, offer=0.0):
    """白裙送花：捧花前递时微放大花束，伴随柔和花瓣飘落。"""
    s = 1.0 + 0.14 * offer
    polygon(draw, [(x-17*s, y-13*s), (x+17*s, y-13*s), (x+4*s, y+11*s), (x-4*s, y+11*s)], "#f9c1bd")
    for dx, dy in ((-13, -14), (13, -14), (0, -23)):
        oval(draw, x+dx*s, y+dy*s, 8*s, 5*s, "#83bf91", INK, 1)
    for dx, dy, color in ((-10, -15, "#fff8ed"), (9, -16, "#fff8ed"), (0, -22, "#ffbbcd"), (0, -11, "#ffffff")):
        for i in range(5):
            a = i * 2 * pi / 5
            oval(draw, x+(dx+5*sin(a))*s, y+(dy+5*cos(a))*s, 4*s, 4*s, color, "#b57386", .8)
        oval(draw, x+dx*s, y+dy*s, 3*s, 3*s, "#fabe48", INK, .8)
    for sign in (-1, 1):
        oval(draw, x+sign*5*s, y+2*s, 5*s, 3*s, "#cf6589", INK, 1)
    oval(draw, x, y+2*s, 2*s, 2*s, "#fff4a2")
    for start in (.32, .46, .60):
        u = (t - start) / .34
        if 0 < u < 1:
            size = sin(pi * u)
            oval(draw, x+13+36*u, y-20+47*u+4*sin(3*pi*u), 5*size, 3*size, "#ffb2c7", "#bd7183", .8)


def book(draw, x, y, t, offer=0.0):
    """学院装递书：先翻页选定内容，再微微前递分享给用户。"""
    s = 1.0 + 0.12 * offer
    for sign in (-1, 1):
        edge = x + sign * 24 * s
        polygon(draw, [(x, y-9*s), (edge, y-15*s), (edge, y+9*s), (x, y+15*s)], "#416596")
        polygon(draw, [(x, y-10*s), (edge, y-17*s), (edge, y+5*s), (x, y+11*s)], "#fff1ce")
        for line in (-6, -2, 2):
            stroke(draw, [(x+sign*4*s, y+line*s), (edge-sign*4*s, y+(line-4)*s)], "#986c51", 1)
    stroke(draw, [(x+3*s, y+9*s), (x+3*s, y+18*s+2*sin(6*pi*t))], "#c34148", 3)
    # 书页绕书脊翻转，过中线时只露出纸边。
    for start in (.20, .42):
        u = ease((t - start) / .18)
        if 0 < u < 1:
            px = x + 23 * s * cos(pi * u)
            py = y - 16 * s - 13 * s * sin(pi * u)
            polygon(draw, [(x, y-10*s), (px, py), (px, py+22*s), (x, y+11*s)], "#fffbed", "#a57d62")


def wand(draw, x, y, t):
    """星夜斗篷施法：挥杖绘出流光星轨与半透明金色星环魔法阵。"""
    def tip(time):
        angle = .22 + .56 * sin(4 * pi * (time - .18))
        return x + 27 * sin(angle), y - 27 * cos(angle)

    cast = envelope(t, .28, .76)
    for i in range(1, 9):
        tx, ty = tip(t - i * .013)
        radius = (9 - i) * .48 * cast
        if radius >= 0.4:
            oval(draw, tx, ty + i * 0.8, radius, radius, "#ffb85c")
    tx, ty = tip(t)
    # 施法中段在杖尖前方展开轻盈旋转星环。
    if cast > 0.25:
        cx, cy = tx + 2, ty - 7
        ring_r = 14.0 * cast
        pts = [point(cx + ring_r * cos(k * 2 * pi / 18), cy + ring_r * 0.65 * sin(k * 2 * pi / 18))
               for k in range(19)]
        draw.line(pts, fill=(255, 214, 102, round(190 * cast)), width=max(1, round(1.5 * 3)))
        tri_pts = [point(cx + ring_r * 0.82 * cos(k * 2 * pi / 3 + t * 5),
                         cy + ring_r * 0.54 * sin(k * 2 * pi / 3 + t * 5)) for k in range(4)]
        draw.line(tri_pts, fill=(243, 178, 252, round(170 * cast)), width=max(1, round(1.2 * 3)))
    for color, width in ((INK, 6), ("#f3b2fc", 3)):
        stroke(draw, [(x, y), (tx, ty)], color, width)
    polygon(draw, [(tx + r * sin(i * pi / 5 + t * 3), ty - r * cos(i * pi / 5 + t * 3))
                   for i, r in enumerate([12, 5.5] * 5)], "#ffcf54")
    oval(draw, tx, ty, 3.4, 3.4, "#fffcec")
    for i in range(5):
        u = (t - .22 - i * .08) / .30
        if 0 < u < 1:
            sx, sy = x + 18 * sin(2.1 * i) + 8 * u, y - 28 - 38 * u
            r = 5.0 * sin(pi * u)
            stroke(draw, [(sx - r, sy), (sx + r, sy)], "#da9030", 1.6)
            stroke(draw, [(sx, sy - r), (sx, sy + r)], "#da9030", 1.6)


def prop_pose(images, style, outfit, t):
    """四套专属中键道具：原装抛橘子、白裙送花、学院装递书、斗篷施法。"""
    amount = envelope(t, .20, .80)
    layer = Image.new("RGBA", point(*SIZE))
    arms = ImageDraw.Draw(layer)
    prop = Image.new("RGBA", layer.size)
    draw = ImageDraw.Draw(prop)
    x = style.center
    if outfit == "original":
        # 独立的短缓冲脉冲，抛出时手腕回到原高度。
        dip = sum(sin(pi * (t - start) / .09) ** 2 for start in (.11, .46, .75) if start < t < start + .09)
        pose_arm(arms, style, -1, amount, 0, 21, 134, 35, 133)
        pose_arm(arms, style, 1, amount, 0, 51, 117 + 8 * dip, 35, 132)
        orange(draw, x + 30 + 25 * amount, 137 + (-36 + 8 * dip) * amount, t)
        tilt, nod, closed = 5, -3 + 4 * dip, .80 < t < .89
    elif outfit == "white":
        # 先轻闻花香再微笑双手前递送花。
        sniff = envelope(t - .06, .18, .36)
        offer = envelope(t - .34, .22, .44)
        y = 144 - 16 * sniff - 10 * offer
        reach = 11 + 8 * offer
        for side in (-1, 1):
            pose_arm(arms, style, side, amount, 0, reach, y, 25 + 4 * offer, 135)
        bouquet(draw, x, y - 2 * offer, t, offer)
        tilt, nod, closed = -5 * sniff + 3 * offer, 3 * sniff + 4 * offer, (.20 < t < .38)
    elif outfit == "navy":
        # 先翻页挑书，再双手向前递出分享。
        offer = envelope(t - .48, .18, .36)
        y = 147 - 20 * amount - 6 * offer
        reach = 30 + 5 * offer
        for side in (-1, 1):
            pose_arm(arms, style, side, amount, 0, reach, y + 9, 34, 135)
        book(draw, x, y, t, offer)
        for side in (-1, 1):
            oval(draw, x + side * (23 + 3 * offer), y + 5, 4, 4, "#ffeddd", INK, 1.2)
        tilt, nod, closed = 3 * sin(6 * pi * t) * (1 - offer) - 2 * offer, 4 + 3 * offer, (.52 < t < .60)
    else:
        # 斗篷左手蓄力护胸，右手挥星杖施法绘出魔法星环。
        wave = sin(4 * pi * (t - .18))
        pose_arm(arms, style, -1, amount, 0, 26, 118 + 3 * wave, 31, 132, 26)
        pose_arm(arms, style, 1, amount, 0, 39 + 4 * wave, 113 - 8 * wave, 31, 133)
        wand(draw, x + 30 + (11 + 4 * wave) * amount, 148 - (37 + 8 * wave) * amount, t)
        tilt, nod, closed = 6 * wave, -2.5 * wave, (.42 < t < .58)
    prop.putalpha(prop.getchannel("A").point(lambda a: round(a * ease((amount - .20) / .72))))
    layer.alpha_composite(prop)
    portrait = images[int(closed)]
    portrait = face(portrait, style, "微笑", amount, closed)
    body = posture(portrait, style, nod * amount, tilt * amount, 0)
    body.alpha_composite(layer.resize(SIZE, Image.Resampling.LANCZOS))
    return body
