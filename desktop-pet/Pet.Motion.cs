// 按真实经过时间播放动作。只有需要移动窗口的动作才订阅逐帧渲染。
using System;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Xiaosiyou {
    partial class Pet {
        bool followLanding;
        string queuedAction;
        int releaseOffset;

        void Settle() {
            if (!automaticMotion || queuedAction != null) return;
            if (walk != null) QueueAfterStep("idle");
            else if (gesture != null) ReleaseGesture("idle");
        }

        void QueueAfterStep(string next) {
            walk.StopAfterStride(travel.Elapsed.TotalMilliseconds);
            duration = walk.Duration;
            queuedAction = next;
        }

        void ReleaseGesture(string next) {
            // 坐姿和睡姿跳过中段的停留，保留起身过程。
            if (action == "坐下" || action == "睡觉") {
                var delays = timings[action];
                int rise = delays.TakeWhile(ms => ms == delays[0]).Count();
                int endPose = Math.Max(frame, delays.Length - 1 - Math.Min(frame, rise));
                releaseOffset = Math.Max(0, delays.Take(endPose).Sum() - (int)travel.ElapsedMilliseconds);
            }
            queuedAction = next;
        }

        bool CanWander() {
            return !quietMode && !focus.Active && !IsMouseOver && !IsMouseCaptured && !dragging &&
                !ContextMenu.IsOpen && !chat.InUse && !chat.IsBusy && IsVisible;
        }

        void FinishMotion() {
            walk = null;
            if (queuedAction != null) {
                string nextAction = queuedAction;
                queuedAction = null;
                Play(nextAction == "running" && waiting == 0 ? "idle" : nextAction);
                return;
            }
            if (action == "落地" && followLanding && !quietMode) {
                Play("被吓一跳");
                return;
            }
            if (automaticMotion && CanWander()) {
                string next = null;
                if (gesture == PetGesture.Walk && random.Next(3) != 0) next = "坐下";
                else if (action == "坐下") next = CompanionCare.Night(DateTime.Now) ? "打哈欠" : "伸懒腰";
                else if (action == "打哈欠") next = "睡觉";
                if (next != null) {
                    lastIdleAction = next;
                    Play(next, true);
                    return;
                }
            }
            Play("idle");
        }

        void Play(string name, bool auto = false) {
            if (waiting > 0 && name != "running") return;
            if (walk != null && name != "idle" && name != "落地") {
                QueueAfterStep(name);
                return;
            }
            if (gesture != null && name != "idle" && name != "落地" && travel.ElapsedMilliseconds + releaseOffset < duration &&
                (action == "坐下" || action == "睡觉" || duration - travel.ElapsedMilliseconds <= 250)) {
                ReleaseGesture(name);
                return;
            }
            queuedAction = null;
            releaseOffset = 0;
            timer.Stop();
            CompositionTarget.Rendering -= MoveFrame;
            if (action == "jumping") Top = originY;
            walk = null;
            followLanding = false;
            Rest();
            automaticMotion = auto || name == "stroll" || name == "hop";
            if (name == "stroll") name = PetGesture.Walk.Name;
            else if (name == "hop") name = "jumping";
            int direction = name == "running-left" ? -1 : name == "running-right" ? 1 : 0;
            if (direction != 0 || name == "run") name = PetGesture.Run.Name;
            gesture = name == "落地" ? PetGesture.Landing : name == "小跑" ? PetGesture.Run :
                PetGesture.All.FirstOrDefault(g => g.Name == name);
            if (name == "running") afterThinking = null;
            action = name;
            frame = 0;
            duration = timings[action].Sum();
            bool moving = gesture == PetGesture.Walk || gesture == PetGesture.Run || name == "jumping";
            if (moving) {
                originX = Left;
                originY = Top;
                var bounds = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;
                var toDip = PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice;
                var min = toDip.Transform(new Point(bounds.Left, bounds.Top));
                var max = toDip.Transform(new Point(bounds.Right, bounds.Bottom));
                if (name == "jumping") {
                    distance = Math.Min((automaticMotion ? random.Next(18, 31) : 60) * petScale, Math.Max(0, Top - min.Y));
                } else {
                    string track = outfit + (gesture == PetGesture.Run ? "-run" : "");
                    walk = PetWalk.Create(track, Math.Max(0, Left - min.X), Math.Max(0, max.X - Width - Left),
                        Width / 192, timings[action], random, direction);
                    if (walk == null) { Play("idle"); return; }
                    duration = walk.Duration;
                }
            }
            Display();
            travel.Restart();
            if (moving) CompositionTarget.Rendering += MoveFrame;
            else {
                timer.Interval = TimeSpan.FromMilliseconds(timings[action][0]);
                timer.Start();
            }
        }

        internal static int PoseAt(int[] delays, int elapsed, out int remaining) {
            int index = 0;
            while (index < delays.Length - 1 && elapsed >= delays[index]) elapsed -= delays[index++];
            remaining = Math.Max(1, delays[index] - elapsed);
            return index;
        }

        void MoveFrame(object sender, EventArgs args) {
            long elapsed = travel.ElapsedMilliseconds + releaseOffset;
            if (walk != null) {
                int pose;
                Left = originX + walk.Sample(Math.Min(duration, travel.Elapsed.TotalMilliseconds), out pose);
                if (elapsed >= duration) { FinishMotion(); return; }
                if (pose != frame) { frame = pose; Display(); }
                return;
            }
            if (elapsed >= duration) {
                if (action == "idle") {
                    if (idleTime.ElapsedMilliseconds >= idleDelay && CanWander()) {
                        string next = ChooseIdleAction();
                        Play(next, true);
                        if (!local.Ui.DisableCare && !bubble.IsVisible && next == "吃糕点" && random.Next(4) == 0)
                            bubble.Say("偷偷吃一口小点心～", 3000);
                        return;
                    }
                } else if (action == "running") {
                    if (waiting == 0) { Play(afterThinking ?? "idle"); return; }
                } else { FinishMotion(); return; }
                travel.Restart();
                elapsed = 0;
            }
            if (action == "jumping") {
                double phase = Math.Max(0, Math.Min(1, (elapsed - 200) / 400.0));
                Top = originY - distance * 4 * phase * (1 - phase);
            }
            int remaining;
            int nextFrame = PoseAt(timings[action], (int)elapsed, out remaining);
            if (nextFrame != frame) { frame = nextFrame; Display(); }
            if (timer.IsEnabled) timer.Interval = TimeSpan.FromMilliseconds(remaining);
        }
    }
}
