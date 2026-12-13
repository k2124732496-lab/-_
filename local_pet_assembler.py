
"""文件职责：提供小丝侑本地组装入口，默认接入连续动作条并保留旧 GIF 构建入口。"""
from __future__ import annotations

import argparse
import json
import math
import sys
from collections import deque
from pathlib import Path

import numpy as np
from PIL import Image, ImageOps  # type: ignore[import-not-found]

from local_motion_pipeline import build_motion_package


CELL_WIDTH = 192
CELL_HEIGHT = 208
ATLAS_COLUMNS = 8
ATLAS_ROWS = 11

STATE_FRAME_COUNTS = {
    "idle": 6,
    "running-right": 8,
    "running-left": 8,
    "waving": 4,
    "jumping": 5,
    "failed": 8,
    "waiting": 6,
    "running": 6,
    "review": 6,
}

SOURCE_FILES = {
    "neutral": "aa63a86489d0f89b4ae7392df760280aa4c8202a.gif",
    "waving": "bce586912069e97c1084ea7e57a05252e7656f19.gif",
    "review": "b6b6526596e7128e4d53bf47d4abe37ae43bdc92.gif",
    "waiting": "2fb274356aea96f7fc80a394bb1bac42323e6292.gif",
    "jumping": "82e96a4f822013fd34524e5f3f1390a85d4cd98a.gif",
    "failed": "0c358ad79c3f5f29528b939c116425c28ce23ec5.gif",
    "directional-run": "06f2bb28355f12ca7cc800a84ebb95ba5ce7c65d.gif",
    "running": "c5c0529ed18c2ea376d6921188c6b08edb6ae72a.gif",
}

# Reference crops are refined by keeping only the largest connected character component.
SOURCE_FALLBACK_FILES = {
    "neutral": "reference-01.gif",
    "waving": "reference-02.gif",
    "review": "reference-03.gif",
    "waiting": "reference-04.gif",
    "jumping": "reference-05.gif",
    "failed": "reference-06.gif",
    "directional-run": "reference-07.gif",
    "running": "reference-08.gif",
}
SOURCE_CROPS = {
    "neutral": (160, 10, 570, 635),
    "waving": (70, 15, 545, 635),
    "review": (115, 10, 535, 630),
    "waiting": (105, 10, 480, 630),
    "jumping": (80, 15, 495, 640),
    "failed": (25, 195, 725, 605),
    "directional-run": (65, 10, 415, 630),
    "running": (105, 10, 500, 630),
}


def connected_region(mask: np.ndarray, seeds: list[tuple[int, int]]) -> np.ndarray:
    """Return the four-connected region reachable from the seeds."""
    height, width = mask.shape
    visited = np.zeros_like(mask, dtype=bool)
    queue: deque[tuple[int, int]] = deque()
    for x, y in seeds:
        if 0 <= x < width and 0 <= y < height and mask[y, x] and not visited[y, x]:
            visited[y, x] = True
            queue.append((x, y))

    while queue:
        x, y = queue.popleft()
        if x > 0 and mask[y, x - 1] and not visited[y, x - 1]:
            visited[y, x - 1] = True
            queue.append((x - 1, y))
        if x + 1 < width and mask[y, x + 1] and not visited[y, x + 1]:
            visited[y, x + 1] = True
            queue.append((x + 1, y))
        if y > 0 and mask[y - 1, x] and not visited[y - 1, x]:
            visited[y - 1, x] = True
            queue.append((x, y - 1))
        if y + 1 < height and mask[y + 1, x] and not visited[y + 1, x]:
            visited[y + 1, x] = True
            queue.append((x, y + 1))
    return visited


