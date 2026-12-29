using System;
using System.IO;
using System.Media;
using System.Text;

namespace PadLounge.UI
{
    /// <summary>Short interface sounds, generated in memory so there are no audio files to ship.</summary>
    internal static class Sfx
    {
        public static bool Enabled = true;

        // Each note: when it starts, its pitch, and how long it rings. Notes overlap, like a small bell rather than a beep.
        static readonly SoundPlayer MoveSound = Make(0.08, 0.07, (0, 1046, 0.014));
        static readonly SoundPlayer SelectSound = Make(0.50, 0.09, (0, 659, 0.07), (0.045, 988, 0.12));
        static readonly SoundPlayer BackSound = Make(0.38, 0.08, (0, 740, 0.05), (0.05, 494, 0.09));
        static readonly SoundPlayer OpenSound = Make(0.70, 0.07, (0, 440, 0.10), (0.06, 587, 0.13), (0.12, 880, 0.17));
        static readonly SoundPlayer EdgeSound = Make(0.12, 0.10, (0, 165, 0.028));

        public static void Move() => Play(MoveSound);
        public static void Select() => Play(SelectSound);
        public static void Back() => Play(BackSound);
        public static void Open() => Play(OpenSound);
        public static void Edge() => Play(EdgeSound);

        static void Play(SoundPlayer player)
        {
            if (!Enabled) return;
            try { player.Play(); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is TimeoutException) { }
        }

        static SoundPlayer Make(double seconds, double volume, params (double Start, double Pitch, double Ring)[] notes)
        {
            const int Rate = 44100;
            var count = (int)(Rate * seconds);
            var stream = new MemoryStream(44 + count * 2);
            var w = new BinaryWriter(stream);
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + count * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data")); w.Write(count * 2);
            for (int i = 0; i < count; i++)
            {
                double t = (double)i / Rate, sample = 0;
                foreach (var (start, pitch, ring) in notes)
                {
                    var at = t - start;
                    if (at < 0) continue;
                    var phase = 2 * Math.PI * pitch * at;
                    // The overtone dies away sooner than the note itself, and a soft attack keeps it from clicking.
                    sample += Math.Min(1, at / 0.005) * (Math.Sin(phase) * Math.Exp(-at / ring) + 0.2 * Math.Sin(phase * 2) * Math.Exp(-at / (ring * 0.4)));
                }
                w.Write((short)(sample * volume * Math.Min(1, (seconds - t) / 0.02) * short.MaxValue));
            }
            stream.Position = 0;
            return new SoundPlayer(stream);
        }
    }
}
