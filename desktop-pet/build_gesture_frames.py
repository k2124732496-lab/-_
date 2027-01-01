"""将四套衣服的逐姿绘制稿注册到桌宠坐标系并组装运行时图集。"""

import argparse
import json
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

from gesture_identity import cell
from companion_frames import jump_frames
from ledge_frames import (CLIMB_CYCLE_PX, CLIMB_STEP_PX, LEDGE_ACTIONS,
                          climb_cycle_progress, ledge_frames)
from standing_frames import ease, standing_frames
from touch_frames import TOUCH_ACTIONS, touch_frames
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
    save_stage_previews(output_dir, config, sheets, idle_frames, font)
    save_climb_preview(output_dir, config, sheets, font)
    save_vault_preview(output_dir, config, sheets, idle_frames, walks, font)


def save_stage_previews(output_dir, config, sheets, idle_frames, font):
    """输出四套服装互动并排动态预览与模拟窗口边界情景预览，逐帧展示而非静态单帧。"""
    interact_names = [n for n in ("连续摸头", "戳脸", "拨呆毛", "投喂", "靠近探头",
                                  "甩动慌张", "晕眩", "起跳", "落地", "专属道具") if n in config]
    if interact_names:
        inter_imgs, inter_durs = [], []
        for name in interact_names:
            entry = config[name]
            for pose, delay in zip(entry["frames"], entry["delays"]):
                board = Image.new("RGB", (720, 212), "#faf7f2")
                draw = ImageDraw.Draw(board)
                draw.text((14, 4), f"四套互动预览 · {name}", font=font, fill="#523e49")
                for col, (outfit, sheet) in enumerate(zip(OUTFITS, sheets)):
                    sprite = cell(sheet, entry["start"] + pose).resize((128, 139), Image.Resampling.LANCZOS)
                    board.paste(sprite, (180 * col + 26, 30), sprite)
                    draw.text((180 * col + 90, 182), OUTFITS[outfit], anchor="mt", font=font, fill="#523e49")
                inter_imgs.append(board)
                inter_durs.append(delay)
        inter_imgs[0].save(output_dir / "互动并排预览.gif", save_all=True, append_images=inter_imgs[1:],
                           duration=inter_durs, loop=0, disposal=2)

    window_names = [n for n in ("抓边", "攀爬", "翻上窗沿", "垂腿坐", "顶部悬挂", "下落", "靠近探头") if n in config]
    if window_names:
        win_imgs, win_durs = [], []
        for name in window_names:
            entry = config[name]
            for pose, delay in zip(entry["frames"], entry["delays"]):
                board = Image.new("RGB", (720, 224), "#f3eee6")
                draw = ImageDraw.Draw(board)
                draw.text((14, 5), f"窗口边界情景预览 · {name}", font=font, fill="#523e49")
                for col, (outfit, sheet) in enumerate(zip(OUTFITS, sheets)):
                    ox, oy = 180 * col + 26, 34
                    # 按对应物理锚点绘制模拟窗口边框：右沿x=168、坐沿y=158、顶沿y=14、底沿y=198。
                    rx = ox + round(168 * 128 / 192)
                    sy = oy + round(158 * 139 / 208)
                    ty = oy + round(14 * 139 / 208)
                    gy = oy + round(198 * 139 / 208)
                    if name in ("抓边", "攀爬", "靠近探头"):
                        draw.rectangle((rx, oy - 2, ox + 150, gy + 6), fill="#ffffff", outline="#c9bfb2", width=2)
                        draw.rectangle((rx, oy - 2, ox + 150, oy + 14), fill="#e5dcd0", outline="#c9bfb2", width=1)
                        draw.line([(rx, oy - 2), (rx, gy + 6)], fill="#c4553b", width=2)
                    elif name == "垂腿坐":
                        draw.rectangle((ox - 10, sy, ox + 146, gy + 12), fill="#ffffff", outline="#c9bfb2", width=2)
                        draw.rectangle((ox - 10, sy, ox + 146, sy + 14), fill="#e5dcd0", outline="#c9bfb2", width=1)
                        draw.line([(ox - 10, sy), (ox + 146, sy)], fill="#c4553b", width=2)
                    elif name == "翻上窗沿":
                        draw.rectangle((ox - 10, gy, ox + 146, gy + 16), fill="#e5dcd0", outline="#c9bfb2", width=1)
                        draw.line([(ox - 10, gy), (ox + 146, gy)], fill="#c4553b", width=2)
                        draw.line([(rx, oy + 20), (rx, gy)], fill="#d9a594", width=1)
                    elif name == "顶部悬挂":
                        draw.rectangle((ox - 10, oy - 6, ox + 146, ty), fill="#e5dcd0", outline="#c9bfb2", width=1)
                        draw.line([(ox - 10, ty), (ox + 146, ty)], fill="#c4553b", width=2)
                    else:
                        draw.line([(ox - 10, gy), (ox + 146, gy)], fill="#c9bfb2", width=2)
                    sprite = cell(sheet, entry["start"] + pose).resize((128, 139), Image.Resampling.LANCZOS)
                    board.paste(sprite, (ox, oy), sprite)
                    draw.text((180 * col + 90, 196), OUTFITS[outfit], anchor="mt", font=font, fill="#523e49")
                win_imgs.append(board)
                win_durs.append(delay)
        win_imgs[0].save(output_dir / "窗口情景预览.gif", save_all=True, append_images=win_imgs[1:],
                         duration=win_durs, loop=0, disposal=2)