def largest_component(mask: np.ndarray) -> np.ndarray:
    """Keep the largest eight-connected component."""
    height, width = mask.shape
    visited = np.zeros_like(mask, dtype=bool)
    largest_points: list[tuple[int, int]] = []

    for y in range(height):
        for x in range(width):
            if not mask[y, x] or visited[y, x]:
                continue
            queue: deque[tuple[int, int]] = deque([(x, y)])
            visited[y, x] = True
            points: list[tuple[int, int]] = []
            while queue:
                current_x, current_y = queue.popleft()
                points.append((current_x, current_y))
                for neighbor_y in range(max(0, current_y - 1), min(height, current_y + 2)):
                    for neighbor_x in range(max(0, current_x - 1), min(width, current_x + 2)):
                        if mask[neighbor_y, neighbor_x] and not visited[neighbor_y, neighbor_x]:
                            visited[neighbor_y, neighbor_x] = True
                            queue.append((neighbor_x, neighbor_y))
            if len(points) > len(largest_points):
                largest_points = points

    result = np.zeros_like(mask, dtype=bool)
    for x, y in largest_points:
        result[y, x] = True
    return result


def extract_character(source_path: Path, crop_box: tuple[int, int, int, int]) -> Image.Image:
    """Remove border-connected white background and keep the character."""
    image = Image.open(source_path).convert("RGB").crop(crop_box)
    rgb = np.asarray(image, dtype=np.uint8)
    near_white = (
        (rgb[:, :, 0] >= 232)
        & (rgb[:, :, 1] >= 232)
        & (rgb[:, :, 2] >= 232)
        & ((rgb.max(axis=2) - rgb.min(axis=2)) <= 22)
    )

    height, width = near_white.shape
    border_seeds: list[tuple[int, int]] = []
    for x in range(width):
        border_seeds.append((x, 0))
        border_seeds.append((x, height - 1))
    for y in range(height):
        border_seeds.append((0, y))
        border_seeds.append((width - 1, y))

    background = connected_region(near_white, border_seeds)
    foreground = largest_component(~background)

    alpha = np.where(foreground, 255, 0).astype(np.uint8)
    # Restore soft alpha only along the outer silhouette boundary.
    outside = ~foreground
    adjacent_outside = np.zeros_like(outside)
    adjacent_outside[1:, :] |= outside[:-1, :]
    adjacent_outside[:-1, :] |= outside[1:, :]
    adjacent_outside[:, 1:] |= outside[:, :-1]
    adjacent_outside[:, :-1] |= outside[:, 1:]
    boundary = foreground & adjacent_outside
    color_distance = np.sqrt(np.sum((255.0 - rgb.astype(np.float32)) ** 2, axis=2))
    soft_alpha = np.clip((color_distance - 3.0) / 48.0 * 255.0, 32.0, 255.0).astype(np.uint8)
    alpha[boundary] = soft_alpha[boundary]

    rgba = np.dstack((rgb, alpha))
    result = Image.fromarray(rgba, "RGBA")
    bbox = result.getbbox()
    if bbox is None:
        raise ValueError(f"未能从 {source_path} 提取角色主体")
    return result.crop(bbox)


def normalize_sprite(sprite: Image.Image, max_width: int = 176, max_height: int = 196) -> Image.Image:
    """Resize a character to the safe cell bounds."""
    scale = min(max_width / sprite.width, max_height / sprite.height)
    target_size = (
        max(1, round(sprite.width * scale)),
        max(1, round(sprite.height * scale)),
    )
    return sprite.resize(target_size, Image.Resampling.LANCZOS)


def render_frame(
    sprite: Image.Image,
    *,
    offset_x: int = 0,
    offset_y: int = 0,
    scale: float = 1.0,
    angle: float = 0.0,
    mirror: bool = False,
) -> Image.Image:
    """Render one pose into a transparent 192x208 cell."""
    transformed = ImageOps.mirror(sprite) if mirror else sprite.copy()
    if scale != 1.0:
        transformed = transformed.resize(
            (
                max(1, round(transformed.width * scale)),
                max(1, round(transformed.height * scale)),
            ),
            Image.Resampling.LANCZOS,
        )
    if angle:
        transformed = transformed.rotate(
            angle,
            resample=Image.Resampling.BICUBIC,
            expand=True,
        )

    frame = Image.new("RGBA", (CELL_WIDTH, CELL_HEIGHT), (0, 0, 0, 0))
    x = (CELL_WIDTH - transformed.width) // 2 + offset_x
    y = CELL_HEIGHT - transformed.height - 4 + offset_y
    frame.alpha_composite(transformed, (x, y))
    return frame


