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


def bouquet(draw, x, y, t):
    polygon(draw,[(x-17,y-13),(x+17,y-13),(x+4,y+11),(x-4,y+11)],"#f9c1bd")
    for dx,dy in ((-13,-14),(13,-14),(0,-23)):
        oval(draw,x+dx,y+dy,8,5,"#83bf91",INK,1)
    for dx,dy,color in ((-10,-15,"#fff8ed"),(9,-16,"#fff8ed"),(0,-22,"#ffbbcd"),(0,-11,"#ffffff")):
        for i in range(5):
            a = i*2*pi/5
            oval(draw,x+dx+5*sin(a),y+dy+5*cos(a),4,4,color,"#b57386",.8)
        oval(draw,x+dx,y+dy,3,3,"#fabe48",INK,.8)
    for sign in (-1,1):
        oval(draw,x+sign*5,y+2,5,3,"#cf6589",INK,1)
    oval(draw,x,y+2,2,2,"#fff4a2")
    for start in (.37,.48):
        u = (t-start)/.36
        if 0 < u < 1:
            size = sin(pi*u)
            oval(draw,x+13+36*u,y-20+47*u+4*sin(3*pi*u),5*size,3*size,"#ffb2c7","#bd7183",.8)


def book(draw, x, y, t):
    for sign in (-1,1):
        edge = x+sign*24
        polygon(draw,[(x,y-9),(edge,y-15),(edge,y+9),(x,y+15)],"#416596")
        polygon(draw,[(x,y-10),(edge,y-17),(edge,y+5),(x,y+11)],"#fff1ce")
        for line in (-6,-2,2):
            stroke(draw,[(x+sign*4,y+line),(edge-sign*4,y+line-4)],"#986c51",1)
    stroke(draw,[(x+3,y+9),(x+3,y+18)],"#c34148",3)
    # 书页绕书脊翻转，过中线时只露出纸边。
    for start in (.26,.53):
        u = ease((t-start)/.21)
        if 0 < u < 1:
            px = x+23*cos(pi*u)
            py = y-16-13*sin(pi*u)
            polygon(draw,[(x,y-10),(px,py),(px,py+22),(x,y+11)],"#fffbed","#a57d62")


def wand(draw, x, y, t):
    def tip(time):
        angle = .42+.73*sin(4*pi*(time-.21))
        return x+29*sin(angle), y-29*cos(angle)

    for i in range(1,8):
        tx,ty = tip(t-i*.012)
        radius = (8-i)*.45*envelope(t,.32,.72)
        oval(draw,tx,ty+i,radius,radius,"#ffb357")
    tx,ty = tip(t)
    for color,width in ((INK,6),("#f3b2fc",3)):
        stroke(draw,[(x,y),(tx,ty)],color,width)
    polygon(draw,[(tx+r*sin(i*pi/5+t*3),ty-r*cos(i*pi/5+t*3))
                  for i,r in enumerate([13,6]*5)],"#ffcf54")
    oval(draw,tx,ty,3.6,3.6,"#fffcec")
    for i in range(4):
        u = (t-.25-i*.09)/.30
        if 0 < u < 1:
            sx,sy = x+19*sin(2*i)+9*u,y-32-38*u
            r = 5*sin(pi*u)
            stroke(draw,[(sx-r,sy),(sx+r,sy)],"#da9030",1.6)
            stroke(draw,[(sx,sy-r),(sx,sy+r)],"#da9030",1.6)


def prop_pose(images, style, outfit, t):
    amount = envelope(t,.21,.78)
    layer = Image.new("RGBA",point(*SIZE))
    arms = ImageDraw.Draw(layer)
    prop = Image.new("RGBA",layer.size)
    draw = ImageDraw.Draw(prop)
    x = style.center
    if outfit == "original":
        # 独立的短缓冲脉冲，抛出时手腕回到原高度。
        dip = sum(sin(pi*(t-start)/.09)**2 for start in (.11,.46,.75) if start < t < start+.09)
        pose_arm(arms,style,-1,amount,0,21,134,35,133)
        pose_arm(arms,style,1,amount,0,51,117+8*dip,35,132)
        orange(draw,x+30+25*amount,137+(-36+8*dip)*amount,t)
        tilt,nod,closed = 5,-3+4*dip,.81<t<.89
    elif outfit == "white":
        sniff = envelope(t-.10,.30,.47)
        y = 143-18*sniff
        for side in (-1,1):
            pose_arm(arms,style,side,amount,0,11,y,25,136)
        bouquet(draw,x,y,t)
        tilt,nod,closed = -5*sniff,4*sniff,.34<t<.66
    elif outfit == "navy":
        y = 147-21*amount
        for side in (-1,1):
            pose_arm(arms,style,side,amount,0,30,y+9,34,136)
        book(draw,x,y,t)
        for side in (-1,1):
            oval(draw,x+side*23,y+5,4,4,"#ffeddd",INK,1.2)
        tilt,nod,closed = 3*sin(7*pi*t),5+sin(8*pi*t),.49<t<.54
    else:
        wave = sin(4*pi*(t-.21))
        pose_arm(arms,style,-1,amount,0,12,123,25,135)
        pose_arm(arms,style,1,amount,0,48+5*wave,117-8*wave,35,134)
        wand(draw,x+30+(21+5*wave)*amount,148-(35+8*wave)*amount,t)
        tilt,nod,closed = 5*wave,-2*wave,.68<t<.76
    prop.putalpha(prop.getchannel("A").point(lambda a: round(a*ease((amount-.22)/.72))))
    layer.alpha_composite(prop)
    portrait = images[int(closed)]
    if outfit in ("original","star"):
        portrait = face(portrait,style,"微笑",amount,closed)
    body = posture(portrait,style,nod*amount,tilt*amount,0)
    body.alpha_composite(layer.resize(SIZE,Image.Resampling.LANCZOS))
    return body
