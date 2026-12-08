using System.Collections.Generic;
using UnityEngine;

namespace Bootman.Game
{
    /// <summary>
    /// Small synthesized sound effects with a persistent mute switch.
    /// TEMPORARY AUDIO: generated tones stand in for recorded sounds requested in ASSET_REQUESTS.md.
    /// Audio is not affected by Time.timeScale, so effects still play while the patrol is paused for a mini game.
    /// </summary>
    public static class Sfx
    {
        const string MuteKey = "bootman.mute";
        const int Rate = 22050;
        static AudioSource _src;
        static readonly Dictionary<string, AudioClip> Clips = new Dictionary<string, AudioClip>();
        public static int Played { get; private set; }

        public static bool Muted
        {
            get => PlayerPrefs.GetInt(MuteKey, 0) == 1;
            set { PlayerPrefs.SetInt(MuteKey, value ? 1 : 0); PlayerPrefs.Save(); }
        }

        public static void Play(string id, float volume = 1f)
        {
            if (Muted) return;
            if (_src == null)
            {
                var go = new GameObject("Sfx") { hideFlags = HideFlags.HideInHierarchy };
                Object.DontDestroyOnLoad(go);
                _src = go.AddComponent<AudioSource>(); _src.playOnAwake = false; _src.spatialBlend = 0; _src.ignoreListenerPause = true;
            }
            if (!Clips.TryGetValue(id, out var clip) || clip == null) Clips[id] = clip = Make(id);
            if (clip == null) return;
            _src.PlayOneShot(clip, volume); Played++;
        }

        static AudioClip Make(string id)
        {
            float len; System.Func<float, float> f; var rnd = new System.Random(id.GetHashCode());
            float Noise() => (float)(rnd.NextDouble() * 2 - 1);
            float lp = 0;
            switch (id)
            {
                case "throw": len = .28f; f = t => { lp += (Noise() - lp) * .18f; return lp * Mathf.Sin(Mathf.PI * t / .28f) * .9f; }; break;
                case "cup": len = .38f; f = t => Mathf.Sin(2 * Mathf.PI * (190 - 110 * t / .38f) * t) * Mathf.Exp(-t * 11) * .8f + Noise() * Mathf.Exp(-t * 40) * .25f; break;
                case "rim": len = .30f; f = t => (Mathf.Sin(2 * Mathf.PI * 2100 * t) + .6f * Mathf.Sin(2 * Mathf.PI * 3170 * t)) * Mathf.Exp(-t * 22) * .35f; break;
                case "table": len = .14f; f = t => Mathf.Sin(2 * Mathf.PI * 150 * t) * Mathf.Exp(-t * 35) * .7f + Noise() * Mathf.Exp(-t * 90) * .3f; break;
                case "buzzer": len = .7f; f = t => (Mathf.Repeat(t * 165, 1) < .5f ? .22f : -.22f) * Mathf.Clamp01((.7f - t) * 20); break;
                case "cheer": len = .9f; f = t => { lp += (Noise() - lp) * .35f; return lp * Mathf.Sin(Mathf.PI * t / .9f) * .5f + Mathf.Sin(2 * Mathf.PI * (520 + 260 * t) * t) * .12f * Mathf.Exp(-t * 3); }; break;
                case "bat": len = .22f; f = t => (Mathf.Sin(2 * Mathf.PI * 1150 * t) * .5f + Mathf.Sin(2 * Mathf.PI * 310 * t) * .5f) * Mathf.Exp(-t * 38) * .9f + Noise() * Mathf.Exp(-t * 120) * .6f; break;
                case "mitt": len = .12f; f = t => Mathf.Sin(2 * Mathf.PI * 110 * t) * Mathf.Exp(-t * 45) * .8f + Noise() * Mathf.Exp(-t * 70) * .35f; break;
                case "click": len = .05f; f = t => Mathf.Sin(2 * Mathf.PI * 900 * t) * Mathf.Exp(-t * 120) * .5f; break;
                default: return null;
            }
            int n = Mathf.CeilToInt(len * Rate); var data = new float[n];
            for (int i = 0; i < n; i++) data[i] = Mathf.Clamp(f(i / (float)Rate), -1, 1);
            var clip = AudioClip.Create("sfx-" + id, n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
