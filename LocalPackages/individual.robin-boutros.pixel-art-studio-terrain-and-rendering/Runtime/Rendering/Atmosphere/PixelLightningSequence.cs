using UnityEngine;

namespace PixelDemo.Atmosphere
{
    /// <summary>Deterministic strike timing, independent of Unity's shared random state.</summary>
    public sealed class PixelLightningSequence
    {
        readonly System.Random random;
        double start = double.NaN, end, echoStart;
        float duration, echoStrength;
        bool echo;
        public double NextStrikeTime { get; private set; } = double.NaN;
        public Quaternion Rotation { get; private set; } = Quaternion.identity;
        public Vector3 Direction => Rotation * Vector3.back;
        public bool DoubleFlash => echo;
        public double SecondFlashTime => echoStart;
        public double EndTime => end;

        public PixelLightningSequence(int seed) { random = new System.Random(seed); }

        float Range(Vector2 range, float minimum, float maximum)
        {
            float a = Mathf.Clamp(Mathf.Min(range.x, range.y), minimum, maximum);
            float b = Mathf.Clamp(Mathf.Max(range.x, range.y), minimum, maximum);
            return Mathf.Lerp(a, b, (float)random.NextDouble());
        }

        public void Trigger(double now, AtmosphereRainSettings settings)
        {
            duration = Mathf.Clamp(settings.lightningDuration, .05f, 2);
            start = now;
            echo = random.NextDouble() < Mathf.Clamp01(settings.doubleFlashChance / 100)
                && settings.secondFlashStrength > 0;
            echoStrength = Mathf.Clamp01(settings.secondFlashStrength);
            echoStart = now + duration + Range(settings.doubleFlashGap, 0, 5);
            end = echo ? echoStart + duration : now + duration;
            Rotation = Quaternion.Euler(Range(settings.lightningElevation, 15, 85), (float)random.NextDouble() * 360, 0);
            NextStrikeTime = double.NaN;
        }

        public bool IsPending(double now) => !double.IsNaN(start) && now < end;

        public float StrengthAt(double now)
        {
            if (double.IsNaN(start) || now < start || now >= end) return 0;
            if (now < start + duration) return Envelope((float)((now - start) / duration));
            return echo && now >= echoStart ? Envelope((float)((now - echoStart) / duration)) * echoStrength : 0;
        }

        static float Envelope(float phase)
        {
            // Hold the peak briefly so a short flash is not lost between frames.
            float decay = Mathf.Clamp01((phase - .12f) / .88f);
            return (1 - decay) * (1 - decay);
        }

        public void Advance(double now, AtmosphereRainSettings settings, bool enabled, bool automatic)
        {
            if (!enabled) { Reset(); return; }
            if (IsPending(now)) return;
            if (!double.IsNaN(start)) start = double.NaN;
            if (!automatic) { NextStrikeTime = double.NaN; return; }
            if (double.IsNaN(NextStrikeTime)) NextStrikeTime = now + Range(settings.lightningInterval, .1f, 3600);
            if (now >= NextStrikeTime) Trigger(now, settings);
        }

        public void Reset() { start = double.NaN; NextStrikeTime = double.NaN; }
    }
}
