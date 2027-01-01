// 按绘制时的脚步轨迹播放慢走与小跑，支持同方向支撑脚相位无缝切换与收步。
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Web.Script.Serialization;

namespace Xiaosiyou {
    sealed class PetWalk {
        public class Track {
            public double[] lead { get; set; }
            public double[] cycle { get; set; }
            public double[] tail { get; set; }
        }

        static readonly Dictionary<string, Track> Tracks = LoadTracks();
        readonly List<double> positions = new List<double> { 0 };
        readonly List<int> frames = new List<int>();
        readonly List<bool> runFlags = new List<bool>();
        readonly List<int> times = new List<int> { 0 };
        readonly List<int> boundaries = new List<int>();
        readonly double scale;
        public readonly string Outfit;
        public readonly int Direction;
        public bool TargetRunning { get; private set; }
        public int FirstCycleTime { get; private set; }
        public int Duration { get { return times[times.Count - 1]; } }

        static Dictionary<string, Track> LoadTracks() {
            using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("walk-motion.json"))) {
                return new JavaScriptSerializer().Deserialize<Dictionary<string, Track>>(reader.ReadToEnd());
            }
        }

        static void AnchorIndices(Track track, bool running, out int first, out int second) {
            int cycleLen = track.cycle.Length - 1;
            // 慢走 0.125 与小跑 0.10 处支撑脚落点最接近，摆臂与裙摆斗篷相位亦同向。
            first = (int)Math.Round(cycleLen * (running ? 0.10 : 0.125));
            second = first + cycleLen / 2;
        }

        PetWalk(string outfit, Track track, bool running, int direction, int cycles, double scale, int[] delays) {
            Outfit = outfit;
            TargetRunning = running;
            Direction = direction;
            this.scale = scale;
            int leadLen = track.lead.Length - 1;
            int cycleLen = track.cycle.Length - 1;
            AppendSlice(track.lead, 0, leadLen, 0, scale, delays, running);
            FirstCycleTime = times[times.Count - 1];
            boundaries.Add(frames.Count);
            for (int i = 0; i < cycles; i++) {
                AppendSlice(track.cycle, 0, cycleLen, leadLen, scale, delays, running);
                boundaries.Add(frames.Count);
            }
            AppendSlice(track.tail, 0, track.tail.Length - 1, leadLen + cycleLen, scale, delays, running);
        }

        void AppendSlice(double[] offsets, int startIndex, int endIndex, int firstFrame, double scale, int[] delays, bool isRun) {
            double baseOffset = offsets[startIndex];
            double origin = positions[positions.Count - 1];
            for (int index = startIndex; index < endIndex; index++) {
                int frame = firstFrame + index;
                frames.Add(frame);
                runFlags.Add(isRun);
                times.Add(times[times.Count - 1] + delays[frame]);
                positions.Add(origin + (offsets[index + 1] - baseOffset) * scale);
            }
        }

        static Track RequireTrack(string trackName) {
            if (String.IsNullOrWhiteSpace(trackName))
                throw new ArgumentException("走步轨道名不能为空。", "trackName");
            Track track;
            if (!Tracks.TryGetValue(trackName, out track) || track == null)
                throw new KeyNotFoundException("未找到走步轨道\"" + trackName + "\"。");
            if (track.lead == null || track.lead.Length < 1 || track.cycle == null || track.cycle.Length < 2)
                throw new InvalidDataException("走步轨道\"" + trackName + "\"的 lead/cycle 数据无效。");
            return track;
        }

        // 返回循环步态在动作中的起始局部帧索引。
        public static int CycleStart(string trackName) {
            return RequireTrack(trackName).lead.Length - 1;
        }

        // 返回单个完整步态周期的帧数。
        public static int CycleCount(string trackName) {
            return RequireTrack(trackName).cycle.Length - 1;
        }

        // 返回单个完整步态周期的源图像素位移步长。
        public static double CycleStride(string trackName) {
            double[] cycle = RequireTrack(trackName).cycle;
            return cycle[cycle.Length - 1] - cycle[0];
        }

        public static bool HasRoom(string trackName, double room, double scale) {
            Track track;
            if (!Tracks.TryGetValue(trackName, out track)) return false;
            double transitions = track.lead[track.lead.Length - 1] + track.tail[track.tail.Length - 1];
            double step = track.cycle[track.cycle.Length - 1];
            return room >= (transitions + step) * scale;
        }

        public static PetWalk Create(string outfit, double leftRoom, double rightRoom, double scale, int[] delays, Random random, int direction = 0) {
            Track track = Tracks[outfit];
            bool initialRun = outfit.EndsWith("-run", StringComparison.Ordinal);
            string baseOutfit = initialRun ? outfit.Substring(0, outfit.Length - 4) : outfit;
            double transitions = track.lead[track.lead.Length - 1] + track.tail[track.tail.Length - 1];
            double step = track.cycle[track.cycle.Length - 1];
            double twoCycles = (transitions + 2 * step) * scale;
            double oneCycle = (transitions + step) * scale;
            if (Math.Max(leftRoom, rightRoom) < oneCycle) return null;
            if (direction != 0 && (direction > 0 ? rightRoom : leftRoom) < oneCycle) return null;
            bool right = direction != 0 ? direction > 0 : Math.Min(leftRoom, rightRoom) >= twoCycles ? random.Next(2) == 0 : rightRoom >= leftRoom;
            int cycles = (right ? rightRoom : leftRoom) >= twoCycles ? 2 : 1;
            return new PetWalk(baseOutfit, track, initialRun, right ? 1 : -1, cycles, scale, delays);
        }

        public bool InTail(double elapsed) {
            if (boundaries.Count == 0) return true;
            return elapsed >= times[boundaries[boundaries.Count - 1]];
        }

        // 在下一个兼容支撑脚相位同方向无缝切到慢走或小跑，不回正重起、不跳位。
        public bool SwitchGait(double elapsed, bool targetRun, double availableRoom, int[] walkDelays, int[] runDelays) {
            if (TargetRunning == targetRun || boundaries.Count == 0) return false;
            int tailStart = boundaries[boundaries.Count - 1];
            if (elapsed >= times[tailStart]) return false;

            string srcKey = targetRun ? Outfit : Outfit + "-run";
            string dstKey = targetRun ? Outfit + "-run" : Outfit;
            Track srcTrack, dstTrack;
            if (!Tracks.TryGetValue(srcKey, out srcTrack) || !Tracks.TryGetValue(dstKey, out dstTrack)) return false;

            int srcLeadLen = srcTrack.lead.Length - 1;
            int dstLeadLen = dstTrack.lead.Length - 1;
            int dstCycleLen = dstTrack.cycle.Length - 1;
            int srcFirst, srcSecond, dstFirst, dstSecond;
            AnchorIndices(srcTrack, !targetRun, out srcFirst, out srcSecond);
            AnchorIndices(dstTrack, targetRun, out dstFirst, out dstSecond);

            int cut = -1;
            int dstCycleIdx = dstFirst;
            bool padBeforeCut = false;
            for (int k = 0; k < tailStart; k++) {
                if (times[k] < elapsed || runFlags[k] == targetRun) continue;
                int cycleIdx = frames[k] - srcLeadLen;
                if (cycleIdx == srcFirst) {
                    cut = k;
                    dstCycleIdx = dstFirst;
                    break;
                }
                if (cycleIdx == srcSecond) {
                    cut = k;
                    dstCycleIdx = dstSecond;
                    break;
                }
            }

            if (cut < 0) {
                // 已过本周期最后一个兼容锚点但尚未进收步，顺接下一周期前几帧抵达首个锚点。
                cut = tailStart;
                dstCycleIdx = dstFirst;
                padBeforeCut = true;
            }

            double padDist = padBeforeCut ? srcTrack.cycle[srcFirst] * scale : 0;
            double remCycleDist = (dstTrack.cycle[dstCycleLen] - dstTrack.cycle[dstCycleIdx]) * scale;
            double oneCycleDist = dstTrack.cycle[dstCycleLen] * scale;
            double tailDist = dstTrack.tail[dstTrack.tail.Length - 1] * scale;
            double remainingRoom = availableRoom - positions[cut] - padDist;
            if (remainingRoom < remCycleDist + tailDist) return false;

            double remRatio = (dstCycleLen - dstCycleIdx) / (double)dstCycleLen;
            int extraCycles = 0;
            if (targetRun || remRatio < 0.6) {
                if (remainingRoom >= remCycleDist + oneCycleDist + tailDist) extraCycles = 1;
            }

            int[] srcDelays = targetRun ? walkDelays : runDelays;
            int[] dstDelays = targetRun ? runDelays : walkDelays;
            frames.RemoveRange(cut, frames.Count - cut);
            runFlags.RemoveRange(cut, runFlags.Count - cut);
            times.RemoveRange(cut + 1, times.Count - (cut + 1));
            positions.RemoveRange(cut + 1, positions.Count - (cut + 1));
            boundaries.Clear();

            if (padBeforeCut && srcFirst > 0) {
                AppendSlice(srcTrack.cycle, 0, srcFirst, srcLeadLen, scale, srcDelays, !targetRun);
            }
            AppendSlice(dstTrack.cycle, dstCycleIdx, dstCycleLen, dstLeadLen, scale, dstDelays, targetRun);
            boundaries.Add(frames.Count);
            for (int i = 0; i < extraCycles; i++) {
                AppendSlice(dstTrack.cycle, 0, dstCycleLen, dstLeadLen, scale, dstDelays, targetRun);
                boundaries.Add(frames.Count);
            }
            AppendSlice(dstTrack.tail, 0, dstTrack.tail.Length - 1, dstLeadLen + dstCycleLen, scale, dstDelays, targetRun);
            TargetRunning = targetRun;
            return true;
        }

        // 只移除尚未迈出的完整步态，保留正在播放的一步和收步段。
        public void StopAfterStride(double elapsed) {
            if (boundaries.Count == 0) return;
            int tail = boundaries[boundaries.Count - 1];
            foreach (int cut in boundaries) {
                if (cut == tail || times[cut] < elapsed) continue;
                int skip = tail - cut;
                int time = times[tail] - times[cut];
                double distance = positions[tail] - positions[cut];
                frames.RemoveRange(cut, skip);
                runFlags.RemoveRange(cut, skip);
                positions.RemoveRange(cut + 1, skip);
                times.RemoveRange(cut + 1, skip);
                for (int i = cut + 1; i < times.Count; i++) {
                    times[i] -= time;
                    positions[i] -= distance;
                }
                boundaries.Clear();
                boundaries.Add(cut);
                return;
            }
        }

        public double Sample(double elapsed, out int frame) {
            bool running;
            return Sample(elapsed, out frame, out running);
        }

        public double Sample(double elapsed, out int frame, out bool running) {
            double t = Math.Max(0, elapsed);
            int index = 0;
            while (index + 1 < frames.Count && t >= times[index + 1]) index++;
            frame = frames[index];
            running = runFlags[index];
            double blend = Math.Min(1, (t - times[index]) / (times[index + 1] - times[index]));
            return Direction * (positions[index] + (positions[index + 1] - positions[index]) * blend);
        }
    }
}
