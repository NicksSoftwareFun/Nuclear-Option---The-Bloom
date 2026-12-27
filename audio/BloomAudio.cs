using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.Audio;

namespace TheBloom
{
    /// <summary>
    /// Plays the Bloom sound bank. The bank is one embedded resource of IMA ADPCM clips (BloomSounds.bin),
    /// decoded into AudioClips the first time each one is asked for. One-shots share a small pool of
    /// voices, quiet or far ones are dropped first, and every sound is routed to the game's effects mixer.
    /// </summary>
    internal static class BloomAudio
    {
        private const string Resource = "TheBloom.Audio.BloomSounds.bin";
        private const int Voices = 28;

        private struct Entry { public int rate, samples, offset, bytes; }

        private static byte[] bank;
        private static readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
        private static readonly Dictionary<string, List<string>> variants = new Dictionary<string, List<string>>();
        private static readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        private static readonly Dictionary<string, float> lastPlayed = new Dictionary<string, float>();
        private static bool tried;

        private static GameObject home;
        private static AudioSource[] voices;
        private static float[] voiceLoud;
        private static AudioListener listener;

        internal static bool Ready => Load();

        private static bool Load()
        {
            if (tried) return bank != null;
            tried = true;
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(Resource))
                {
                    if (s == null) { Plugin.Log.LogWarning("Bloom sounds: bank not found in the DLL"); return false; }
                    bank = new byte[s.Length];
                    int at = 0;
                    while (at < bank.Length) { int n = s.Read(bank, at, bank.Length - at); if (n <= 0) break; at += n; }
                }
                if (bank.Length < 8 || bank[0] != 'B' || bank[1] != 'S' || bank[2] != 'N' || bank[3] != 'D') { bank = null; Plugin.Log.LogWarning("Bloom sounds: bank is not BSND"); return false; }
                int count = BitConverter.ToInt32(bank, 4), p = 8;
                for (int i = 0; i < count; i++)
                {
                    int len = BitConverter.ToUInt16(bank, p); p += 2;
                    string name = System.Text.Encoding.UTF8.GetString(bank, p, len); p += len;
                    var e = new Entry { rate = BitConverter.ToInt32(bank, p), samples = BitConverter.ToInt32(bank, p + 4), bytes = BitConverter.ToInt32(bank, p + 8) };
                    p += 12; e.offset = p; p += e.bytes;
                    entries[name] = e;
                    // name_2 is a variant of name
                    int us = name.LastIndexOf('_');
                    string stem = us > 0 && int.TryParse(name.Substring(us + 1), out _) ? name.Substring(0, us) : name;
                    if (!variants.TryGetValue(stem, out var l)) variants[stem] = l = new List<string>();
                    l.Add(name);
                }
                Plugin.Log.LogInfo("Bloom sounds: " + entries.Count + " clips, " + (bank.Length / 1024) + " KB");
                return true;
            }
            catch (Exception ex) { bank = null; Plugin.Log.LogWarning("Bloom sounds off: " + ex.Message); return false; }
        }

        internal static bool Has(string stem) => Load() && (variants.ContainsKey(stem) || entries.ContainsKey(stem));

        /// <summary>A random variant of stem ("bite" gives bite_1, bite_2 or bite_3), or the clip of that exact name.</summary>
        internal static AudioClip Pick(string stem)
        {
            if (!Load()) return null;
            if (variants.TryGetValue(stem, out var l)) return Clip(l[UnityEngine.Random.Range(0, l.Count)]);
            return Clip(stem);
        }

        /// <summary>Every variant of stem, for guns that pick one per shot.</summary>
        internal static AudioClip[] All(string stem)
        {
            if (!Load() || !variants.TryGetValue(stem, out var l)) { var one = Clip(stem); return one != null ? new[] { one } : null; }
            var a = new AudioClip[l.Count];
            for (int i = 0; i < a.Length; i++) a[i] = Clip(l[i]);
            return a;
        }

        internal static AudioClip Clip(string name)
        {
            if (!Load() || name == null) return null;
            if (clips.TryGetValue(name, out var c) && c != null) return c;
            if (!entries.TryGetValue(name, out var e)) return null;
            var data = Decode(e);
            int read = 0;
            // filled through the reader once, as the clip is not streamed
            c = AudioClip.Create("bloom_" + name, e.samples, 1, e.rate, false, buf =>
            {
                int n = Math.Min(buf.Length, data.Length - read);
                Array.Copy(data, read, buf, 0, n);
                for (int i = n; i < buf.Length; i++) buf[i] = 0f;
                read += n;
            }, pos => read = pos);
            clips[name] = c;
            return c;
        }

        private static readonly int[] Steps = { 7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767 };
        private static readonly int[] IndexMove = { -1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8 };
        private const int Block = 1024, BlockBytes = 4 + Block / 2;

        // blocks of 1024 samples: predictor, step index, then two 4-bit codes per byte
        private static float[] Decode(Entry e)
        {
            var o = new float[e.samples];
            int w = 0;
            for (int b = e.offset; b < e.offset + e.bytes && w < o.Length; b += BlockBytes)
            {
                int pred = (short)(bank[b] | bank[b + 1] << 8), idx = bank[b + 2];
                o[w++] = pred / 32768f;
                for (int k = 1; k < Block && w < o.Length; k++)
                {
                    int j = k - 1, by = bank[b + 4 + j / 2];
                    int code = (j & 1) == 0 ? by & 15 : by >> 4;
                    int step = Steps[idx], dq = step >> 3;
                    if ((code & 4) != 0) dq += step;
                    if ((code & 2) != 0) dq += step >> 1;
                    if ((code & 1) != 0) dq += step >> 2;
                    pred = (code & 8) != 0 ? pred - dq : pred + dq;
                    if (pred > 32767) pred = 32767; else if (pred < -32768) pred = -32768;
                    idx += IndexMove[code];
                    if (idx < 0) idx = 0; else if (idx > 88) idx = 88;
                    o[w++] = pred / 32768f;
                }
            }
            return o;
        }

        internal static AudioMixerGroup Mixer
        {
            get
            {
                try { return SoundManager.i != null ? SoundManager.i.EffectsMixer : null; } catch { return null; }
            }
        }

        internal static Vector3 Ear
        {
            get
            {
                if (listener == null || !listener.isActiveAndEnabled) listener = UnityEngine.Object.FindObjectOfType<AudioListener>();
                if (listener != null) return listener.transform.position;
                var cam = Camera.main;
                return cam != null ? cam.transform.position : Vector3.zero;
            }
        }

        internal static float Distance(Vector3 at) => Vector3.Distance(Ear, at);

        /// <summary>True at most once per gap seconds for this key, so a busy fight does not stack the same sound.</summary>
        internal static bool Gate(string key, float gap)
        {
            float now = Time.unscaledTime;
            if (lastPlayed.Count > 2000) lastPlayed.Clear();
            if (lastPlayed.TryGetValue(key, out float t) && now - t < gap) return false;
            lastPlayed[key] = now;
            return true;
        }

        private static void MakeVoices()
        {
            if (home != null) return;
            home = new GameObject("BloomAudio");
            UnityEngine.Object.DontDestroyOnLoad(home);
            voices = new AudioSource[Voices];
            voiceLoud = new float[Voices];
            for (int i = 0; i < Voices; i++)
            {
                var g = new GameObject("voice" + i);
                g.transform.SetParent(home.transform, false);
                voices[i] = Setup(g.AddComponent<AudioSource>(), 30f, 1000f);
            }
            home.AddComponent<SwarmAudio>();
        }

        /// <summary>Makes the voice pool and the swarm listener once a mission runs.</summary>
        internal static void Wake()
        {
            if (!GameManager.IsHeadless && Load()) MakeVoices();
        }

        internal static AudioSource Setup(AudioSource a, float near, float far)
        {
            a.playOnAwake = false;
            a.spatialBlend = 1f;
            a.rolloffMode = AudioRolloffMode.Custom;
            a.SetCustomCurve(AudioSourceCurveType.CustomRolloff, Falloff);
            a.minDistance = near;
            a.maxDistance = far;
            a.dopplerLevel = 0.3f;
            a.spread = 30f;
            a.priority = 160;
            a.outputAudioMixerGroup = Mixer;
            if (a.GetComponent<AudioLowPassFilter>() == null) a.gameObject.AddComponent<AudioLowPassFilter>().cutoffFrequency = 22000f;
            return a;
        }

        /// <summary>Low-pass cutoff for a sound d metres away in a range of far: distant sounds lose their high end, as in air.</summary>
        internal static float Muffle(float d, float far) => Mathf.Clamp(22000f * Mathf.Exp(-3.2f * d / Mathf.Max(1f, far)), 900f, 22000f);

        internal static void Muffle(AudioSource a, float d, float far)
        {
            var f = a.GetComponent<AudioLowPassFilter>();
            if (f != null) f.cutoffFrequency = Muffle(d, far);
        }

        // loud near the source, about -11 dB at half range, silent at the far end; the air takes the treble first (Muffle)
        private static readonly AnimationCurve Falloff = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.05f, 0.9f), new Keyframe(0.25f, 0.5f), new Keyframe(0.5f, 0.27f), new Keyframe(0.8f, 0.09f), new Keyframe(1f, 0f));

        /// <summary>Plays a variant of stem at a world position. far = range in metres at which it fades out.</summary>
        internal static AudioSource Play(string stem, Vector3 at, float volume = 1f, float far = 1000f, float pitchSpread = 0.06f)
        {
            if (GameManager.IsHeadless || !Load()) return null;
            float d = Distance(at);
            if (d > far) return null;
            var clip = Pick(stem);
            if (clip == null) return null;
            MakeVoices();
            float loud = volume * (1f - d / far);
            int best = -1;
            float quietest = float.MaxValue;
            for (int i = 0; i < voices.Length; i++)
            {
                var v = voices[i];
                if (v == null) { UnityEngine.Object.Destroy(home); home = null; MakeVoices(); return null; }
                if (!v.isPlaying) { best = i; break; }
                // a voice that is nearly done counts for less
                float left = v.clip != null ? 1f - v.time / Mathf.Max(0.01f, v.clip.length) : 0f;
                float l = voiceLoud[i] * (0.3f + 0.7f * left);
                if (l < quietest) { quietest = l; best = i; }
            }
            if (best < 0 || voices[best].isPlaying && quietest > loud) return null;
            var a = voices[best];
            a.Stop();
            if (a.outputAudioMixerGroup == null) a.outputAudioMixerGroup = Mixer;
            a.transform.position = at;
            a.clip = clip;
            a.volume = Mathf.Clamp01(volume);
            a.pitch = 1f + UnityEngine.Random.Range(-pitchSpread, pitchSpread);
            a.minDistance = far * 0.04f;
            a.maxDistance = far;
            Muffle(a, d, far);
            a.Play();
            voiceLoud[best] = loud;
            return a;
        }

        /// <summary>A looping source that rides on a unit or building. Starts at a random point so neighbours do not pulse together.</summary>
        internal static AudioSource Loop(Transform on, string stem, float volume, float far)
        {
            if (GameManager.IsHeadless || on == null || !Load()) return null;
            var clip = Pick(stem);
            if (clip == null) return null;
            var g = new GameObject("bloom_" + stem);
            g.transform.SetParent(on, false);
            var a = Setup(g.AddComponent<AudioSource>(), far * 0.05f, far);
            a.clip = clip;
            a.loop = true;
            a.volume = volume;
            a.pitch = 1f + UnityEngine.Random.Range(-0.04f, 0.04f);
            a.time = UnityEngine.Random.Range(0f, clip.length * 0.95f);
            Muffle(a, Distance(on.position), far);
            a.Play();
            return a;
        }
    }
}
