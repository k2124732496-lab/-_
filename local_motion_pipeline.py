"""文件职责：校验连续动作输入，构建候选图集与预览，验证通过后备份并发布本地包。"""
from __future__ import annotations

import hashlib
import json
import math
import os
import shutil
import subprocess
import sys
import zipfile
from datetime import datetime, timezone
from pathlib import Path
from typing import Callable

import numpy as np
from PIL import Image, ImageDraw

from sprite_strip import clear_transparent_rgb, load_animation_rows
from tools.validate_atlas import CELL_HEIGHT, CELL_WIDTH, COLUMNS, ROW_BY_INDEX

ROW_COUNTS = {
    (f"look-row-{index}" if index >= 9 else state): count
    for index, (state, count) in ROW_BY_INDEX.items()
}
PREVIEW_LABEL_HEIGHT = 24
PREVIEW_BACKGROUND = (238, 235, 246)
MAX_ENCODED_BYTES = 20 * 1024 * 1024
REQUIRED_TOOLS = (
    "validate_atlas.py", "inspect_frames.py", "despill_chroma_edges.py",
    "measure_direction_continuity.py", "make_contact_sheet.py",
    "make_direction_qa_sheet.py", "validate_pet_quality.py",
)
PreviewRenderer = Callable[[list[Image.Image], Path, list[int]], None]


def read_json(path: Path):
    return json.loads(path.read_text(encoding="utf-8"))


def write_json(path: Path, value) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(value, ensure_ascii=False, indent=2, allow_nan=False) + "\n", encoding="utf-8")


