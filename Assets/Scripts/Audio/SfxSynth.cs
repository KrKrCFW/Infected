using System;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Deterministic procedural sample synthesis for every SfxId. No Unity scene references,
    /// no UnityEngine.Random, no shared scratch buffers; every clip is built once and cached by SfxDirector.
    /// </summary>
    internal static class SfxSynth
    {
        public const int SampleRate = 44100;
        public const int Channels = 1;

        private const float InvSampleRate = 1f / SampleRate;
        private const float TwoPi = 2f * Mathf.PI;

        private static readonly int[] SampleCounts =
        {
            18522, // 0 TaskComplete   0.420 s
            24255, // 1 Contamination  0.550 s
            1985,  // 2 HoldTick       0.045 s
            5292,  // 3 HoldComplete   0.120 s
            3969,  // 4 UiOpen         0.090 s
            3969,  // 5 UiClose        0.090 s
            6174,  // 6 WireConnect    0.140 s
            13230, // 7 ErrorBuzz      0.300 s
            19845, // 8 VentEnter      0.450 s
            26460, // 9 VentTravel     0.600 s
            17640, // 10 VentExit      0.400 s
            7056,  // 11 ItemPickup    0.160 s
            16758, // 12 RoleSwitch    0.380 s
            48510, // 13 WinStinger    1.100 s
            44100, // 14 LoseStinger   1.000 s
            1544   // 15 Flashlight    0.035 s
        };

        private static readonly float[] Durations =
        {
            0.420f, 0.550f, 0.045f, 0.120f, 0.090f, 0.090f, 0.140f, 0.300f,
            0.450f, 0.600f, 0.400f, 0.160f, 0.380f, 1.100f, 1.000f, 0.035f
        };

        private static readonly float[] Peaks =
        {
            0.70f, 0.85f, 0.42f, 0.50f, 0.45f, 0.42f, 0.60f, 0.75f,
            0.65f, 0.65f, 0.60f, 0.55f, 0.70f, 0.75f, 0.75f, 0.60f
        };

        private static readonly float[] TaskCompleteStarts = { 0f, 0.07f, 0.14f };
        private static readonly float[] TaskCompleteFreqs = { 1046.50f, 1318.51f, 1567.98f };

        private static readonly float[] WinStingerStarts = { 0f, 0.13f, 0.26f, 0.39f };
        private static readonly float[] WinStingerFreqs = { 523.25f, 659.26f, 783.99f, 1046.50f };

        private static readonly float[] LoseStingerStarts = { 0f, 0.20f, 0.40f };
        private static readonly float[] LoseStingerFreqs = { 392.00f, 311.13f, 261.63f };

        public static int SampleCount(SfxId id)
        {
            int slot = (int)id;
            if (slot < 0 || slot >= SampleCounts.Length) return 0;
            return SampleCounts[slot];
        }

        public static float Duration(SfxId id)
        {
            int slot = (int)id;
            if (slot < 0 || slot >= Durations.Length) return 0f;
            return Durations[slot];
        }

        /// <summary>Builds the waveform, normalizes it to the recipe peak and uploads it into a new non-streaming AudioClip.</summary>
        public static AudioClip Create(SfxId id)
        {
            int samples = SampleCount(id);
            if (samples <= 0) return null;

            float[] buffer = new float[samples];
            Fill(id, buffer, PeakFor(id));
            Normalize(buffer, PeakFor(id));

            AudioClip clip = AudioClip.Create("Sfx_" + id, samples, Channels, SampleRate, false);
            if (clip == null) return null;

            try
            {
                if (!clip.SetData(buffer, 0))
                {
                    DestroyClip(clip);
                    return null;
                }
            }
            catch
            {
                DestroyClip(clip);
                throw;
            }

            return clip;
        }

        private static float PeakFor(SfxId id)
        {
            int slot = (int)id;
            if (slot < 0 || slot >= Peaks.Length) return 0f;
            return Peaks[slot];
        }

        private static void DestroyClip(AudioClip clip)
        {
            if (clip == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(clip);
            else UnityEngine.Object.DestroyImmediate(clip);
        }

        private static void Fill(SfxId id, float[] buffer, float peak)
        {
            switch (id)
            {
                case SfxId.TaskComplete: FillTaskComplete(buffer); break;
                case SfxId.ContaminationStab: FillContaminationStab(buffer); break;
                case SfxId.HoldTick: FillHoldTick(buffer); break;
                case SfxId.HoldComplete: FillHoldComplete(buffer); break;
                case SfxId.UiOpen: FillUiBlip(buffer, 520f, 780f, 0.06f); break;
                case SfxId.UiClose: FillUiBlip(buffer, 760f, 440f, 0.06f); break;
                case SfxId.WireConnect: FillWireConnect(buffer); break;
                case SfxId.ErrorBuzz: FillErrorBuzz(buffer); break;
                case SfxId.VentEnter: FillVentEnter(buffer); break;
                case SfxId.VentTravel: FillVentTravel(buffer); break;
                case SfxId.VentExit: FillVentExit(buffer); break;
                case SfxId.ItemPickup: FillItemPickup(buffer); break;
                case SfxId.RoleSwitch: FillRoleSwitch(buffer); break;
                case SfxId.WinStinger: FillWinStinger(buffer); break;
                case SfxId.LoseStinger: FillLoseStinger(buffer); break;
                case SfxId.FlashlightClick: FillFlashlightClick(buffer); break;
            }
        }

        // ------------------------------------------------------------------ Recipes

        private static void FillTaskComplete(float[] buffer)
        {
            uint noiseState = SeedFor(SfxId.TaskComplete);
            float highPassState = 0f;

            for (int i = 0; i < buffer.Length; i++)
            {
                float t = i * InvSampleRate;
                float raw = 0f;

                for (int n = 0; n < TaskCompleteStarts.Length; n++)
                {
                    float start = TaskCompleteStarts[n];
                    if (t < start || t >= 0.42f) continue;

                    float u = t - start;
                    float f = TaskCompleteFreqs[n];
                    float env = Attack(u, 0.002f) * ExpDecay(u, 0.11f);
                    float tone = 0.70f * Sine(f * u) + 0.25f * Sine(2f * f * u) + 0.08f * Sine(3f * f * u);
                    raw += env * tone;
                }

                float noise = NextNoise(ref noiseState);
                float air = HighPass(ref highPassState, noise, 900f);
                raw += 0.10f * noise * ExpDecay(t, 0.018f) * air;

                buffer[i] = raw;
            }
        }

        private static void FillContaminationStab(float[] buffer)
        {
            const float duration = 0.55f;
            const float glideEnd = 0.35f;
            const float fadeStart = 0.47f;

            uint noiseState = SeedFor(SfxId.ContaminationStab);
            float phase = 0f;
            float noiseLowPass = 0f;

            for (int i = 0; i < buffer.Length; i++)
            {
                float t = i * InvSampleRate;

                float g = Mathf.Min(t, glideEnd) / glideEnd;
                float freq = 320f * Mathf.Pow(70f / 320f, g);
                phase += freq * InvSampleRate;

                float wave = 0.60f * Saw(phase) + 0.60f * Sine(phase);
                float tremolo = 1f + 0.12f * Sine(23f * t);
                float env = Attack(t, 0.004f) * ExpDecay(t, 0.24f) * tremolo;
                if (t > fadeStart) env *= Mathf.Clamp01((duration - t) / (duration - fadeStart));
                float raw = 0.80f * env * wave;

                raw += 0.35f * Sine(65f * t) * Attack(t, 0.004f) * ExpDecay(t, 0.20f);

                float noise = NextNoise(ref noiseState);
                float burst = LowPass(ref noiseLowPass, noise, 2400f);
                raw += 0.45f * burst * Attack(t, 0.001f) * ExpDecay(t, 0.045f);

                float pingEnv = Attack(t, 0.002f) * ExpDecay(t, 0.18f);
                raw += 0.22f * (Sine(466.16f * t) + Sine(493.88f * t)) * pingEnv;

                buffer[i] = raw;
            }
        }

        private static void FillHoldTick(float[] buffer)
        {
            uint noiseState = SeedFor(SfxId.HoldTick);

            for (int i = 0; i < buffer.Length; i++)
            {
                float t = i * InvSampleRate;
                float env = Attack(t, 0.001f) * ExpDecay(t, 0.011f);
                float raw = (0.80f * Sine(880f * t) + 0.20f * Sine(1760f * t)) * env;

                float noise = NextNoise(ref noiseState);
                raw += 0.15f * noise * ExpDecay(t, 0.0015f);

                buffer[i] = raw;
            }
        }

        private static void FillHoldComplete(float[] buffer)
        {
            for (int i = 0; i < buffer.Length; i++)
            {
                float t = i * InvSampleRate;
                float raw;

                if (t < 0.045f)
                {
                    float env = Attack(t, 0.0015f) * ExpDecay(t, 0.05f);
                    raw = (0.85f * Sine(659.25f * t) + 0.15f * Sine(1318.51f * t)) * env;
                }
                else
                {
                    float u = t - 0.045f;
                    float env = Attack(u, 0.0015f) * ExpDecay(u, 0.05f);
                    raw = (0.85f * Sine(987.77f * u) + 0.15f * Sine(1975.54f * u)) * env;
                }

                buffer[i] = raw;
            }
        }

        private static void FillUiBlip(float[] buffer, float fromHz, float toHz, float glideSeconds)
        {
            float phase = 0f;

            for (int i = 0; i < buffer.Length; i++)
            {
                float t = i * InvSampleRate;
                float g = Mathf.Min(t, glideSeconds) / glideSeconds;
                float freq = fromHz * Mathf.Pow(toHz / fromHz, g);
                phase += freq * InvSampleRate;

                float env = Attack(t, 0.002f) * ExpDecay(t, 0.045f);
                float wave = 0.85f * Sine(phase) + 0.15f * Sine(2f * phase);
                buffer[i] = wave * env;
            }
        }

        private static void FillWireConnect(float[] buffer)
        {
            uint noiseState = SeedFor(SfxId.WireConnect);
            float highPassState = 0f;

            for (int i = 0; i < buffer.Length; i++)
            {
                float t = i * InvSampleRate;
                float noise = NextNoise(ref noiseState);

                float contact = HighPass(ref highPassState, noise, 800f);
                float raw = 0.60f * contact * ExpDecay(t, 0.003f);

                float pingEnv = Attack(t, 0.0015f) * ExpDecay(t, 0.045f);
                raw += 0.80f * (Sine(740f * t) + 0.30f * Sine(1480f * t)) * pingEnv;

                raw += 0.25f * Sine(220f * t) * ExpDecay(t, 0.020f);

                buffer[i] = raw;
            }
        }

        private static void FillErrorBuzz(float[] buffer)
        {
            for (int i = 0; i < buffer.Length; i++)
            {
                float t = i * InvSampleRate;
                float carrier = 0.55f * Square(147f * t) + 0.35f * Square(140f * t) + 0.25f * Sine(73.5f * t);
                float gate = BuzzGate(t, 0f, 0.11f) + BuzzGate(t, 0.15f, 0.26f);
                buffer[i] = carrier * gate;
            }
        }

        private static float BuzzGate(float t, float start, float end)
        {
            if (t < start || t >= end) return 0f;
            float attack = Mathf.Clamp01((t - start) / 0.004f);
            float release = Mathf.Clamp01((end - t) / 0.008f);
            return Mathf.Min(attack, release);
        }

        private static void FillVentEnter(float[] buffer)
        {
            const float duration = 0.45f;
            uint noiseState = SeedFor(SfxId.VentEnter);
            float lowPassState = 0f;
            float phase = 0f;

            for (int i = 0; i < buffer.Length; i++)
            {
                float t = i * InvSampleRate;

                float cutoff;
                if (t <= 0.16f) cutoff = Mathf.Lerp(180f, 1400f, t / 0.16f);
                else cutoff = Mathf.Lerp(1400f, 450f, (t - 0.16f) / (duration - 0.16f));

                float noise = NextNoise(ref noiseState);
                float bed = LowPass(ref lowPassState, noise, cutoff);
                float env = Smooth01(t / 0.14f) * (1f - Smooth01((t - 0.23f) / 0.22f));
                float am = 1f + 0.15f * Sine(31f * t);
                float raw = env * am * bed;

                float freq = 58f + 34f * (t / duration);
                phase += freq * InvSampleRate;
                raw += 0.35f * Sine(phase) * env;

                buffer[i] = raw;
            }
        }

        private static void FillVentTravel(float[] buffer)
        {
            const float duration = 0.60f;
            const float half = 0.30f;
            uint noiseState = SeedFor(SfxId.VentTravel);
            float bedLowPass = 0f;
            float rattleHighLowPass = 0f;
            float rattleLowLowPass = 0f;
            float phase = 0f;

            for (int i = 0; i < buffer.Length; i++)
            {
                float t = i * InvSampleRate;

                float cutoff;
                if (t <= half) cutoff = Mathf.Lerp(240f, 950f, t / half);
                else cutoff = Mathf.Lerp(950f, 240f, (t - half) / (duration - half));

                float noise = NextNoise(ref noiseState);
                float bed = LowPass(ref bedLowPass, noise, cutoff);
                float env = Attack(t, 0.07f) * (1f - Smooth01((t - 0.42f) / 0.18f));
                float am = 1f + 0.18f * Sine(9f * t);
                float raw = env * am * bed;

                float freq = 72f * (1f + 0.06f * Sine(5f * t));
                phase += freq * InvSampleRate;
                raw += 0.40f * Sine(phase) * env;

                float rattleHigh = LowPass(ref rattleHighLowPass, noise, 900f);
                float rattleLow = LowPass(ref rattleLowLowPass, noise, 300f);
                raw += 0.18f * (rattleHigh - rattleLow) * ExpDecay(t, 0.25f);

                buffer[i] = raw;
            }
        }

        private static void FillVentExit(float[] buffer)
        {
            const float duration = 0.40f;
            uint noiseState = SeedFor(SfxId.VentExit);
            float bedLowPass = 0f;
            float clickLowPass = 0f;
            float phase = 0f;

            for (int i = 0; i < buffer.Length; i++)
            {
                float t = i * InvSampleRate;

                float cutoff = 850f * Mathf.Pow(230f / 850f, t / duration);
                float noise = NextNoise(ref noiseState);
                float bed = LowPass(ref bedLowPass, noise, cutoff);
                float env = Attack(t, 0.05f) * (1f - Smooth01((t - 0.16f) / 0.24f));
                float raw = env * bed;

                float freq = 92f * Mathf.Pow(54f / 92f, t / duration);
                phase += freq * InvSampleRate;
                raw += 0.40f * Sine(phase) * env;

                if (t >= 0.02f)
                {
                    float grille = HighPass(ref clickLowPass, noise, 1200f);
                    raw += 0.20f * grille * ExpDecay(t - 0.02f, 0.02f);
                }

                buffer[i] = raw;
            }
        }

        private static void FillItemPickup(float[] buffer)
        {
            uint noiseState = SeedFor(SfxId.ItemPickup);

            for (int i = 0; i < buffer.Length; i++)
            {
                float t = i * InvSampleRate;
                float raw;

                if (t < 0.055f)
                {
                    float env = Attack(t, 0.0015f) * ExpDecay(t, 0.035f);
                    raw = (0.80f * Sine(880f * t) + 0.20f * Sine(1760f * t)) * env;
                }
                else
                {
                    float u = t - 0.055f;
                    float env = Attack(u, 0.0015f) * ExpDecay(u, 0.060f);
                    raw = (0.80f * Sine(1318.51f * u) + 0.20f * Sine(2637.02f * u)) * env;
                }

                float noise = NextNoise(ref noiseState);
                raw += 0.20f * noise * ExpDecay(t, 0.002f);

                buffer[i] = raw;
            }
        }

        private static void FillRoleSwitch(float[] buffer)
        {
            float riserPhase = 0f;
            float thumpPhase = 0f;

            for (int i = 0; i < buffer.Length; i++)
            {
                float t = i * InvSampleRate;
                float raw = 0f;

                if (t < 0.12f)
                {
                    float freq = 220f * Mathf.Pow(660f / 220f, t / 0.12f);
                    riserPhase += freq * InvSampleRate;
                    float env = Attack(t, 0.010f) * Mathf.Clamp01((0.12f - t) / 0.016f);
                    float wave = 0.80f * Sine(riserPhase) + 0.20f * Sine(2f * riserPhase);
                    raw += 0.60f * wave * env;
                }

                if (t >= 0.14f && t < 0.38f)
                {
                    float u = t - 0.14f;
                    float freq = u < 0.14f ? 110f * Mathf.Pow(58f / 110f, u / 0.14f) : 58f;
                    thumpPhase += freq * InvSampleRate;
                    raw += 0.55f * Sine(thumpPhase) * Attack(u, 0.005f) * ExpDecay(u, 0.070f);
                }

                if (t >= 0.13f && t < 0.38f)
                {
                    float u = t - 0.13f;
                    raw += 0.50f * Sine(880f * u) * Attack(u, 0.002f) * ExpDecay(u, 0.070f);
                }

                if (t >= 0.02f && t < 0.22f)
                {
                    float u = t - 0.02f;
                    raw += 0.20f * Sine(73.4f * t) * Attack(u, 0.010f) * ExpDecay(u, 0.08f);
                }

                buffer[i] = raw;
            }
        }

        private static void FillWinStinger(float[] buffer)
        {
            for (int i = 0; i < buffer.Length; i++)
            {
                float t = i * InvSampleRate;
                float raw = 0f;

                for (int n = 0; n < WinStingerStarts.Length; n++)
                {
                    float start = WinStingerStarts[n];
                    if (t < start || t >= 1.10f) continue;

                    float u = t - start;
                    float f = WinStingerFreqs[n];
                    float env = Attack(u, 0.004f) * ExpDecay(u, 0.17f);
                    float tone = 0.75f * Sine(f * u) + 0.30f * Sine(2f * f * u) + 0.12f * Sine(3f * f * u);
                    raw += env * tone;
                }

                if (t >= 0.39f && t < 1.10f)
                {
                    float u = t - 0.39f;
                    raw += 0.30f * Sine(130.81f * u) * Attack(u, 0.005f) * ExpDecay(u, 0.30f);
                }

                buffer[i] = raw;
            }
        }

        private static void FillLoseStinger(float[] buffer)
        {
            for (int i = 0; i < buffer.Length; i++)
            {
                float t = i * InvSampleRate;
                float raw = 0f;

                for (int n = 0; n < LoseStingerStarts.Length; n++)
                {
                    float start = LoseStingerStarts[n];
                    if (t < start || t >= 1.00f) continue;

                    float u = t - start;
                    float f = LoseStingerFreqs[n];
                    float env = Attack(u, 0.005f) * ExpDecay(u, 0.22f);
                    float tone = 0.70f * Sine(f * u) + 0.25f * Square(f * u) + 0.35f * Sine(1.006f * f * u);
                    raw += env * tone;
                }

                if (t >= 0.40f && t < 1.00f)
                {
                    float u = t - 0.40f;
                    raw += 0.35f * Sine(65.41f * u) * Attack(u, 0.005f) * ExpDecay(u, 0.28f);
                }

                buffer[i] = raw;
            }
        }

        private static void FillFlashlightClick(float[] buffer)
        {
            uint noiseState = SeedFor(SfxId.FlashlightClick);
            float highPassState = 0f;

            for (int i = 0; i < buffer.Length; i++)
            {
                float t = i * InvSampleRate;
                float noise = NextNoise(ref noiseState);

                float contact = HighPass(ref highPassState, noise, 1500f);
                float raw = 0.70f * contact * ExpDecay(t, 0.0025f);
                raw += 0.45f * Sine(1800f * t) * ExpDecay(t, 0.004f);
                raw += 0.25f * Sine(260f * t) * ExpDecay(t, 0.006f);

                buffer[i] = raw;
            }
        }

        // ------------------------------------------------------------------ Mastering

        private static void Normalize(float[] buffer, float peak)
        {
            if (buffer == null || buffer.Length == 0) return;

            float max = 0f;
            for (int i = 0; i < buffer.Length; i++)
            {
                float value = Mathf.Abs(buffer[i]);
                if (value > max) max = value;
            }

            if (float.IsNaN(max) || float.IsInfinity(max) || max < 1e-5f)
            {
                Array.Clear(buffer, 0, buffer.Length);
                return;
            }

            float targetPeak = float.IsNaN(peak) || float.IsInfinity(peak) ? 0f : Mathf.Clamp(peak, 0f, 0.90f);
            if (targetPeak <= 0f)
            {
                Array.Clear(buffer, 0, buffer.Length);
                return;
            }

            float scale = targetPeak / max;
            for (int i = 0; i < buffer.Length; i++) buffer[i] *= scale;

            // 3 ms linear ramp to exactly zero so no clip ends on a click.
            int tail = Mathf.Min(132, buffer.Length / 4);
            for (int i = 0; i < tail; i++)
            {
                int index = buffer.Length - tail + i;
                buffer[index] *= 1f - (i + 1) / (float)tail;
            }
        }

        // ------------------------------------------------------------------ Primitives

        private static uint SeedFor(SfxId id)
        {
            uint seed = unchecked(0x9E3779B9u ^ ((uint)(int)id * 747796405u));
            if (seed == 0u) seed = 1u;
            return seed;
        }

        private static float NextNoise(ref uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state & 0xFFFFFFu) / 8388608f - 1f;
        }

        private static float LowPass(ref float state, float input, float cutoffHz)
        {
            float k = 1f - Mathf.Exp(-TwoPi * cutoffHz / SampleRate);
            state += k * (input - state);
            return state;
        }

        private static float HighPass(ref float state, float input, float cutoffHz)
        {
            return input - LowPass(ref state, input, cutoffHz);
        }

        private static float Attack(float t, float seconds)
        {
            if (seconds <= 0f) return 1f;
            return Mathf.Clamp01(t / seconds);
        }

        private static float ExpDecay(float t, float tau)
        {
            if (tau <= 0f) return 1f;
            return Mathf.Exp(-t / tau);
        }

        private static float Smooth01(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }

        private static float Sine(float phase)
        {
            return Mathf.Sin(TwoPi * phase);
        }

        private static float Square(float phase)
        {
            return phase - Mathf.Floor(phase) < 0.5f ? 1f : -1f;
        }

        private static float Saw(float phase)
        {
            return 2f * (phase - Mathf.Floor(phase + 0.5f));
        }
    }
}