def save_climb_preview(output_dir, config, sheets, font):
    """输出独立的四套并排侧身攀爬实景预览：固定竖墙 25px 刻度，世界坐标连续上爬 3 个周期。"""
    entry = config.get("攀爬")
    if not entry:
        return
    count = len(entry["frames"])
    if count <= 0:
        return

    sprite_w, sprite_h = 128, 139
    scale_y = sprite_h / CELL_HEIGHT
    cycles = 3
    total_lift = round(cycles * CLIMB_CYCLE_PX * scale_y)
    y_top_end = 34
    y_top_start = y_top_end + total_lift
    wall_top, wall_bot = 30, y_top_start + sprite_h + 4
    board_h = wall_bot + 34

    # 预缩放四套 16 帧攀爬图集，复用现有图集不重新绘制。
    clips = [
        [cell(sheet, entry["start"] + pose).resize((sprite_w, sprite_h), Image.Resampling.LANCZOS)
         for pose in entry["frames"]]
        for sheet in sheets
    ]
    # 16 帧总时长 580ms/周期（按 GIF 10ms 粒度均匀分配），末帧短暂停留后循环。
    cycle_durs = [40 if (k % 16) in (0, 2, 3, 5, 7, 8, 10, 11, 13, 15) else 30 for k in range(count)]
    tick_step = CLIMB_STEP_PX * scale_y

    imgs, durs = [], []
    total_steps = cycles * count
    for step in range(total_steps + 1):
        u = step / count
        lift_y = round(CLIMB_CYCLE_PX * climb_cycle_progress(u) * scale_y)
        sprite_y = y_top_start - lift_y
        frame_idx = step % count

        board = Image.new("RGB", (720, board_h), "#f6f2eb")
        draw = ImageDraw.Draw(board)
        draw.text((14, 6), "四套侧身攀爬预览 · 固定竖墙（每刻度25px，连爬3周期）", font=font, fill="#523e49")

        for col, (outfit, frames) in enumerate(zip(OUTFITS, clips)):
            ox = 180 * col + 24
            wall_x = ox + round(168 * sprite_w / CELL_WIDTH)
            # 固定竖墙及每 25 源像素小刻度（每 50px 整周期略加深加长，便于目测手脚锁墙）。
            draw.rectangle((wall_x, wall_top, ox + 150, wall_bot), fill="#ffffff", outline="#cbc1b4", width=2)
            draw.line([(wall_x, wall_top), (wall_x, wall_bot)], fill="#c4553b", width=2)
            tick_idx = 0
            while True:
                ty = round(wall_bot - 8 - tick_idx * tick_step)
                if ty < wall_top + 6:
                    break
                major = (tick_idx % 2 == 0)
                t_len = 10 if major else 6
                t_col = "#b87462" if major else "#d2bcb3"
                draw.line([(wall_x + 1, ty), (wall_x + t_len, ty)], fill=t_col, width=2 if major else 1)
                tick_idx += 1

            sprite = frames[frame_idx]
            board.paste(sprite, (ox, sprite_y), sprite)
            draw.text((180 * col + 90, wall_bot + 8), OUTFITS[outfit], anchor="mt", font=font, fill="#523e49")

        imgs.append(board)
        durs.append(520 if step == total_steps else cycle_durs[frame_idx])

    imgs[0].save(output_dir / "侧身攀爬预览.gif", save_all=True, append_images=imgs[1:],
                 duration=durs, loop=0, disposal=2)


