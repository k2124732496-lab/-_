"""将四套衣服的逐姿绘制稿注册到桌宠坐标系并组装运行时图集。"""

import argparse
import json
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

from gesture_identity import cell
from companion_frames import jump_frames
from standing_frames import standing_frames
from walk_frames import build_walk, prepare


ROOT = Path(__file__).resolve().parent
CELL_WIDTH, CELL_HEIGHT = 192, 208
OUTFITS = {"original": "原装", "white": "白花礼裙", "navy": "学院装", "star": "星夜斗篷"}


def save_preview(output_dir, config, sheets, idle_frames, walks):
    font = ImageFont.truetype("msyh.ttc", 15)
    images, durations = [], []

    def add(label, frames, duration, offsets=(0, 0, 0, 0)):
        board = Image.new("RGB", (720, 205), "#faf7f2")
        draw = ImageDraw.Draw(board)
        draw.text((14, 4), label, font=font, fill="#523e49")
        for column, (outfit, frame, offset) in enumerate(zip(OUTFITS, frames, offsets)):
            sprite = frame.resize((128, 139), Image.Resampling.LANCZOS)
            board.paste(sprite, (180*column+22+round(offset*128/192), 28), sprite)
            draw.text((180*column+90, 178), OUTFITS[outfit], anchor="mt", font=font, fill="#523e49")
        images.append(board)
        durations.append(duration)

    for name in sorted(config, key=lambda name: name != "挥手告别"):
        entry = config[name]
        first = len(images)
        if name in ("慢走", "小跑"):
            paths = []
            for outfit in OUTFITS:
                root = walks[outfit + ("-run" if name == "小跑" else "")]
                lead, cycle, tail = (root[key] for key in ("lead", "cycle", "tail"))
                paths.append(lead[:-1] + [lead[-1]+position for position in cycle[:-1]] +
                             [lead[-1]+cycle[-1]+position for position in tail])
            # 每栏居中展示整段位移，防止跑出预览区域。
            paths = [[x - path[-1]/2 for x in path] for path in paths]
            add("待机", idle_frames, 450, [path[0] for path in paths])
            for pose, offsets in zip(entry["frames"]+[None], zip(*paths)):
                frames = idle_frames if pose is None else [cell(sheet, entry["start"]+pose) for sheet in sheets]
                add(name, frames, 600 if pose is None else entry["delays"][pose], offsets)
            images[first].save(output_dir/f"{name}预览.gif", save_all=True, append_images=images[first+1:],
                               duration=durations[first:], loop=0, disposal=2)
            continue
        add("待机", idle_frames, 450)
        for pose, delay in zip(entry["frames"], entry["delays"]):
            add(name, [cell(sheet, entry["start"]+pose) for sheet in sheets], delay)
        if name in ("鞠躬","专属道具"):
            images[first].save(output_dir/f"{name}预览.gif", save_all=True, append_images=images[first+1:],
                               duration=durations[first:], loop=0, disposal=2)
    images[0].save(output_dir/"动作预览.gif", save_all=True, append_images=images[1:],
                   duration=durations, loop=0, disposal=2)


def save_clips(output_dir, outfit, config, atlas):
    """每个动作单独编码，菜单缩略图集中存放，打开菜单不必解码所有动作。"""
    folder = output_dir / "motion"
    folder.mkdir(exist_ok=True)
    previews = Image.new("RGBA", (8*CELL_WIDTH, ((len(config)+7)//8)*CELL_HEIGHT))
    for slot, (name, entry) in enumerate(config.items()):
        count = len(entry["frames"])
        moving = name in ("慢走", "小跑")
        cells = count + 4 if moving else count
        clip = Image.new("RGBA", (8*CELL_WIDTH, ((cells+7)//8)*CELL_HEIGHT))
        for i in range(count):
            frame = cell(atlas, entry["start"]+i)
            clip.paste(frame, (i%8*CELL_WIDTH, i//8*CELL_HEIGHT))
        if moving:
            # 左向动作只另存四张正面转身姿势，侧向步态由播放器镜像。
            for i, amount in enumerate((.5, 1, .85, .28), count):
                pose = prepare(cell(clip, 0), name == "小跑", amount, -1)
                clip.paste(pose, (i%8*CELL_WIDTH, i//8*CELL_HEIGHT))
        clip.save(folder / f"{outfit}-{entry['start']}.png")
        preview = cell(clip, 8 if name in ("慢走", "小跑") else count//2)
        previews.paste(preview, (slot%8*CELL_WIDTH, slot//8*CELL_HEIGHT))
    previews.save(folder / f"{outfit}-preview.png")


def main(output_dir):
    output_dir.mkdir(parents=True, exist_ok=True)
    config = json.loads((ROOT / "gesture-motion.json").read_text(encoding="utf-8"))
    sheets, idle_frames, walks = [], [], {}
    for outfit in OUTFITS:
        base_path = ROOT/f"{outfit}.png"
        with Image.open(base_path) as sheet:
            base = sheet.convert("RGBA")
            idle = cell(base, 0)
            blink = cell(base, 3 if outfit == "original" else 1)
        with Image.open(ROOT/f"{outfit}-actions.png") as sheet:
            expressions = sheet.convert("RGBA")
        turning = cell(base, 8 if outfit == "original" else 2)
        walk, walks[outfit] = build_walk(cell(expressions, 1), idle, turning, outfit)
        run, walks[outfit+"-run"] = build_walk(cell(expressions, 1), idle, turning, outfit, True)
        total = sum(len(entry["frames"]) for entry in config.values())
        atlas = Image.new("RGBA", (8*CELL_WIDTH, ((total+7)//8)*CELL_HEIGHT))
        slot = 0
        for name, entry in config.items():
            count = len(entry["frames"])
            if name in ("慢走", "小跑"):
                frames = walk if name == "慢走" else run
            elif name in ("起跳","落地"):
                frames = jump_frames(base, idle, outfit, name)
            else:
                frames = standing_frames(idle, blink, outfit, name, count)
            if entry["start"] != slot or entry["frames"] != list(range(len(frames))) or len(entry["delays"]) != count:
                raise ValueError(f"{name} 的起始位置、动作帧与播放顺序不符")
            for frame in frames:
                atlas.paste(frame, (slot%8*CELL_WIDTH, slot//8*CELL_HEIGHT))
                slot += 1
        save_clips(output_dir, outfit, config, atlas)
        sheets.append(atlas)
        idle_frames.append(idle)
        print(outfit, total)
    (output_dir/"walk-motion.json").write_text(json.dumps(walks, indent=2)+"\n", encoding="utf-8")
    save_preview(output_dir, config, sheets, idle_frames, walks)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output-dir", type=Path, default=ROOT, help="动作图集输出目录")
    main(parser.parse_args().output_dir)