def build_standard_frames(sprites: dict[str, Image.Image]) -> dict[str, list[Image.Image]]:
    """Build the nine standard animation rows."""
    idle_specs = [
        (0, 0, 1.00, 0.0),
        (0, 1, 0.995, -0.4),
        (0, 0, 1.00, 0.3),
        (1, -1, 1.005, 0.5),
        (0, 0, 1.00, -0.2),
        (0, 1, 0.995, 0.0),
    ]
    gait_specs = [
        (-3, 1, 0.99, -1.5),
        (-1, 0, 1.00, -0.5),
        (2, -2, 1.01, 1.2),
        (4, 0, 1.00, 0.6),
        (3, 1, 0.99, -1.2),
        (1, 0, 1.00, -0.4),
        (-2, -2, 1.01, 1.4),
        (-4, 0, 1.00, 0.4),
    ]
    waving_specs = [
        (0, 1, 0.99, -1.5),
        (0, -1, 1.01, 1.8),
        (1, 0, 1.00, -1.0),
        (0, 1, 0.99, 0.0),
    ]
    jumping_specs = [
        (0, 0, 1.00, 0.0),
        (-1, -8, 1.00, -0.8),
        (0, -22, 0.98, 0.5),
        (1, -9, 1.00, 0.8),
        (0, 0, 1.00, 0.0),
    ]
    failed_specs = [
        (0, 2, 1.00, 0.0),
        (1, 2, 0.995, 0.3),
        (0, 3, 0.99, -0.3),
        (-1, 2, 0.995, 0.2),
        (0, 2, 1.00, 0.0),
        (1, 3, 0.99, -0.2),
        (0, 2, 0.995, 0.3),
        (-1, 2, 1.00, 0.0),
    ]
    waiting_specs = [
        (0, 1, 1.00, 0.0),
        (-1, 0, 1.00, -0.6),
        (0, -1, 1.005, 0.0),
        (1, 0, 1.00, 0.6),
        (0, 1, 0.995, 0.0),
        (0, 1, 1.00, 0.0),
    ]
    running_specs = [
        (0, 1, 1.00, 0.0),
        (-1, 0, 1.00, -0.8),
        (0, -1, 1.005, 0.2),
        (1, 0, 1.00, 0.8),
        (0, 1, 0.995, -0.2),
        (0, 1, 1.00, 0.0),
    ]
    review_specs = [
        (0, 1, 1.00, 0.0),
        (-1, 0, 1.00, -0.5),
        (-2, -1, 1.005, -0.8),
        (-1, 0, 1.00, -0.4),
        (0, 1, 0.995, 0.2),
        (0, 1, 1.00, 0.0),
    ]

    def render_specs(
        sprite_name: str,
        specs: list[tuple[int, int, float, float]],
        mirror: bool = False,
    ) -> list[Image.Image]:
        return [
            render_frame(
                sprites[sprite_name],
                offset_x=offset_x,
                offset_y=offset_y,
                scale=scale,
                angle=angle,
                mirror=mirror,
            )
            for offset_x, offset_y, scale, angle in specs
        ]

    return {
        "idle": render_specs("neutral", idle_specs),
        "running-right": render_specs("directional-run", gait_specs, mirror=True),
        "running-left": render_specs("directional-run", gait_specs),
        "waving": render_specs("waving", waving_specs),
        "jumping": render_specs("jumping", jumping_specs),
        "failed": render_specs("failed", failed_specs),
        "waiting": render_specs("waiting", waiting_specs),
        "running": render_specs("running", running_specs),
        "review": render_specs("review", review_specs),
    }


