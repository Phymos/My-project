using UnityEngine;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// Placeholder sounds made in code (no audio files in the project yet): noise, filters and envelopes.
    /// Good for rumbles, booms, crumbling and gunfire; voices (screams) are left to real recordings.
    /// <see cref="AudioDirector"/> prefers a clip with the same name in Resources/Audio when there is one.
    /// </summary>
    public static class SoundSynth
    {
        public const int Rate = 44100;

        /// <summary>Seamless loop: the horde's low rumble with slow swells and a few growling voices.</summary>
        public static AudioClip HordeLoop(float seconds = 6f)
        {
            int n = (int)(seconds * Rate);
            var s = new float[n];
            var rnd = new System.Random(11);
            float brown = 0f, lp = 0f, dark = 0f;
            var voice = new[] { 52f, 61f, 73f, 87f };
            var phase = new float[voice.Length];
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / Rate;
                float white = (float)rnd.NextDouble() * 2f - 1f;
                brown = (brown + 0.02f * white) / 1.02f;
                // slow swells whose periods divide the loop length (seamless)
                float swell = 0.65f + 0.2f * Mathf.Sin(2f * Mathf.PI * t * 2f / seconds) + 0.15f * Mathf.Sin(2f * Mathf.PI * t * 5f / seconds + 1f);
                float growl = 0f;
                for (int v = 0; v < voice.Length; v++)
                {
                    float f = voice[v] * (1f + 0.03f * Mathf.Sin(2f * Mathf.PI * t * (v + 1) / seconds));
                    phase[v] += f / Rate;
                    float saw = 2f * (phase[v] - Mathf.Floor(phase[v])) - 1f;
                    float gate = 0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * t * (3 + 2 * v) / seconds + v * 1.7f);
                    growl += saw * gate * gate;
                }
                lp += (growl * 0.25f - lp) * 0.04f; // dark, muffled voices
                // the noise only as a dark floor (filtered hard): a bright brown noise reads as wind
                dark += (brown - dark) * 0.015f;
                s[i] = (dark * 6f + lp * 1.1f) * swell;
            }
            s = Loop(s, Rate / 4);
            Normalize(s, 0.8f);
            return Make("horde_loop", s, loop: true);
        }

        /// <summary>A big explosion: a falling low sine and a burst of dark noise.</summary>
        public static AudioClip Boom(string name, float seconds, float startHz, float endHz, int seed)
        {
            int n = (int)(seconds * Rate);
            var s = new float[n];
            var rnd = new System.Random(seed);
            float ph = 0f, brown = 0f, lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / Rate, k = t / seconds;
                float f = Mathf.Lerp(startHz, endHz, Mathf.Sqrt(k));
                ph += f / Rate;
                float body = Mathf.Sin(2f * Mathf.PI * ph) * Mathf.Exp(-t * 3.5f);
                float white = (float)rnd.NextDouble() * 2f - 1f;
                brown = (brown + 0.04f * white) / 1.04f;
                lp += (white - lp) * Mathf.Lerp(0.5f, 0.02f, Mathf.Sqrt(k)); // crack first, then rumble
                float noise = (lp * 0.6f + brown * 4f) * Mathf.Exp(-t * 4f);
                float attack = Mathf.Clamp01(t / 0.004f);
                s[i] = (body * 0.9f + noise) * attack;
            }
            Normalize(s, 0.95f);
            return Make(name, s);
        }

        /// <summary>A building coming down: a low thump, then a long patter of falling pieces.</summary>
        public static AudioClip Crumble(float seconds = 2.6f)
        {
            int n = (int)(seconds * Rate);
            var s = new float[n];
            var rnd = new System.Random(5);
            float brown = 0f, lp = 0f, ph = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / Rate;
                float white = (float)rnd.NextDouble() * 2f - 1f;
                brown = (brown + 0.03f * white) / 1.03f;
                ph += Mathf.Lerp(60f, 35f, t / seconds) / Rate;
                float thump = Mathf.Sin(2f * Mathf.PI * ph) * Mathf.Exp(-t * 5f);
                float rubble = brown * 3.5f * Mathf.Exp(-t * 1.2f);
                s[i] = thump * 0.8f + rubble;
            }
            // grains: short clicks of falling stones, dense at first, then sparse
            for (int g = 0; g < 260; g++)
            {
                float t = Mathf.Pow((float)rnd.NextDouble(), 1.8f) * seconds;
                int at = (int)(t * Rate), len = rnd.Next(Rate / 200, Rate / 40);
                float amp = (0.25f + (float)rnd.NextDouble() * 0.6f) * Mathf.Exp(-t * 0.9f);
                float cut = 0.05f + (float)rnd.NextDouble() * 0.3f;
                lp = 0f;
                for (int j = 0; j < len && at + j < n; j++)
                {
                    float w = (float)rnd.NextDouble() * 2f - 1f;
                    lp += (w - lp) * cut;
                    s[at + j] += lp * amp * Mathf.Exp(-j * 6f / len);
                }
            }
            Normalize(s, 0.95f);
            return Make("collapse", s);
        }

        /// <summary>A gunshot: a sharp crack with a short tail.</summary>
        public static AudioClip Shot(float seconds = 0.22f)
        {
            int n = (int)(seconds * Rate);
            var s = new float[n];
            var rnd = new System.Random(9);
            float prev = 0f, lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / Rate;
                float w = (float)rnd.NextDouble() * 2f - 1f;
                float hp = w - prev; // bright crack
                prev = w;
                lp += (w - lp) * 0.08f; // body
                s[i] = (hp * Mathf.Exp(-t * 90f) * 0.8f + lp * Mathf.Exp(-t * 18f) * 1.6f);
            }
            Normalize(s, 0.8f);
            return Make("gunshot", s);
        }

        /// <summary>A volley of arrows: a soft rising and falling whoosh.</summary>
        public static AudioClip Whoosh(float seconds = 0.45f)
        {
            int n = (int)(seconds * Rate);
            var s = new float[n];
            var rnd = new System.Random(3);
            float lp = 0f, lp2 = 0f;
            for (int i = 0; i < n; i++)
            {
                float k = (float)i / n;
                float w = (float)rnd.NextDouble() * 2f - 1f;
                float cut = Mathf.Lerp(0.05f, 0.35f, Mathf.Sin(Mathf.PI * k)); // the pitch of the air rises and falls
                lp += (w - lp) * cut;
                lp2 += (lp - lp2) * cut;
                s[i] = (lp - lp2) * Mathf.Sin(Mathf.PI * k);
            }
            Normalize(s, 0.6f);
            return Make("arrows", s);
        }

        /// <summary>The big moment: a dark, swelling low chord (like low brass), then it fades.</summary>
        public static AudioClip Stinger(float seconds = 3.2f)
        {
            int n = (int)(seconds * Rate);
            var s = new float[n];
            var notes = new[] { 73.42f, 110f, 146.83f, 174.61f }; // D2 A2 D3 F3: minor
            var ph = new float[notes.Length * 2];
            float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / Rate;
                float env = Mathf.Clamp01(t / 0.12f) * Mathf.Exp(-Mathf.Max(0f, t - 0.6f) * 1.4f);
                float x = 0f;
                for (int v = 0; v < notes.Length; v++)
                for (int d = 0; d < 2; d++)
                {
                    int p = v * 2 + d;
                    ph[p] += notes[v] * (d == 0 ? 0.997f : 1.003f) / Rate; // two detuned voices per note
                    x += 2f * (ph[p] - Mathf.Floor(ph[p])) - 1f;
                }
                float bright = Mathf.Lerp(0.02f, 0.12f, Mathf.Clamp01(t / 0.5f)) * (0.4f + 0.6f * env);
                lp += (x - lp) * bright; // the "brass" opens as it swells
                s[i] = lp * env;
            }
            Normalize(s, 0.85f);
            return Make("stinger", s);
        }

        /// <summary>Seamless loop: the last <paramref name="len"/> samples are faded into the start and cut off.</summary>
        private static float[] Loop(float[] s, int len)
        {
            int m = s.Length - len;
            var o = new float[m];
            for (int i = 0; i < m; i++) o[i] = s[i];
            for (int i = 0; i < len; i++)
            {
                float k = (float)i / len;
                o[i] = s[i] * k + s[m + i] * (1f - k); // o[m-1] runs on into s[m], which is where o[0] starts
            }
            return o;
        }

        private static void Normalize(float[] s, float peak)
        {
            float max = 1e-6f;
            foreach (var x in s) max = Mathf.Max(max, Mathf.Abs(x));
            float k = peak / max;
            for (int i = 0; i < s.Length; i++) s[i] *= k;
        }

        private static AudioClip Make(string name, float[] samples, bool loop = false)
        {
            if (!loop)
            {
                // one-shots end at zero (no click when the voice stops)
                int fade = Mathf.Min(samples.Length, Rate / 100);
                for (int i = 0; i < fade; i++) samples[samples.Length - 1 - i] *= (float)i / fade;
            }
            var clip = AudioClip.Create(name, samples.Length, 1, Rate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