def file_sha256(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def pixel_sha256(image: Image.Image) -> str:
    return hashlib.sha256(image.convert("RGBA").tobytes()).hexdigest()


def find_pet_tools(override: Path | None) -> Path:
    if override is not None:
        candidates = [override.resolve()]
    else:
        codex_directory = Path(os.environ.get("CODEX_HOME", Path.home() / ".codex"))
        candidates = sorted(
            (codex_directory / "plugins" / "cache" / "openai-curated-remote" / "work-pets").glob(
                "*/skills/create-pet/scripts"
            ), reverse=True,
        )
    for directory in candidates:
        if all((directory / name).is_file() for name in REQUIRED_TOOLS):
            return directory
    raise ValueError("未找到完整的官方宠物质量工具，请通过 --pet-tools-dir 指定已安装工具目录")


def run_pet_tool(directory: Path, name: str, *arguments) -> None:
    result = subprocess.run(
        [sys.executable, "-B", str(directory / name), *(str(argument) for argument in arguments)],
        capture_output=True, text=True, encoding="utf-8", env={**os.environ, "PYTHONUTF8": "1"},
    )
    if result.returncode:
        # 失败报告仍由官方工具保存在候选目录，正式 decoded 不受影响。
        raise RuntimeError(f"{name} 验证失败：\n{result.stdout or result.stderr}")


def validate_profile(profile: dict, source_dir: Path) -> None:
    animations = profile["animations"]
    if list(animations) != list(ROW_COUNTS):
        raise ValueError("动作名称或行顺序不符合现有 v2 图集规范")
    registration = profile["registration"]
    for name in ("head_width", "ground_baseline", "safe_margin"):
        value = registration[name]
        if isinstance(value, bool) or not isinstance(value, (int, float)) or not math.isfinite(value) or value <= 0:
            raise ValueError(f"注册参数 {name} 必须是有限正数")
    if not isinstance(registration["ground_baseline"], int) or not isinstance(registration["safe_margin"], int):
        raise ValueError("基线与安全边距必须使用整数像素")
    if not registration["safe_margin"] < registration["ground_baseline"] <= CELL_HEIGHT - registration["safe_margin"]:
        raise ValueError("落地基线超出安全单元格范围")
    loaded_states = set()
    for state, count in ROW_COUNTS.items():
        settings = animations[state]
        if settings["frames"] != count:
            raise ValueError(f"{state} 必须包含 {count} 帧")
        durations = settings["durations_ms"]
        if len(durations) != count or any(type(value) is not int or value <= 0 for value in durations):
            raise ValueError(f"{state} 的预览时长必须逐帧提供正整数")
        if sorted(settings.get("order", range(count))) != list(range(count)):
            raise ValueError(f"{state} 的帧顺序必须完整且没有重复")
        if "mirror_from" in settings:
            mirror_state = settings["mirror_from"]
            if mirror_state not in loaded_states or ROW_COUNTS[mirror_state] != count:
                raise ValueError(f"{state} 的镜像来源或帧数不兼容")
        else:
            source_path = (source_dir / settings["source"]).resolve()
            if not source_path.is_relative_to(source_dir) or not source_path.is_file():
                raise ValueError(f"{state} 的源文件不存在或超出素材目录")
            layout_rows = settings.get("layout_rows", 1)
            if type(layout_rows) is not int or layout_rows < 1 or count % layout_rows:
                raise ValueError(f"{state} 的素材行数不兼容")
        loaded_states.add(state)


def check_qa_reference(rows: dict, registration: list, qa_dir: Path) -> dict:
    if read_json(qa_dir / "registration.json") != registration:
        raise ValueError("动作源帧与今天的 registration.json 不一致，拒绝使用过期登记信息")
    reference_path = qa_dir / "standard-sheet.png"
    with Image.open(reference_path) as opened:
        reference = opened.convert("RGB")
    row_height = CELL_HEIGHT + PREVIEW_LABEL_HEIGHT
    if reference.size != (COLUMNS * CELL_WIDTH, len(ROW_COUNTS) * row_height):
        raise ValueError("今天的 standard-sheet.png 不是预期的带标签动作预览")
    for row, (state, count) in enumerate(ROW_COUNTS.items()):
        for column in range(COLUMNS):
            rendered = Image.new("RGBA", (CELL_WIDTH, CELL_HEIGHT), (*PREVIEW_BACKGROUND, 255))
            if column < count:
                rendered.alpha_composite(rows[state][column])
            crop = reference.crop((column * CELL_WIDTH, row * row_height + PREVIEW_LABEL_HEIGHT,
                                   (column + 1) * CELL_WIDTH, (row + 1) * row_height))
            if not np.array_equal(np.asarray(crop), np.asarray(rendered.convert("RGB"))):
                raise ValueError(f"{state} 第 {column} 列与今天的预览像素不一致")
    return {"ok": True, "reference_kind": "labeled-opaque-contact-sheet",
            "reference_size": list(reference.size), "registration_matches": True,
            "frame_pixels_match": True, "required_frames": sum(ROW_COUNTS.values()),
            "unused_cells": COLUMNS * len(ROW_COUNTS) - sum(ROW_COUNTS.values())}


def compose_motion_atlas(rows: dict) -> Image.Image:
    atlas = Image.new("RGBA", (COLUMNS * CELL_WIDTH, len(ROW_COUNTS) * CELL_HEIGHT))
    for row, (state, count) in enumerate(ROW_COUNTS.items()):
        if len(rows[state]) != count:
            raise ValueError(f"{state} 的实际动作帧数不兼容")
        for column, frame in enumerate(rows[state]):
            atlas.alpha_composite(frame, (column * CELL_WIDTH, row * CELL_HEIGHT))
    # 不额外填充 idle 第 6 列，中性姿势直接取第 0 帧。
    return clear_transparent_rgb(atlas)


def extract_encoded_rows(atlas: Image.Image) -> dict:
    return {
        state: [atlas.crop((column * CELL_WIDTH, row * CELL_HEIGHT,
                            (column + 1) * CELL_WIDTH, (row + 1) * CELL_HEIGHT))
                for column in range(count)]
        for row, (state, count) in enumerate(ROW_COUNTS.items())
    }


def render_previews(rows: dict, profile: dict, qa_dir: Path, renderer: PreviewRenderer,
                    ffmpeg_path: Path | None) -> dict:
    preview_dir = qa_dir / "previews"
    preview_dir.mkdir(parents=True, exist_ok=True)
    all_frames, all_durations, entries = [], [], []
    for state in ROW_COUNTS:
        durations = profile["animations"][state]["durations_ms"]
        renderer(rows[state], preview_dir / f"{state}.gif", durations)
        entries.append({"state": state, "frames": len(rows[state]), "durations_ms": durations})
        for frame, duration in zip(rows[state], durations):
            labeled = Image.new("RGBA", (CELL_WIDTH, CELL_HEIGHT + PREVIEW_LABEL_HEIGHT))
            labeled.alpha_composite(frame, (0, PREVIEW_LABEL_HEIGHT))
            ImageDraw.Draw(labeled).text((4, 4), state, fill=(35, 35, 35, 255))
            all_frames.append(labeled)
            all_durations.append(duration)
    looks = rows["look-row-9"] + rows["look-row-10"]
    renderer(looks, preview_dir / "look-directions.gif", [140] * len(looks))
    renderer(all_frames, preview_dir / "all-states.gif", all_durations)
    renderer([rows["idle"][0], *rows["jumping"], rows["idle"][0]],
             preview_dir / "idle-jump-idle.gif", [600, *profile["animations"]["jumping"]["durations_ms"], 600])
    # 原始单元格大小的四帧证据，便于无法播放 GIF 的客户端检查起跳和落地。
    stills = [("idle", rows["idle"][0]), ("jump-start", rows["jumping"][0]),
              ("jump-peak", rows["jumping"][2]), ("landing", rows["jumping"][-1])]
    strip = Image.new("RGBA", (4 * CELL_WIDTH, CELL_HEIGHT + PREVIEW_LABEL_HEIGHT), (*PREVIEW_BACKGROUND, 255))
    for index, (label, frame) in enumerate(stills):
        strip.alpha_composite(frame, (index * CELL_WIDTH, PREVIEW_LABEL_HEIGHT))
        ImageDraw.Draw(strip).text((index * CELL_WIDTH + 4, 4), label, fill=(35, 35, 35, 255))
    strip.save(qa_dir / "motion-stills.png")
    executable = str(ffmpeg_path.resolve()) if ffmpeg_path else shutil.which("ffmpeg")
    mp4_generated = False
    if executable:
        subprocess.run([executable, "-y", "-v", "error", "-i", str(preview_dir / "all-states.gif"),
                        "-c:v", "libx264", "-pix_fmt", "yuv420p", "-movflags", "+faststart",
                        str(preview_dir / "all-states.mp4")], check=True, capture_output=True)
        mp4_generated = True
    return {"ok": True, "rows": entries, "mp4_generated": mp4_generated,
            "mp4_note": "已生成" if mp4_generated else "本机未找到 FFmpeg；已生成完整 GIF 和静态预览",
            "timing_note": "durations_ms 仅控制预览；未修改宿主应用播放逻辑"}


def verify_visual_review(qa_dir: Path, atlas: Image.Image, *, source_only: bool = False) -> dict:
    semantics = read_json(qa_dir / "direction-semantics.json")
    hash_field = "source_pixel_sha256" if source_only else "pixel_sha256"
    if semantics.get(hash_field) != pixel_sha256(atlas):
        raise ValueError("方向人工审查对应的像素与当前图集不一致，必须重新审查")
    if semantics.get("ok") is not True:
        raise ValueError("方向人工审查未通过，保留旧产物；请查看 direction-semantics.json")
    blind_review = read_json(qa_dir / "blind-validation.json")
    if blind_review.get("ok") is not True:
        raise ValueError("方向独立盲审未通过")
    if blind_review.get("answer_key_sha256") != file_sha256(qa_dir / "blind-answer-key.json"):
        raise ValueError("方向盲审答案键已改变，必须重新验证")
    if blind_review.get("verdicts_sha256") != file_sha256(qa_dir / "blind-combined.json"):
        raise ValueError("方向盲审结果已改变，必须重新验证")
    with Image.open(qa_dir / "candidate-atlas.png") as opened:
        if pixel_sha256(opened) != semantics.get("source_pixel_sha256"):
            raise ValueError("方向盲审的候选图集已过期")
    # 盲审检查最终编码文件，避免只看清理前的图而漏掉编码或色边处理后的变化。
    blind_atlas = qa_dir / "blind-atlas.webp"
    with Image.open(blind_atlas) as opened:
        if pixel_sha256(opened) != semantics.get("pixel_sha256"):
            raise ValueError("方向盲审的最终图集已过期")
    if read_json(qa_dir / "blind-answer-key.json").get("atlas_sha256") != file_sha256(blind_atlas):
        raise ValueError("方向盲审答案键对应的候选图集已过期")
    return semantics


def rewrite_output_paths(directory: Path, previous: Path, current: Path) -> None:
    def replace(value):
        if isinstance(value, str) and (value == str(previous) or value.startswith(str(previous) + os.sep)):
            return str(current) + value[len(str(previous)):]
        if isinstance(value, list):
            return [replace(item) for item in value]
        if isinstance(value, dict):
            return {key: replace(item) for key, item in value.items()}
        return value
    for path in directory.rglob("*.json"):
        write_json(path, replace(read_json(path)))


def promote_candidate(candidate: Path, output_dir: Path, backup_root: Path) -> Path | None:
    candidate, output_dir, backup_root = candidate.resolve(), output_dir.resolve(), backup_root.resolve()
    if candidate.parent != output_dir.parent or candidate.name != output_dir.name + ".candidate":
        raise ValueError("候选目录必须是正式目录旁的专用 .candidate 目录")
    if candidate.is_relative_to(output_dir) or backup_root.is_relative_to(output_dir):
        raise ValueError("候选目录和备份目录不能位于待替换的正式产物内部")
    backup = None
    if output_dir.exists():
        backup_root.mkdir(parents=True, exist_ok=True)
        stamp = datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%S%fZ")
        backup = backup_root / f"before-motion-publish-{stamp}"
        output_dir.rename(backup)
    try:
        candidate.rename(output_dir)
    except OSError:
        if backup is not None:
            backup.rename(output_dir)
        raise
    return backup


def build_motion_package(project_dir: Path, source_dir: Path, output_dir: Path,
                         profile_path: Path, qa_reference_dir: Path, pet_tools_dir: Path | None,
                         preview_renderer: PreviewRenderer, *, stage_only: bool = False,
                         ffmpeg_path: Path | None = None) -> dict:
    project_dir, source_dir, output_dir = project_dir.resolve(), source_dir.resolve(), output_dir.resolve()
    profile_path, qa_reference_dir = profile_path.resolve(), qa_reference_dir.resolve()
    protected_inputs = (project_dir, source_dir, qa_reference_dir, profile_path)
    if any(path == output_dir or path.is_relative_to(output_dir) for path in protected_inputs):
        raise ValueError("正式产物目录不能覆盖项目根目录或构建输入")
    if output_dir.is_relative_to(source_dir) or output_dir.is_relative_to(qa_reference_dir):
        raise ValueError("正式产物目录不能放入动作素材或输入 QA 目录")
    if (project_dir / "backups").is_relative_to(output_dir):
        raise ValueError("正式产物目录不能覆盖备份目录")
    candidate = output_dir.with_name(output_dir.name + ".candidate")
    if candidate.exists():
        raise ValueError(f"候选目录已存在，请先检查上一轮结果并另选 --output-dir：{candidate}")
    tool_dir = find_pet_tools(pet_tools_dir)
    profile = read_json(profile_path)
    validate_profile(profile, source_dir)
    rows, registration = load_animation_rows(source_dir, profile)
    compatibility = check_qa_reference(rows, registration, qa_reference_dir)
    atlas = compose_motion_atlas(rows)
    if not stage_only:
        verify_visual_review(qa_reference_dir, atlas, source_only=True)

    final_dir, qa_dir = candidate / "final", candidate / "qa"
    frame_dir, package_dir = candidate / "frames", candidate / "package" / "xiaosiyou"
    for directory in (final_dir, qa_dir, frame_dir, package_dir):
        directory.mkdir(parents=True, exist_ok=True)
    # decoded 根目录的原始素材不是新版输出，保留这些文件以免丢失已有输入。
    if output_dir.is_dir():
        for path in output_dir.iterdir():
            if path.is_file():
                shutil.copy2(path, candidate / path.name)
    request = read_json(project_dir / "pet_request.json")
    chroma = request["chroma_key"]
    atlas_png, atlas_webp = final_dir / "spritesheet-extended.png", final_dir / "spritesheet-extended.webp"
    atlas.save(atlas_png)
    run_pet_tool(tool_dir, "despill_chroma_edges.py", atlas_png, "--output", atlas_png,
                 "--webp-output", atlas_webp, "--json-out", qa_dir / "chroma-cleanup.json",
                 "--chroma-key", chroma["hex"])
    with Image.open(atlas_webp) as opened:
        encoded_atlas = opened.convert("RGBA")
    if not stage_only:
        semantics = verify_visual_review(qa_reference_dir, encoded_atlas)
        write_json(qa_dir / "direction-semantics.json", semantics)
        for path in qa_reference_dir.glob("blind-*.json"):
            shutil.copy2(path, qa_dir / path.name)
        shutil.copy2(qa_reference_dir / "blind-atlas.webp", qa_dir / "blind-atlas.webp")
    encoded_rows = extract_encoded_rows(encoded_atlas)
    for state, frames in encoded_rows.items():
        state_dir = frame_dir / state
        state_dir.mkdir()
        for index, frame in enumerate(frames):
            frame.save(state_dir / f"{index:02d}.png")
    write_json(frame_dir / "frames-manifest.json", {"ok": True, "chroma_key": chroma,
               "rows": [{"state": state, "method": "components", "frames": count}
                        for state, count in ROW_COUNTS.items()]})
    write_json(qa_dir / "registration.json", registration)
    compatibility["sha256"] = {"profile": file_sha256(profile_path),
                               "qa_reference": file_sha256(qa_reference_dir / "standard-sheet.png"),
                               "registration": file_sha256(qa_reference_dir / "registration.json")}
    compatibility["sources"] = {settings["source"]: file_sha256(source_dir / settings["source"])
                                for settings in profile["animations"].values() if "source" in settings}
    write_json(qa_dir / "input-compatibility.json", compatibility)
    run_pet_tool(tool_dir, "inspect_frames.py", "--frames-root", frame_dir,
                 "--json-out", qa_dir / "review-local.json", "--require-components")
    run_pet_tool(tool_dir, "measure_direction_continuity.py", atlas_webp,
                 "--json-out", qa_dir / "look-continuity.json")
    run_pet_tool(tool_dir, "make_contact_sheet.py", atlas_webp,
                 "--output", qa_dir / "contact-sheet-extended.png", "--scale", "1")
    run_pet_tool(tool_dir, "make_direction_qa_sheet.py", atlas_webp,
                 "--output", qa_dir / "look-directions.png")
    previews = render_previews(encoded_rows, profile, qa_dir, preview_renderer, ffmpeg_path)
    previews["atlas_sha256"] = file_sha256(atlas_webp)
    write_json(qa_dir / "preview-manifest.json", previews)
    shutil.copy2(atlas_webp, package_dir / "spritesheet.webp")
    existing_metadata = output_dir / "package" / "xiaosiyou" / "pet.json"
    pet = read_json(existing_metadata) if existing_metadata.is_file() else {
        "id": request["pet_id"], "displayName": request["display_name"], "description": request["description"]}
    pet.update({"spriteVersionNumber": 2, "spritesheetPath": "spritesheet.webp",
                "provenance": "local-assembly-from-generated-motion-strips"})
    write_json(package_dir / "pet.json", pet)
    for artifact, report_name in ((atlas_png, "validation-atlas-png.json"),
                                  (atlas_webp, "validation-atlas-webp.json"),
                                  (package_dir / "spritesheet.webp", "validation-package.json")):
        if not 0 < artifact.stat().st_size <= MAX_ENCODED_BYTES:
            raise ValueError(f"{artifact.name} 超出编码文件大小限制")
        run_pet_tool(tool_dir, "validate_atlas.py", artifact, "--require-v2", "--chroma-key", chroma["hex"],
                     "--json-out", final_dir / report_name)
    if not stage_only:
        run_pet_tool(tool_dir, "validate_pet_quality.py", atlas_webp,
                     "--atlas-validation", final_dir / "validation-atlas-webp.json",
                     "--chroma-report", qa_dir / "chroma-cleanup.json",
                     "--frame-review", qa_dir / "review-local.json",
                     "--direction-semantics", qa_dir / "direction-semantics.json",
                     "--continuity", qa_dir / "look-continuity.json",
                     "--json-out", final_dir / "validation-local.json")
    archive_name = "xiaosiyou.candidate.zip" if stage_only else "xiaosiyou.zip"
    archive_path = candidate / "package" / archive_name
    with zipfile.ZipFile(archive_path, "w", compression=zipfile.ZIP_DEFLATED) as archive:
        for path in sorted(package_dir.iterdir()):
            archive.write(path, f"xiaosiyou/{path.name}")
    with zipfile.ZipFile(archive_path) as archive:
        if archive.testzip() or archive.read("xiaosiyou/spritesheet.webp") != atlas_webp.read_bytes():
            raise ValueError("打包后的图集字节与通过验证的文件不一致")
    summary = {"ok": not stage_only, "stage_only": stage_only, "output_dir": str(candidate),
               "atlas_png": str(atlas_png), "atlas_webp": str(atlas_webp),
               "validation": None if stage_only else str(final_dir / "validation-local.json"), "package_dir": str(package_dir),
               "archive": str(archive_path), "preview_dir": str(qa_dir / "previews"),
               "atlas_sha256": file_sha256(atlas_webp), "pixel_sha256": pixel_sha256(encoded_atlas),
               "mp4_generated": previews["mp4_generated"], "official_tools": str(tool_dir),
               "software": {"python": sys.version.split()[0], "numpy": np.__version__, "pillow": Image.__version__},
               "code_sha256": {name: file_sha256(project_dir / name) for name in
                               ("local_pet_assembler.py", "local_motion_pipeline.py", "sprite_strip.py")}}
    write_json(qa_dir / "run-summary-local.json", summary)
    if stage_only:
        return summary
    rewrite_output_paths(candidate, candidate, output_dir)
    backup = promote_candidate(candidate, output_dir, project_dir / "backups")
    published = read_json(output_dir / "qa" / "run-summary-local.json")
    published["backup_dir"] = str(backup) if backup is not None else None
    published["published_at_utc"] = datetime.now(timezone.utc).isoformat()
    write_json(output_dir / "qa" / "run-summary-local.json", published)
    return published