def build_look_frames(sprites: dict[str, Image.Image]) -> list[Image.Image]:
    """Build sixteen approximate clockwise look poses."""
    frames: list[Image.Image] = []
    for index in range(16):
        angle_radians = math.radians(index * 22.5)
        horizontal = math.sin(angle_radians)
        vertical = -math.cos(angle_radians)
        if horizontal >= 0.45:
            sprite_name = "review"
            mirror = True
        elif horizontal <= -0.45:
            sprite_name = "review"
            mirror = False
        else:
            sprite_name = "neutral"
            mirror = False

        frames.append(
            render_frame(
                sprites[sprite_name],
                offset_x=round(horizontal * 5),
                offset_y=round(vertical * 5),
                scale=1.0,
                angle=horizontal * 1.2,
                mirror=mirror,
            )
        )
    return frames


def save_animation_preview(frames: list[Image.Image], output_path: Path, durations: list[int]) -> None:
    """Save a GIF preview on a light backdrop."""
    preview_frames: list[Image.Image] = []
    for frame in frames:
        backdrop = Image.new("RGB", frame.size, (238, 235, 246))
        backdrop.paste(frame.convert("RGB"), mask=frame.getchannel("A"))
        preview_frames.append(backdrop)
    preview_frames[0].save(
        output_path,
        save_all=True,
        append_images=preview_frames[1:],
        duration=durations,
        loop=0,
        optimize=False,
    )


def validate_atlas(atlas: Image.Image, standard_frames: dict[str, list[Image.Image]]) -> dict:
    """Validate atlas dimensions and used/unused cells."""
    errors: list[str] = []
    expected_size = (CELL_WIDTH * ATLAS_COLUMNS, CELL_HEIGHT * ATLAS_ROWS)
    if atlas.size != expected_size:
        errors.append(f"Atlas size is {atlas.size}, expected {expected_size}")

    row_names = list(STATE_FRAME_COUNTS)
    row_results: list[dict] = []
    for row_index, row_name in enumerate(row_names):
        used_count = STATE_FRAME_COUNTS[row_name]
        used_nonempty = []
        unused_transparent = []
        for column_index in range(ATLAS_COLUMNS):
            cell = atlas.crop(
                (
                    column_index * CELL_WIDTH,
                    row_index * CELL_HEIGHT,
                    (column_index + 1) * CELL_WIDTH,
                    (row_index + 1) * CELL_HEIGHT,
                )
            )
            alpha_extent = cell.getchannel("A").getbbox()
            effective_used = column_index < used_count
            if effective_used:
                used_nonempty.append(alpha_extent is not None)
            else:
                unused_transparent.append(alpha_extent is None)
        if not all(used_nonempty):
            errors.append(f"{row_name} has an empty used cell")
        if not all(unused_transparent):
            errors.append(f"{row_name} has a nontransparent unused cell")
        row_results.append(
            {
                "state": row_name,
                "expected_frames": used_count,
                "actual_frames": len(standard_frames[row_name]),
                "used_cells_nonempty": all(used_nonempty),
                "unused_cells_transparent": all(unused_transparent),
            }
        )

    for row_index in (9, 10):
        for column_index in range(ATLAS_COLUMNS):
            cell = atlas.crop(
                (
                    column_index * CELL_WIDTH,
                    row_index * CELL_HEIGHT,
                    (column_index + 1) * CELL_WIDTH,
                    (row_index + 1) * CELL_HEIGHT,
                )
            )
            if cell.getchannel("A").getbbox() is None:
                errors.append(f"look row {row_index} column {column_index} is empty")

    return {
        "ok": not errors,
        "spriteVersionNumber": 2,
        "atlas_size": list(atlas.size),
        "cell_size": [CELL_WIDTH, CELL_HEIGHT],
        "errors": errors,
        "rows": row_results,
        "provenance": "local-deterministic-assembly-from-user-gifs",
        "direction_note": "16 个方向姿态为本地近似重组，不等同于独立 AI 方向绘制。",
    }


