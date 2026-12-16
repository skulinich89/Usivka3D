using System.Collections.Generic;
using System.Linq;
using Sloboda.Core;
using UnityEngine;

namespace Sloboda.Game
{
    /// <summary>
    /// Plays the clips in Assets/Audio. "grass_0", "grass_1"... are takes of one sound, and the same take is never heard twice running.
    /// </summary>
    public sealed class AudioHub : MonoBehaviour
    {
        public const bool RiverAudioEnabled = false;
        static readonly float ForestMinX = 108f + UsivkaWorld.Shift.x;
        static readonly Vector2 IndoorCenter = UsivkaWorld.ToNew(new Vector2(-18f, -28f));
        static readonly Vector2 RoosterXZ = UsivkaWorld.ToNew(new Vector2(-8f, 15.7f));

        public AudioClip[] clips;
        public float master = .85f, sfx = .85f, music = .3f, steps = .5f, nature = .6f;
        public bool musicOn = true;

        readonly Dictionary<string, AudioClip[]> takes = new();
        readonly Dictionary<AudioClip, float> last = new();
        readonly Dictionary<string, int> lastTake = new();
        readonly AudioSource[] pool = new AudioSource[14];
        AudioSource musicSource, birds, crickets, wind, river, rain;
        int next, foot, song;
        float musicWait = 6, nightingale = 20, wet;
        bool crowed;

        /// <summary>The last footstep played, for tests.</summary>
        public AudioClip LastStep { get; private set; }

        GameModel G => GameRoot.I.Model;

        void Awake()
        {
            foreach (var g in clips.GroupBy(c => Key(c.name))) takes[g.Key] = g.OrderBy(c => c.name).ToArray();
            musicSource = Source(null);
            birds = Source("amb_birds");
            crickets = Source("amb_crickets");
            wind = Source("amb_wind");
            rain = Source("amb_rain");
            river = Source("amb_river");
            for (int i = 0; i < pool.Length; i++)
            {
                var go = new GameObject("Voice");
                go.transform.SetParent(transform);
                var s = pool[i] = go.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.minDistance = 4;
                s.maxDistance = 70;
                s.rolloffMode = AudioRolloffMode.Linear;
                s.dopplerLevel = 0;
            }
        }

        void Start()
        {
            G.Events.Sound += s => Play(s);
            G.Events.QuestTurnedIn += _ => Play("quest", null, .8f);
        }

        static string Key(string clip)
        {
            int i = clip.LastIndexOf('_');
            return i > 0 && int.TryParse(clip[(i + 1)..], out _) ? clip[..i] : clip;
        }

        AudioSource Source(string loop)
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.volume = 0;
            if (loop == null || !takes.TryGetValue(loop, out var c)) return s;
            s.clip = c[0];
            s.loop = true;
            s.time = Random.Range(0, c[0].length * .9f);
            s.Play();
            return s;
        }

        public int Takes(string key) => takes.TryGetValue(key, out var t) ? t.Length : 0;

        AudioClip Take(string key)
        {
            if (!takes.TryGetValue(key, out var t)) return null;
            int i = Random.Range(0, t.Length);
            if (t.Length > 1 && lastTake.TryGetValue(key, out int was) && i == was) i = (i + Random.Range(1, t.Length)) % t.Length;
            lastTake[key] = i;
            return t[i];
        }

        AudioSource Voice(AudioClip clip, float volume, float spread)
        {
            var s = pool[next++ % pool.Length];
            s.Stop();
            s.clip = clip;
            s.pitch = 1 + Random.Range(-spread, spread);
            s.volume = Mathf.Clamp01(volume);
            s.panStereo = 0;
            s.spatialBlend = 0;
            return s;
        }

        public void Play(string key, Vector3? at = null, float volume = 1)
        {
            var clip = Take(key);
            if (!clip || last.TryGetValue(clip, out var t) && Time.unscaledTime - t < .08f) return;
            last[clip] = Time.unscaledTime;
            var s = Voice(clip, master * sfx * volume, key is "bells" or "quest" ? 0 : .05f);
            if (at is { } p)
            {
                s.transform.position = p;
                s.spatialBlend = 1;
            }
            s.Play();
        }

