"""供桌宠动作共用的图集裁格和头部定位。"""

import cv2
import numpy as np


def head_landmarks(frame):
    """从发顶、太阳穴和下颌定位头部；衣服和抬起的手不参与尺度计算。"""
    red, green, blue, alpha = np.asarray(frame).astype(np.int16).transpose(2, 0, 1)
    hair = ((red > 150) & (red-green > 39) & (green-blue > -2) &
            (green-blue < 49) & (alpha > 160))
    _, labels, stats, _ = cv2.connectedComponentsWithStats(hair.astype('uint8'))
    scalp = 1 + np.argmax(stats[1:, cv2.CC_STAT_AREA])
    y, x = np.nonzero(labels == scalp)
    left, right = np.percentile(x, (1, 99))
    width = right-left
    cx = (left+right)/2
    top = np.flatnonzero(np.bincount(y) > width*.32)[0]
    skin = ((red > 186) & (green > 152) & (red-green < 49) &
            (green-blue > 2) & (green-blue < 45) & (alpha > 160))
    yy, xx = np.indices(skin.shape)
    skin &= ((abs(xx-cx) < width*.39) & (yy > top+width*.37) &
             (yy < top+width*1.11))
    _, face_labels, face_stats, _ = cv2.connectedComponentsWithStats(skin.astype('uint8'))
    cheek = 1 + np.argmax(face_stats[1:, cv2.CC_STAT_AREA])
    face_rows = np.nonzero(face_labels == cheek)[0]
    chin = np.percentile(face_rows, 99) + 1
    return cx, top, width, chin


def cell(sheet, number):
    columns = sheet.width // 192
    x, y = number % columns * 192, number // columns * 208
    return sheet.crop((x, y, x+192, y+208))
