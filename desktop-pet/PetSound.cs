// 只播放固定短语或低振幅提示音，使用系统离线语音，不改变系统音量。
using System;
using System.IO;
using System.Linq;
using System.Media;
using System.Speech.Synthesis;
using System.Threading.Tasks;

namespace Xiaosiyou {
    enum Cue { Complete, Distracted, Reply, Rested }
    static class PetSound {
        static readonly string[] Lines = { "完成啦，歇一会儿吧。", "回来啦，专心一点哦。", "我回好啦。", "休息好啦，继续吗？" };
        static readonly double[] Notes = { 660, 440, 784, 587 };

        public static void Play(int mode, Cue cue) {
            if (mode == 0) return;
            Task.Run(delegate {
                if (mode == 2) {
                    try {
                        using (var voice = new SpeechSynthesizer()) {
                            var choice = voice.GetInstalledVoices().Where(v => v.Enabled && v.VoiceInfo.Culture.Name.StartsWith("zh"))
                                .OrderByDescending(v => v.VoiceInfo.Gender == VoiceGender.Female).FirstOrDefault();
                            if (choice != null) {
                                voice.SelectVoice(choice.VoiceInfo.Name);
                                voice.Volume = 22;
                                voice.Rate = 1;
                                voice.Speak(Lines[(int)cue]);
                                return;
                            }
                        }
                    } catch (Exception) { /* 没有可用语音设备时改用短音。 */ }
                }
                try {
                    using (var wave = Tone(Notes[(int)cue]))
                    using (var player = new SoundPlayer(wave)) player.PlaySync();
                } catch (Exception) { /* 静音设备不影响计时或对话。 */ }
            });
        }

        static MemoryStream Tone(double hz) {
            const int rate = 22050, samples = 6615;
            var stream = new MemoryStream();
            var writer = new BinaryWriter(stream);
            writer.Write("RIFF".ToCharArray()); writer.Write(36+samples*2);
            writer.Write("WAVEfmt ".ToCharArray()); writer.Write(16);
            writer.Write((short)1); writer.Write((short)1); writer.Write(rate); writer.Write(rate*2);
            writer.Write((short)2); writer.Write((short)16);
            writer.Write("data".ToCharArray()); writer.Write(samples*2);
            for (int i = 0; i < samples; i++) {
                double t = (double)i/rate;
                double fade = Math.Sin(Math.PI*i/samples)*Math.Exp(-8*t);
                writer.Write((short)(3500*fade*Math.Sin(2*Math.PI*hz*t)));
            }
            writer.Flush();
            stream.Position=0;
            return stream;
        }
    }
}