        /// <summary>A step on some ground: grass, dirt, leaves, snow, wood or sand. The player's own when no place is given.</summary>
        public void Step(string ground, bool run, Vector3? at = null)
        {
            var clip = Take("step_" + ground);
            if (!clip) return;
            LastStep = clip;
            var s = Voice(clip, master * steps * Random.Range(.78f, 1) * (run ? 1 : .8f), .07f);
            if (run) s.pitch *= 1.06f;
            if (at is { } p)
            {
                s.transform.position = p;
                s.spatialBlend = 1;
                s.volume = Mathf.Min(1, s.volume * 1.6f);
            }
            else s.panStereo = (foot++ % 2 == 0 ? -1 : 1) * .1f;
            s.Play();
        }

        /// <summary>What is underfoot at a place.</summary>
        public static string GroundAt(Vector3 p, bool snow)
        {
            if (!Physics.Raycast(p + Vector3.up * .5f, Vector3.down, out var hit, 1.5f, ~(1 << 2), QueryTriggerInteraction.Ignore) || hit.collider is not TerrainCollider)
                return hit.collider ? "wood" : snow ? "snow" : "grass";
            if (snow) return "snow";
            var t = GameRoot.I.terrain;
            var d = t.terrainData;
            var q = p - t.transform.position;
            int x = Mathf.Clamp((int)(q.x / d.size.x * d.alphamapWidth), 0, d.alphamapWidth - 1), z = Mathf.Clamp((int)(q.z / d.size.z * d.alphamapHeight), 0, d.alphamapHeight - 1);
            var w = d.GetAlphamaps(x, z, 1, 1);
            int best = 0;
            for (int i = 1; i < w.GetLength(2); i++) if (w[0, 0, i] > w[0, 0, best]) best = i;
            return best switch { 1 => "dirt", 2 => "leaves", 3 => "sand", _ => "grass" };
        }

        public void SetRain(float v) => wet = v;

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            var at = GameRoot.I.player.transform.position;
            float h = G.Clock.Hour;
            var season = G.Clock.Season;
            bool winter = season == Season.Winter, forest = at.x > ForestMinX;
            float day = Mathf.Clamp01(Mathf.Min(h - 4.5f, 20.5f - h)), night = Mathf.Clamp01(Mathf.Max(h - 20, 5 - h));
            // quieter behind walls
            float walls = Mathf.Abs(at.x - IndoorCenter.x) < 3.8f && Mathf.Abs(at.z - IndoorCenter.y) < 3.8f ? .3f : 1f;
            float level = master * nature * walls, dry = 1 - wet * .8f;

            void Fade(AudioSource s, float v) => s.volume = Mathf.MoveTowards(s.volume, v, dt * .25f);
            Fade(birds, winter ? 0 : level * day * dry * (forest ? 1 : .65f) * (season == Season.Autumn ? .45f : 1));
            Fade(crickets, winter || season == Season.Autumn ? 0 : level * night * dry * .8f);
            Fade(wind, level * (.22f + (winter ? .35f : season == Season.Autumn ? .2f : 0) + wet * .25f + (forest ? .1f : 0)));
            Fade(rain, level * wet * .9f);
            float riverTarget = 0f;
#pragma warning disable CS0162
            if (RiverAudioEnabled && !winter)
            {
                riverTarget = level * Mathf.Pow(Mathf.Clamp01(1 - (Mathf.Abs(Land.RiverZ - at.z) - 8) / 32), 2) * .8f;
            }
#pragma warning restore CS0162
            Fade(river, riverTarget);

            // the rooster at first light, and on spring and summer nights a nightingale across the river
            if (h > 5.4f && h < 6.2f)
            {
                if (!crowed)
                {
                    crowed = true;
                    Play("rooster", new Vector3(RoosterXZ.x, UsivkaWorld.GroundY(RoosterXZ.x, RoosterXZ.y) + 1f, RoosterXZ.y), .9f);
                }
            }
            else crowed = false;
            if (night > .5f && wet < .1f && season is Season.Spring or Season.Summer && (nightingale -= dt) < 0)
            {
                nightingale = Random.Range(25, 60f);
                Play("nightingale", at + Quaternion.Euler(0, Random.value * 360, 0) * Vector3.forward * 28 + Vector3.up * 4, .55f * walls);
            }

            // a tune, then a good while of nothing but the village
            musicSource.volume = Mathf.MoveTowards(musicSource.volume, musicOn ? master * music : 0, dt * .5f);
            if (musicSource.isPlaying || (musicWait -= dt) > 0 || Takes("music") == 0) return;
            musicWait = Random.Range(60, 120f);
            musicSource.clip = takes["music"][song++ % takes["music"].Length];
            musicSource.Play();
        }
    }
}