def main() -> None:
    # Windows 管道默认编码可能与工具端不同，统一 UTF-8 避免中文诊断乱码。
    for stream in (sys.stdout, sys.stderr):
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8")
    project_dir = Path(__file__).resolve().parent
    parser = argparse.ArgumentParser(description="本地组装小丝侑 Codex v2 宠物")
    parser.add_argument(
        "--source-dir",
        type=Path,
        default=project_dir / "references",
        help="GIF 素材目录（默认：脚本目录下的 references）",
    )
    parser.add_argument(
        "--output-dir",
        type=Path,
        default=project_dir / "decoded",
        help="生成结果目录（默认：脚本目录下的 decoded）",
    )
    parser.add_argument("--motion-dir", type=Path, default=project_dir / "references" / "motion-v2")
    parser.add_argument("--motion-profile", type=Path, default=project_dir / "motion_profile.json")
    parser.add_argument("--motion-qa-dir", type=Path, default=project_dir / "work" / "gaze-fit")
    parser.add_argument("--pet-tools-dir", type=Path, help="官方宠物质量工具目录；默认查找已安装插件")
    parser.add_argument("--ffmpeg", type=Path, help="可选：用于输出 MP4 的现有 FFmpeg 程序")
    parser.add_argument("--stage-only", action="store_true", help="生成候选包与预览，暂不切换正式产物")
    parser.add_argument("--legacy-gifs", action="store_true", help="显式使用旧 GIF 组装方式")
    args = parser.parse_args()

    if not args.legacy_gifs:
        try:
            summary = build_motion_package(
                project_dir, args.motion_dir, args.output_dir, args.motion_profile,
                args.motion_qa_dir, args.pet_tools_dir, save_animation_preview,
                stage_only=args.stage_only, ffmpeg_path=args.ffmpeg,
            )
        except (ValueError, RuntimeError) as error:
            parser.exit(1, f"构建未发布：{error}\n")
        print(json.dumps(summary, ensure_ascii=False, indent=2))
        return
    if args.stage_only:
        parser.error("--stage-only 仅用于新版连续动作构建")

    source_dir = args.source_dir.resolve()
    output_dir = args.output_dir.resolve()
    final_dir = output_dir / "final"
    preview_dir = output_dir / "qa" / "previews"
    frame_dir = output_dir / "frames"
    package_dir = output_dir / "package" / "xiaosiyou"
    for directory in (final_dir, preview_dir, frame_dir, package_dir):
        directory.mkdir(parents=True, exist_ok=True)

    extracted: dict[str, Image.Image] = {}
    for source_name, filename in SOURCE_FILES.items():
        source_path = source_dir / filename
        if not source_path.exists():
            source_path = source_dir / SOURCE_FALLBACK_FILES[source_name]
        if not source_path.exists():
            raise FileNotFoundError(
                f"未找到 {filename} 或备用文件 {SOURCE_FALLBACK_FILES[source_name]}"
            )
        character = extract_character(source_path, SOURCE_CROPS[source_name])
        if source_name == "failed":
            max_width, max_height = 184, 184
        elif source_name == "jumping":
            max_width, max_height = 164, 184
        else:
            max_width, max_height = 176, 196
        extracted[source_name] = normalize_sprite(character, max_width, max_height)
        extracted[source_name].save(frame_dir / f"source-{source_name}.png")

    standard_frames = build_standard_frames(extracted)
    look_frames = build_look_frames(extracted)

    atlas = Image.new(
        "RGBA",
        (CELL_WIDTH * ATLAS_COLUMNS, CELL_HEIGHT * ATLAS_ROWS),
        (0, 0, 0, 0),
    )
    for row_index, state_name in enumerate(STATE_FRAME_COUNTS):
        state_dir = frame_dir / state_name
        state_dir.mkdir(parents=True, exist_ok=True)
        for column_index, frame in enumerate(standard_frames[state_name]):
            frame.save(state_dir / f"{column_index:02d}.png")
            atlas.alpha_composite(
                frame,
                (column_index * CELL_WIDTH, row_index * CELL_HEIGHT),
            )

    # v2 的中性参考使用 idle 第 0 帧；第 6、7 列必须保持透明。
    for look_index, frame in enumerate(look_frames):
        row_index = 9 + look_index // ATLAS_COLUMNS
        column_index = look_index % ATLAS_COLUMNS
        direction_dir = frame_dir / f"look-row-{row_index}"
        direction_dir.mkdir(parents=True, exist_ok=True)
        frame.save(direction_dir / f"{column_index:02d}.png")
        atlas.alpha_composite(
            frame,
            (column_index * CELL_WIDTH, row_index * CELL_HEIGHT),
        )

    # Clear hidden RGB under fully transparent pixels for strict v2 validation.
    atlas_pixels = np.array(atlas, dtype=np.uint8, copy=True)
    atlas_pixels[atlas_pixels[:, :, 3] == 0, :3] = 0
    atlas = Image.fromarray(atlas_pixels, "RGBA")
    atlas_png = final_dir / "spritesheet-extended.png"
    atlas_webp = final_dir / "spritesheet-extended.webp"
    atlas.save(atlas_png)
    atlas.save(atlas_webp, format="WEBP", lossless=True, quality=100, method=6, exact=True)

    validation = validate_atlas(atlas, standard_frames)
    validation_path = final_dir / "validation-local.json"
    validation_path.write_text(
        json.dumps(validation, ensure_ascii=False, indent=2),
        encoding="utf-8",
    )
    if not validation["ok"]:
        raise RuntimeError(json.dumps(validation["errors"], ensure_ascii=False))

    preview_durations = {
        "idle": [280, 110, 110, 140, 140, 320],
        "running-right": [120] * 7 + [220],
        "running-left": [120] * 7 + [220],
        "waving": [140, 140, 140, 280],
        "jumping": [140, 140, 140, 140, 280],
        "failed": [140] * 7 + [240],
        "waiting": [150] * 5 + [260],
        "running": [120] * 5 + [220],
        "review": [150] * 5 + [280],
    }
    for state_name, frames in standard_frames.items():
        save_animation_preview(
            frames,
            preview_dir / f"{state_name}.gif",
            preview_durations[state_name],
        )
    save_animation_preview(
        look_frames,
        preview_dir / "look-directions.gif",
        [140] * len(look_frames),
    )

    package_sheet = package_dir / "spritesheet.webp"
    atlas.save(package_sheet, format="WEBP", lossless=True, quality=100, method=6, exact=True)
    pet_json = {
        "id": "xiaosiyou",
        "displayName": "小丝侑",
        "description": "粉发棕眸、穿米棕水手服的手绘Q版少女宠物（本地组装版）。",
        "spriteVersionNumber": 2,
        "spritesheetPath": "spritesheet.webp",
        "provenance": "local-deterministic-assembly-from-user-gifs",
    }
    (package_dir / "pet.json").write_text(
        json.dumps(pet_json, ensure_ascii=False, indent=2),
        encoding="utf-8",
    )

    summary = {
        "ok": True,
        "output_dir": str(output_dir),
        "atlas_png": str(atlas_png),
        "atlas_webp": str(atlas_webp),
        "validation": str(validation_path),
        "package_dir": str(package_dir),
        "preview_dir": str(preview_dir),
    }
    (output_dir / "qa" / "run-summary-local.json").write_text(
        json.dumps(summary, ensure_ascii=False, indent=2),
        encoding="utf-8",
    )
    print(json.dumps(summary, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()




