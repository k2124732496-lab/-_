"""文件职责：提取生成的连续动作条，清理背景并以共享尺度注册到宠物单元格。"""
from __future__ import annotations

import math
from pathlib import Path
from statistics import median

import numpy as np
from PIL import Image

from tools.extract_strip_frames import connected_components

CELL_WIDTH = 192
CELL_HEIGHT = 208
ALPHA_THRESHOLD = 16
CHROMA_RANGE = 205
CHROMA_BRIGHTNESS = 215
MIN_COMPONENT_RATIO = 0.20


def clear_transparent_rgb(image: Image.Image) -> Image.Image:
    pixels = np.array(image.convert("RGBA"), copy=True)
    pixels[pixels[:, :, 3] == 0, :3] = 0
    return Image.fromarray(pixels)


def clean_source(image: Image.Image) -> Image.Image:
    """只移除生成透明边缘中的高饱和背景残留，不改变角色的绘制内容。"""
    pixels = np.array(image.convert("RGBA"), copy=True)
    color = pixels[:, :, :3].astype(np.int16)
    chroma = ((color.max(axis=2) - color.min(axis=2)) > CHROMA_RANGE) & (
        color.max(axis=2) > CHROMA_BRIGHTNESS
    )
    pixels[chroma | (pixels[:, :, 3] <= ALPHA_THRESHOLD)] = 0
    return clear_transparent_rgb(Image.fromarray(pixels))


def extract_pose_groups(path: Path, expected_count: int, layout_rows: int = 1) -> list[tuple[Image.Image, tuple]]:
    with Image.open(path) as opened:
        strip = clean_source(opened)
    components = connected_components(strip)
    if not components:
        raise ValueError(f"动作素材没有可见角色：{path.name}")
    largest_area = max(component["area"] for component in components)
    bodies = [component for component in components if component["area"] >= largest_area * MIN_COMPONENT_RATIO]
    if len(bodies) != expected_count:
        raise ValueError(f"{path.name} 应有 {expected_count} 个完整姿势，实际识别 {len(bodies)} 个；请检查粘连或缺帧")
    bodies.sort(key=lambda component: (int((component["bbox"][1] + component["bbox"][3]) / 2 / (strip.height / layout_rows)), component["center_x"]))
    poses = []
    for index, component in enumerate(bodies):
        left, top, right, bottom = component["bbox"]
        # 源图已裁掉的身体不能靠缩小修复，必须拒绝后重新生成这一条。
        if left == 0 or top == 0 or right == strip.width or bottom == strip.height:
            raise ValueError(f"{path.name} 第 {index + 1} 帧贴住源图边缘，可能裁切")
        mask = np.zeros((strip.height, strip.width), dtype=np.uint8)
        indices = np.asarray(component["pixels"], dtype=np.int64)
        mask.reshape(-1)[indices] = 255
        pixels = np.array(strip, copy=True)
        pixels[mask == 0] = 0
        pose = Image.fromarray(pixels).crop((left, top, right, bottom))
        poses.append((pose, (left, top, right, bottom)))
    return poses


def measure_head_width(pose: Image.Image) -> float:
    """用头部上半区的粉色头发估计尺度，避免坐下、抬手或屈膝造成整体缩放。"""
    pixels = np.asarray(pose)
    upper = pixels[: max(1, round(pose.height * 0.52))]
    color = upper[:, :, :3].astype(np.float32)
    hair = (upper[:, :, 3] > ALPHA_THRESHOLD) & (color[:, :, 0] > 160) & (
        color[:, :, 0] > color[:, :, 1] * 1.18
    ) & (color[:, :, 1] > 65) & (color[:, :, 2] > 50)
    horizontal = np.where(hair)[1]
    if horizontal.size < 20:
        raise ValueError("未识别到角色的粉色头发，不能保证动作之间的尺度一致")
    return float(np.quantile(horizontal, 0.98) - np.quantile(horizontal, 0.02) + 1)


def register_poses(poses: list[tuple[Image.Image, tuple]], settings: dict, state: str) -> tuple[list[Image.Image], dict]:
    """每条动作只使用一个比例；跳跃保留原图中的离地高度，其他动作固定脚底。"""
    widths = [measure_head_width(pose) for pose, _ in poses]
    scale = settings["head_width"] / median(widths)
    if not math.isfinite(scale) or scale <= 0:
        raise ValueError(f"{state} 的注册尺度无效")
    ground = settings["ground_baseline"]
    source_ground = max(bounds[3] for _, bounds in poses)
    max_width = max(pose.width for pose, _ in poses)
    max_extent = max((source_ground - bounds[1]) if state == "jumping" else pose.height for pose, bounds in poses)
    if max_width * scale > CELL_WIDTH - 2 * settings["safe_margin"] or max_extent * scale > ground - settings["safe_margin"]:
        raise ValueError(f"{state} 在共享头部尺度下无法完整放入单元格，请检查源图比例")
    frames = []
    for pose, bounds in poses:
        resized = pose.resize((max(1, round(pose.width * scale)), max(1, round(pose.height * scale))), Image.Resampling.LANCZOS)
        lift = round((source_ground - bounds[3]) * scale) if state == "jumping" else 0
        frame = Image.new("RGBA", (CELL_WIDTH, CELL_HEIGHT))
        frame.alpha_composite(resized, (round((CELL_WIDTH - resized.width) / 2), ground - resized.height - lift))
        frames.append(clear_transparent_rgb(frame))
    return frames, {"state": state, "scale": scale, "head_widths_source": widths, "source_bounds": [list(bounds) for _, bounds in poses]}


def load_animation_rows(source_dir: Path, profile: dict) -> tuple[dict, list]:
    rows = {}
    registration = []
    for state, settings in profile["animations"].items():
        if "mirror_from" in settings:
            source_state = settings["mirror_from"]
            if source_state not in rows:
                raise ValueError(f"{state} 的镜像来源必须先加载：{source_state}")
            rows[state] = [clear_transparent_rgb(frame.transpose(Image.Transpose.FLIP_LEFT_RIGHT)) for frame in rows[source_state]]
            continue
        poses = extract_pose_groups(source_dir / settings["source"], settings["frames"], settings.get("layout_rows", 1))
        registration_settings = profile["registration"]
        if "head_width" in settings:
            # 单条源画的头身比例可略有差异；整条共用一个尺度，脚底仍取全局基线。
            registration_settings = {**registration_settings, "head_width": settings["head_width"]}
        frames, report = register_poses(poses, registration_settings, state)
        rows[state] = [frames[index] for index in settings.get("order", range(len(frames)))]
        registration.append(report)
    return rows, registration
