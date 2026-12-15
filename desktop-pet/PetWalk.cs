// 按绘制时的脚步轨迹播放慢走与小跑，并依据屏幕剩余空间选择完整步态。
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
        readonly List<int> times = new List<int> { 0 };
        readonly List<int> boundaries = new List<int>();
        public readonly int Direction;
        public int Duration { get { return times[times.Count - 1]; } }

        static Dictionary<string, Track> LoadTracks() {
            using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("walk-motion.json"))) {
                return new JavaScriptSerializer().Deserialize<Dictionary<string, Track>>(reader.ReadToEnd());
            }
        }

        PetWalk(Track track, int direction, int cycles, double scale, int[] delays) {
            Direction = direction;
            Append(track.lead, 0, scale, delays);
            boundaries.Add(frames.Count);
            for (int i = 0; i < cycles; i++) {
                Append(track.cycle, track.lead.Length - 1, scale, delays);
                boundaries.Add(frames.Count);
            }
            Append(track.tail, track.lead.Length + track.cycle.Length - 2, scale, delays);
        }

        void Append(double[] offsets, int firstFrame, double scale, int[] delays) {
            double origin = positions[positions.Count - 1];
            for (int index = 0; index < offsets.Length - 1; index++) {
                int frame = firstFrame + index;
                frames.Add(frame);
                times.Add(times[times.Count - 1] + delays[frame]);
                positions.Add(origin + offsets[index + 1] * scale);
            }
        }

        public static PetWalk Create(string outfit, double leftRoom, double rightRoom, double scale, int[] delays, Random random, int direction = 0) {
            Track track = Tracks[outfit];
            double transitions = track.lead[track.lead.Length - 1] + track.tail[track.tail.Length - 1];
            double step = track.cycle[track.cycle.Length - 1];
            double twoCycles = (transitions + 2 * step) * scale;
            double oneCycle = (transitions + step) * scale;
            if (Math.Max(leftRoom, rightRoom) < oneCycle) return null;
            if (direction != 0 && (direction > 0 ? rightRoom : leftRoom) < oneCycle) return null;
            bool right = direction != 0 ? direction > 0 : Math.Min(leftRoom, rightRoom) >= twoCycles ? random.Next(2) == 0 : rightRoom >= leftRoom;
            int cycles = (right ? rightRoom : leftRoom) >= twoCycles ? 2 : 1;
            return new PetWalk(track, right ? 1 : -1, cycles, scale, delays);
        }

        // 只移除尚未迈出的完整步态，保留正在播放的一步和收步段。
        public void StopAfterStride(double elapsed) {
            int tail = boundaries[boundaries.Count - 1];
            foreach (int cut in boundaries) {
                if (cut == tail || times[cut] < elapsed) continue;
                int skip = tail - cut;
                int time = times[tail] - times[cut];
                double distance = positions[tail] - positions[cut];
                frames.RemoveRange(cut, skip);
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
            int index = 0;
            while (index + 1 < frames.Count && elapsed >= times[index + 1]) index++;
            frame = frames[index];
            double blend = Math.Min(1, (elapsed - times[index]) / (times[index + 1] - times[index]));
            return Direction * (positions[index] + (positions[index + 1] - positions[index]) * blend);
        }
    }
}