def save_vault_preview(output_dir, config, sheets, idle_frames, walks, font):
    """输出独立的四套并排侧身翻窗连贯预览：抓墙 -> 爬一周期 -> 短翻窗 -> 侧步走 -> 转身 -> 屈膝落座。"""
    grab_e, climb_e = config.get("抓边"), config.get("攀爬")
    vault_e, walk_e, sit_e = config.get("翻上窗沿"), config.get("慢走"), config.get("垂腿坐")
    if not (grab_e and climb_e and vault_e and walk_e and sit_e):
        return

    sprite_w, sprite_h = 128, 139
    scale_x = sprite_w / CELL_WIDTH
    scale_y = sprite_h / CELL_HEIGHT
    col_w = 216
    board_w = col_w * len(OUTFITS)
    win_top = 166
    stand_y = win_top - round(198 * scale_y)
    step_y = win_top - sprite_h * (181.0 / 208.0)
    sit_y = win_top - round(158 * scale_y)
    vault_start_y = win_top + round((6 - 108) * scale_y)
    grab_y = vault_start_y + round(CLIMB_CYCLE_PX * scale_y)
    win_bot = grab_y + sprite_h + 4
    board_h = win_bot + 34
    tick_step = CLIMB_STEP_PX * scale_y
    corner_dx = round(sprite_w * 0.48)
    safe_dx = corner_dx + round(44 * scale_x)

    def load_scaled(entry):
        return [
            [cell(sheet, entry["start"] + pose).resize((sprite_w, sprite_h), Image.Resampling.LANCZOS)
             for pose in entry["frames"]]
            for sheet in sheets
        ]

    grab_clips = load_scaled(grab_e)
    climb_clips = load_scaled(climb_e)
    vault_clips = load_scaled(vault_e)
    walk_clips = load_scaled(walk_e)
    sit_clips = load_scaled(sit_e)

    vault_segs = vault_e.get("segments")
    if not isinstance(vault_segs, dict):
        raise ValueError("翻上窗沿缺少 segments 配置")
    vault_total = len(vault_e["frames"])

    def read_segment(key):
        seg = vault_segs.get(key)
        if not isinstance(seg, list) or len(seg) != 2:
            raise ValueError(f"翻上窗沿的分段 {key} 缺失或格式无效")
        start, count = int(seg[0]), int(seg[1])
        if start < 0 or count <= 0 or start + count > vault_total:
            raise ValueError(f"翻上窗沿的分段 {key} 范围 [{start}, {count}] 超出总帧数 {vault_total}")
        return start, count

    vault_start, vault_count = read_segment("vault")
    turn_start, turn_count = read_segment("turnRight")
    sit_start, sit_count = read_segment("sit")

    climb_count = len(climb_e["frames"])
    climb_durs = [40 if (k % 16) in (0, 2, 3, 5, 7, 8, 10, 11, 13, 15) else 30 for k in range(climb_count)]
    steps = []
    # 1) 抓墙 7 帧 -> 2) 爬 1 周期（含短蓄力）
    for k in range(min(7, len(grab_e["frames"]))):
        steps.append(("抓墙", [c[k] for c in grab_clips], 0, grab_y, grab_e["delays"][k]))
    for k in range(climb_count):
        u = k / climb_count
        py = grab_y - round(CLIMB_CYCLE_PX * climb_cycle_progress(u) * scale_y)
        steps.append(("攀爬", [c[k] for c in climb_clips], 0, py, climb_durs[k]))
    # 3) 纯侧身短翻窗（总时长默认 600ms 均分，按归一化 8/19、10/19、14/19 节点两段提身）
    vault_total_ms = 600
    lift1_end, lift2_start, lift2_end = 8.0 / 19.0, 10.0 / 19.0, 14.0 / 19.0
    for k in range(vault_count):
        t = 1.0 if vault_count <= 1 else k / (vault_count - 1.0)
        hx = min(1.0, 0.08 * ease(t / 0.34) + 0.92 * ease((t - 0.22) / 0.64))
        lift1 = ease(t / lift1_end)
        lift2 = ease((t - lift2_start) / (lift2_end - lift2_start))
        dx = round(corner_dx * hx)
        py = round(vault_start_y + (step_y - vault_start_y) * lift1 + (stand_y - step_y) * lift2)
        dur = max(1, round((k + 1) * vault_total_ms / vault_count) - round(k * vault_total_ms / vault_count))
        steps.append(("短翻窗", [c[vault_start + k] for c in vault_clips], dx, py, dur))
    # 4) 侧步走到安全区（按 100DIP 宽 72DIP/秒折算速度，按各服装实际慢走周期与步距采样）
    walk_dist = safe_dx - corner_dx
    walk_speed_px = sprite_w * (72.0 / 100.0)
    walk_total_ms = max(1, round(walk_dist * 1000.0 / walk_speed_px)) if walk_dist > 0 else 0
    walk_steps = max(1, round(walk_total_ms / 20.0)) if walk_total_ms > 0 else 0
    walk_meta = []
    for outfit in OUTFITS:
        root = walks[outfit]
        walk_meta.append((len(root["lead"]) - 1, len(root["cycle"]) - 1, root["cycle"][-1] * scale_x))
    for k in range(1, walk_steps + 1):
        u = k / walk_steps
        dist = walk_dist * u
        dx = corner_dx + round(dist)
        dur = max(1, round(k * walk_total_ms / walk_steps) - round((k - 1) * walk_total_ms / walk_steps))
        row_sprites = []
        for clip, (cycle_start, cycle_len, stride_px) in zip(walk_clips, walk_meta):
            wf = cycle_start + (int((dist / stride_px) * cycle_len) % cycle_len) if (cycle_len > 0 and stride_px > 0) else cycle_start
            row_sprites.append(clip[max(0, min(wf, len(clip) - 1))])
        steps.append(("侧步入安全区", row_sprites, dx, stand_y, dur))
    # 5) 独立回正转身 -> 6) 专用屈膝落座 -> 7) 垂腿坐停留
    for k in range(turn_start, turn_start + turn_count):
        steps.append(("回正转身", [c[k] for c in vault_clips], safe_dx, stand_y, vault_e["delays"][k]))
    for j in range(sit_count):
        s = 1.0 if sit_count <= 1 else ease(j / (sit_count - 1.0))
        py = round(stand_y + (sit_y - stand_y) * s)
        idx = sit_start + j
        steps.append(("屈膝落座", [c[idx] for c in vault_clips], safe_dx, py, vault_e["delays"][idx]))
    steps.append(("垂腿坐定", [c[0] for c in sit_clips], safe_dx, sit_y, 560))

    imgs, durs = [], []
    for stage, row_sprites, dx, py, dur in steps:
        board = Image.new("RGB", (board_w, board_h), "#f6f2eb")
        draw = ImageDraw.Draw(board)
        draw.text((14, 6), f"四套侧身翻窗连贯预览 · {stage}（抓墙→爬→短翻→侧步→转身→落座）", font=font, fill="#523e49")
        for col, (outfit, sprite) in enumerate(zip(OUTFITS, row_sprites)):
            ox_grab = col_w * col + 8
            wall_x = ox_grab + round(168 * scale_x)
            win_right = col_w * col + col_w - 6
            draw.rectangle((wall_x, win_top, win_right, win_bot), fill="#ffffff", outline="#cbc1b4", width=2)
            draw.rectangle((wall_x, win_top, win_right, win_top + 14), fill="#e7dfd3", outline="#cbc1b4", width=1)
            draw.line([(wall_x, win_top), (wall_x, win_bot)], fill="#c4553b", width=2)
            draw.line([(wall_x, win_top), (win_right, win_top)], fill="#c4553b", width=2)
            tick_idx = 0
            while True:
                ty = round(win_bot - 8 - tick_idx * tick_step)
                if ty < win_top + 16:
                    break
                major = (tick_idx % 2 == 0)
                draw.line([(wall_x + 1, ty), (wall_x + (9 if major else 5), ty)],
                          fill="#b87462" if major else "#d2bcb3", width=2 if major else 1)
                tick_idx += 1

            board.paste(sprite, (ox_grab + dx, py), sprite)
            draw.text((col_w * col + col_w // 2, win_bot + 8), OUTFITS[outfit], anchor="mt", font=font, fill="#523e49")
        imgs.append(board)
        durs.append(dur)

    imgs[0].save(output_dir / "侧身翻窗预览.gif", save_all=True, append_images=imgs[1:],
                 duration=durs, loop=0, disposal=2)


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
        side = cell(expressions, 1)
        walk, walks[outfit] = build_walk(side, idle, turning, outfit)
        run, walks[outfit+"-run"] = build_walk(side, idle, turning, outfit, True)
        total = sum(len(entry["frames"]) for entry in config.values())
        atlas = Image.new("RGBA", (8*CELL_WIDTH, ((total+7)//8)*CELL_HEIGHT))
        slot = 0
        for name, entry in config.items():
            count = len(entry["frames"])
            if name in ("慢走", "小跑"):
                frames = walk if name == "慢走" else run
            elif name in ("起跳","落地"):
                frames = jump_frames(base, idle, outfit, name)
            elif name in LEDGE_ACTIONS:
                # 复用已加载的侧身立绘、四分之三头与慢走收步末帧驱动侧身抓边/攀爬/翻窗。
                frames = ledge_frames(idle, blink, outfit, name, count,
                                      side=side, turning=turning, walk_tail=walk[-4:])
            elif name in TOUCH_ACTIONS:
                frames = touch_frames(idle, blink, outfit, name, count)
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
