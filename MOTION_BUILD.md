<!-- 文件职责：说明小丝侑动作图集的组装、预览与发布。 -->
# 小丝侑动作图集

`local_pet_assembler.py` 从 `references/motion-v2` 读取动作条，按 `motion_profile.json` 排列帧，并与 `work/gaze-fit` 中的注册数据及带标签预览核对。正式图集为 1536×2288，含 73 个有效帧和 15 个透明空槽。每格为 192×208，第一格 idle 同时用作中性姿势。

左侧视线使用 `look-left-arc.png`。这一行的目标头宽为 83 像素，八帧共用一个缩放比例，脚底基线为 200 像素。292.5° 保留侧脸，315° 抬起下巴并露出远眼，337.5° 轻微张口，衔接正上方。其余行沿用全局注册参数。

在项目目录使用已安装 Pillow 12.3.0 和 NumPy 的 Python：

```powershell
python -X utf8 -B .\local_pet_assembler.py --stage-only
```

只构建候选时，产物位于 `decoded.candidate`。正式发布使用 `python -X utf8 -B .\local_pet_assembler.py`，入口会创建自己的候选目录，已有同名候选需先归档。构建复用 work-pets 插件的图集、动作和方向检查。正式图集需匹配源帧、最终 WebP 方向审查及盲审结果，发布前备份旧 `decoded`。旧 GIF 素材使用 `--legacy-gifs`。

正式包位于 `decoded/package/xiaosiyou.zip`，Codex 的本地宠物入口指向 `decoded/package/xiaosiyou`。第三版保存在 `backups/before-gaze-v4`，对应源图和 QA 配置分别为 `references/motion-v2/look-row-10-repaired.png` 和 `work/motion-install-qa/motion_profile.json`。

本次发布的同尺寸对照动图为 `decoded/qa/previews/gaze-comparison.gif`，左侧第三版，右侧新版。完整质量报告位于 `decoded/final/validation-local.json`，本地与同步安装记录位于 `decoded/qa/codex-installation.json`。
