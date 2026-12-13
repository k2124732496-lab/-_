"""文件职责：回归验证图集空槽、输入拒绝和发布失败时旧产物的保护行为。"""
from __future__ import annotations

import copy
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from PIL import Image

from local_motion_pipeline import (
    CELL_HEIGHT, CELL_WIDTH, ROW_COUNTS, build_motion_package, compose_motion_atlas,
    extract_encoded_rows, file_sha256, pixel_sha256, promote_candidate, read_json,
    rewrite_output_paths, validate_profile, verify_visual_review, write_json,
)

PROJECT_DIR = Path(__file__).resolve().parents[1]


class MotionPipelineTests(unittest.TestCase):
    def setUp(self):
        # 临时数据只写入 D 盘工程下，测试完成自动删除。
        temporary_root = PROJECT_DIR / "work"
        self.temporary = tempfile.TemporaryDirectory(prefix="motion-tests-", dir=temporary_root)
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.profile = read_json(PROJECT_DIR / "motion_profile.json")
        self.sources = (PROJECT_DIR / "references" / "motion-v2").resolve()

    def test_current_profile_uses_exact_v2_rows(self):
        validate_profile(self.profile, self.sources)

    def test_bad_counts_durations_order_and_nonfinite_registration_rejected(self):
        invalid_profiles = []
        for field, value in (("frames", 7), ("durations_ms", [80]), ("order", [0] * 6)):
            profile = copy.deepcopy(self.profile)
            profile["animations"]["idle"][field] = value
            invalid_profiles.append(profile)
        profile = copy.deepcopy(self.profile)
        profile["registration"]["head_width"] = float("nan")
        invalid_profiles.append(profile)
        for profile in invalid_profiles:
            with self.subTest(profile=profile), self.assertRaises(ValueError):
                validate_profile(profile, self.sources)

    def test_invalid_source_cannot_escape_material_directory(self):
        self.profile["animations"]["idle"]["source"] = "../canonical-base.png"
        with self.assertRaisesRegex(ValueError, "超出素材目录"):
            validate_profile(self.profile, self.sources)

    def test_atlas_roundtrip_keeps_73_used_and_15_empty_cells(self):
        # 这些色块只用于测试几何，不作为宠物绘制素材或预览。
        rows = {}
        for state, count in ROW_COUNTS.items():
            frames = []
            for index in range(count):
                frame = Image.new("RGBA", (CELL_WIDTH, CELL_HEIGHT))
                frame.paste((30 + index, 50, 80, 255), (40, 40, 100, 190))
                frames.append(frame)
            rows[state] = frames
        atlas = compose_motion_atlas(rows)
        self.assertEqual(atlas.size, (1536, 2288))
        recovered = extract_encoded_rows(atlas)
        self.assertEqual(sum(map(len, recovered.values())), 73)
        unused_count = 0
        for row, (state, count) in enumerate(ROW_COUNTS.items()):
            for index, frame in enumerate(recovered[state]):
                self.assertEqual(frame.tobytes(), rows[state][index].tobytes())
            for column in range(count, 8):
                empty = atlas.crop((column * CELL_WIDTH, row * CELL_HEIGHT,
                                    (column + 1) * CELL_WIDTH, (row + 1) * CELL_HEIGHT))
                self.assertIsNone(empty.getchannel("A").getbbox())
                unused_count += 1
        self.assertEqual(unused_count, 15)

    def test_failed_visual_review_is_rejected(self):
        atlas = Image.new("RGBA", (1536, 2288))
        write_json(self.root / "direction-semantics.json", {
            "ok": False, "pixel_sha256": pixel_sha256(atlas),
            "source_pixel_sha256": pixel_sha256(atlas),
        })
        with self.assertRaisesRegex(ValueError, "方向人工审查未通过"):
            verify_visual_review(self.root, atlas)

    def test_blind_review_rejects_changed_final_encoded_artwork(self):
        atlas = Image.new("RGBA", (1536, 2288))
        atlas.save(self.root / "candidate-atlas.png")
        blind_atlas = self.root / "blind-atlas.webp"
        atlas.save(blind_atlas, lossless=True)
        write_json(self.root / "direction-semantics.json", {
            "ok": True, "source_pixel_sha256": pixel_sha256(atlas),
            "pixel_sha256": pixel_sha256(atlas),
        })
        write_json(self.root / "blind-answer-key.json", {"atlas_sha256": file_sha256(blind_atlas)})
        write_json(self.root / "blind-combined.json", {"pairs": []})
        write_json(self.root / "blind-validation.json", {
            "ok": True,
            "answer_key_sha256": file_sha256(self.root / "blind-answer-key.json"),
            "verdicts_sha256": file_sha256(self.root / "blind-combined.json"),
        })
        self.assertTrue(verify_visual_review(self.root, atlas)["ok"])
        changed = atlas.copy()
        changed.putpixel((80, 80), (100, 60, 40, 255))
        changed.save(blind_atlas, lossless=True)
        with self.assertRaisesRegex(ValueError, "方向盲审的最终图集已过期"):
            verify_visual_review(self.root, atlas)

    def test_invalid_input_does_not_modify_existing_output(self):
        output = self.root / "decoded"
        output.mkdir()
        sentinel = output / "old-package.txt"
        sentinel.write_text("旧包必须保留", encoding="utf-8")
        self.profile["animations"]["idle"]["frames"] = 7
        profile_path = self.root / "invalid-profile.json"
        write_json(profile_path, self.profile)
        with patch("local_motion_pipeline.find_pet_tools", return_value=self.root):
            with self.assertRaises(ValueError):
                build_motion_package(PROJECT_DIR, self.sources, output, profile_path,
                                     PROJECT_DIR / "work" / "motion-qa", None, lambda *args: None)
        self.assertEqual(sentinel.read_text(encoding="utf-8"), "旧包必须保留")
        self.assertFalse(output.with_name("decoded.candidate").exists())

    def test_failed_publish_restores_old_output(self):
        output, candidate = self.root / "decoded", self.root / "decoded.candidate"
        output.mkdir()
        candidate.mkdir()
        (output / "old.txt").write_text("old", encoding="utf-8")
        (candidate / "new.txt").write_text("new", encoding="utf-8")
        original_rename = Path.rename

        def fail_candidate_rename(path, destination):
            if path == candidate:
                raise OSError("模拟发布失败")
            return original_rename(path, destination)

        with patch.object(Path, "rename", fail_candidate_rename):
            with self.assertRaises(OSError):
                promote_candidate(candidate, output, self.root / "backups")
        self.assertEqual((output / "old.txt").read_text(encoding="utf-8"), "old")
        self.assertTrue((candidate / "new.txt").exists())
        self.assertEqual(list((self.root / "backups").iterdir()), [])

    def test_successful_publish_keeps_backup_and_valid_report_paths(self):
        output, candidate = self.root / "decoded", self.root / "decoded.candidate"
        output.mkdir()
        candidate.mkdir()
        (output / "old.txt").write_text("old", encoding="utf-8")
        write_json(candidate / "report.json", {"file": str(candidate / "new.webp")})
        (candidate / "new.webp").write_bytes(b"candidate bytes")
        rewrite_output_paths(candidate, candidate, output)
        backup = promote_candidate(candidate, output, self.root / "backups")
        self.assertIsNotNone(backup)
        self.assertTrue((backup / "old.txt").exists())
        self.assertEqual(read_json(output / "report.json")["file"], str(output / "new.webp"))
        self.assertFalse(candidate.exists())

    def test_publish_rejects_backup_inside_old_output(self):
        output, candidate = self.root / "decoded", self.root / "decoded.candidate"
        with self.assertRaises(ValueError):
            promote_candidate(candidate, output, output / "backups")


if __name__ == "__main__":
    unittest.main()
