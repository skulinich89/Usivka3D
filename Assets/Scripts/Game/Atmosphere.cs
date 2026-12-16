using Sloboda.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sloboda.Game
{
    /// <summary>Sun, sky, seasons and weather.</summary>
    public sealed class Atmosphere : MonoBehaviour
    {
        public Light sun;
        public Material sky, particle, puff;
        public TerrainLayer[] summer, winter;
        public Light[] lamps;
        public ParticleSystem[] bees;

        Material skyCopy;
        Terrain terrain;
        TerrainLayer[] summerCopy;
        ParticleSystem rain, snow, hit, feathers;
        float snowCover, gloom, wet, fogginess, flash;
        Color seasonTint;
        bool snowLayers;
        bool terrainLayersSwapped;
        GameModel G => GameRoot.I.Model;

        static readonly Vector2 IndoorCenter = UsivkaWorld.ToNew(new Vector2(-18f, -28f));

        static Color C(int r, int g, int b) => new Color32((byte)r, (byte)g, (byte)b, 255);

        static bool HasValidLayers(TerrainLayer[] layers)
        {
            if (layers == null || layers.Length == 0) return false;
            for (int i = 0; i < layers.Length; i++)
            {
                if (layers[i] == null) return false;
            }
            return true;
        }

        void RestoreTerrainLayers()
        {
            if (terrainLayersSwapped && terrain != null && terrain.terrainData != null && HasValidLayers(summer))
            {
                terrain.terrainData.terrainLayers = summer;
                terrainLayersSwapped = false;
            }
        }

        void Start()
        {
            terrain = GameRoot.I.terrain;
            skyCopy = new Material(sky);
            RenderSettings.skybox = skyCopy;
            if (terrain != null && terrain.terrainData != null && HasValidLayers(summer) && HasValidLayers(winter))
            {
                summerCopy = new TerrainLayer[summer.Length];
                for (int i = 0; i < summer.Length; i++) summerCopy[i] = Instantiate(summer[i]);
                terrain.terrainData.terrainLayers = summerCopy;
                terrainLayersSwapped = true;
            }
            Shader.SetGlobalVector("_SlobodaIndoor", new Vector4(IndoorCenter.x, IndoorCenter.y, 3.75f, 3.75f));
            rain = Fall("Rain", 2600, 1.1f, 22, new Vector3(.03f, 1.1f, 1), C(190, 205, 220) * new Color(1, 1, 1, .5f), particle, true);
            snow = Fall("Snow", 700, 7, 2.2f, Vector3.one * .07f, new Color(1, 1, 1, .9f), puff, false);
            hit = Burst("Hit", C(150, 24, 20), .09f, 2.2f);
            feathers = Burst("Feathers", C(240, 230, 210), .16f, 1.2f);
            G.Clock.SeasonChanged += _ => Season(false);
            Season(true);
            Snap();
        }

        void OnDisable()
        {
            RestoreTerrainLayers();
        }

        void OnApplicationQuit()
        {
            RestoreTerrainLayers();
        }

        void OnDestroy()
        {
            // the terrain asset is shared with the editor, so put its own layers back
            RestoreTerrainLayers();
            Shader.SetGlobalFloat("_SlobodaSnow", 0);
            Shader.SetGlobalFloat("_SlobodaNight", 0);
        }

        static Color TintOf(Season s) => s switch
        {
            Core.Season.Spring => new Color(.36f, .66f, .22f, .25f),
            Core.Season.Autumn => new Color(.80f, .40f, .08f, .85f),
            Core.Season.Winter => new Color(.42f, .36f, .28f, .8f),
            _ => new Color(.30f, .52f, .16f, .12f),
        };

        void Season(bool now)
        {
            var s = G.Clock.Season;
            if (now) seasonTint = TintOf(s);
            if (summerCopy != null && summerCopy.Length > 0 && summerCopy[0] != null)
            {
                summerCopy[0].diffuseRemapMax = s switch
                {
                    Core.Season.Spring => new Color(.56f, .78f, .32f),
                    Core.Season.Autumn => new Color(.80f, .66f, .34f),
                    _ => new Color(.52f, .70f, .30f),
                };
            }
            bool w = s == Core.Season.Winter;
            if (w != snowLayers && terrainLayersSwapped && terrain != null && terrain.terrainData != null && HasValidLayers(winter) && HasValidLayers(summerCopy))
            {
                terrain.terrainData.terrainLayers = w ? winter : summerCopy;
            }
            snowLayers = w;
            if (terrain != null)
            {
                terrain.drawTreesAndFoliage = !w;
                terrain.detailObjectDensity = w ? 0 : s == Core.Season.Autumn ? .75f : 1;
            }
        }

        /// <summary>Jump straight to the current season and weather instead of fading.</summary>
        public void Snap() { for (int i = 0; i < 60; i++) Step(.5f); }

        void Update()
        {
            if (!GameRoot.I.Paused) Step(Time.deltaTime);
            var cam = GameRoot.I.player.cam.transform.position;
            rain.transform.position = cam + Vector3.up * 14;
            snow.transform.position = cam + Vector3.up * 9;
        }

        void Step(float dt)
        {
            var kind = G.Weather.Kind;
            bool winter = G.Clock.Season == Core.Season.Winter;
            float To(float v, float target, float rate) => Mathf.MoveTowards(v, target, dt * rate);
            snowCover = To(snowCover, winter ? 1 : 0, .25f);
            gloom = To(gloom, kind is WeatherKind.Rain or WeatherKind.Snow ? 1 : kind == WeatherKind.Cloudy ? .6f : kind == WeatherKind.Fog ? .5f : 0, .12f);
            fogginess = To(fogginess, kind == WeatherKind.Fog ? 1 : kind is WeatherKind.Rain or WeatherKind.Snow ? .25f : 0, .12f);
            wet = To(wet, kind == WeatherKind.Rain ? 1 : 0, .2f);
            seasonTint = Color.Lerp(seasonTint, TintOf(G.Clock.Season), dt * .8f);
            Emit(rain, kind == WeatherKind.Rain);
            Emit(snow, kind == WeatherKind.Snow);
            if (GameRoot.I.sound) GameRoot.I.sound.SetRain(wet);
            if (bees != null) foreach (var b in bees) if (b) Emit(b, !winter && !G.Clock.IsNight);

            float hour = G.Clock.Hour;
            // sun up 5:30–20:30
            float day = (hour - 5.5f) / 15f;
            float height = Mathf.Sin(day * Mathf.PI); // <0 at night
            float light = Mathf.Clamp01(height * 4f + .12f), night = Mathf.Clamp01(-height * 6 + .25f);
            float warm = Mathf.Clamp01(1 - Mathf.Abs(height) * 2.4f);

            if (height > 0)
            {
                sun.transform.rotation = Quaternion.Euler(Mathf.Max(8, height * 58), 205 + (day - .5f) * 150, 0);
                sun.color = Color.Lerp(C(255, 236, 206), C(255, 158, 88), warm);
                sun.intensity = Mathf.Lerp(0, 2.1f, light) * (1 - gloom * .65f);
            }
            else
            {
                sun.transform.rotation = Quaternion.Euler(42, 150, 0);
                sun.color = C(130, 165, 235);
                sun.intensity = Mathf.Clamp01(-height * 4) * .95f * (1 - gloom * .5f);
            }
            sun.shadowStrength = 1 - gloom * .5f;

            Color Mix(Color d, Color dusk, Color n) => Color.Lerp(Color.Lerp(n, d, light), dusk, warm * (height > -.15f ? .75f : 0) * (1 - gloom));
            var top = Mix(C(64, 128, 208), C(78, 92, 150), C(13, 22, 52));
            var horizon = Mix(C(196, 218, 234), C(244, 168, 112), C(38, 52, 92));
            var grey = Color.Lerp(C(20, 24, 34), C(158, 166, 174), light);
            top = Color.Lerp(top, grey * .9f, gloom * .8f);
            horizon = Color.Lerp(horizon, grey, gloom * .8f);
            skyCopy.SetColor("_Top", top);
            skyCopy.SetColor("_Horizon", horizon);
            skyCopy.SetColor("_Ground", horizon * .7f);
            skyCopy.SetColor("_CloudColor", Color.Lerp(Mix(Color.white, C(255, 190, 140), C(40, 48, 72)), grey * 1.1f, gloom * .7f));
            skyCopy.SetColor("_CloudDark", Color.Lerp(Mix(C(160, 174, 198), C(150, 108, 112), C(20, 26, 44)), grey * .7f, gloom * .7f));
            skyCopy.SetFloat("_Cover", Mathf.Lerp(.42f, .8f, gloom));
            skyCopy.SetColor("_SunColor", (height > 0 ? Color.Lerp(new Color(2, 1.8f, 1.4f), new Color(2.4f, 1.2f, .5f), warm) : new Color(.5f, .6f, .9f)) * (1 - gloom));
            skyCopy.SetFloat("_Stars", night * (1 - gloom));

            // a full moon keeps nights readable
            float amb = Mathf.Lerp(.30f, 1, light) + warm * .9f * (1 - gloom);
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = Color.Lerp(C(120, 146, 214), C(150, 178, 214), light) * (amb * .5f + .5f);
            RenderSettings.ambientEquatorColor = Color.Lerp(C(98, 116, 168), C(150, 150, 134), light) * (amb * .5f + .5f);
            RenderSettings.ambientGroundColor = Color.Lerp(C(60, 66, 92), C(92, 84, 62), light);
            RenderSettings.reflectionIntensity = Mathf.Lerp(.15f, .7f, light);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = Mathf.Lerp(.0052f, .026f, fogginess);
            RenderSettings.fogColor = Color.Lerp(horizon, grey, fogginess * .6f);

            Shader.SetGlobalFloat("_SlobodaSnow", snowCover);
            Shader.SetGlobalFloat("_SlobodaNight", night);
            Shader.SetGlobalFloat("_SlobodaGust", kind == WeatherKind.Rain ? 1 : 0);
            Shader.SetGlobalColor("_SlobodaSeason", seasonTint);
            if (lamps != null)
                foreach (var l in lamps)
                    if (l) { l.enabled = night > .05f; l.intensity = night * (6 + Mathf.PerlinNoise(Time.time * 5, l.transform.position.x) * 2); }
        }

        static void Emit(ParticleSystem p, bool on)
        {
            var e = p.emission;
            e.enabled = on;
        }

        ParticleSystem Make(string n, Color c, Material mat, int max)
        {
            var go = new GameObject(n) { layer = 2 };
            go.transform.SetParent(transform);
            var p = go.AddComponent<ParticleSystem>();
            p.Stop();
            var m = p.main;
            m.simulationSpace = ParticleSystemSimulationSpace.World;
            m.startColor = c;
            m.maxParticles = max;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            return p;
        }

        ParticleSystem Fall(string n, float rate, float life, float speed, Vector3 size, Color c, Material mat, bool streak)
        {
            var p = Make(n, c, mat, 6000);
            var m = p.main;
            m.startLifetime = life;
            m.startSpeed = 0;
            m.startSize3D = true;
            m.startSizeX = size.x; m.startSizeY = size.y; m.startSizeZ = size.z;
            var e = p.emission; e.rateOverTime = rate; e.enabled = false;
            var s = p.shape; s.shapeType = ParticleSystemShapeType.Box; s.scale = new Vector3(34, 1, 34);
            var v = p.velocityOverLifetime; v.enabled = true; v.space = ParticleSystemSimulationSpace.World;
            v.y = new ParticleSystem.MinMaxCurve(-speed); v.x = new ParticleSystem.MinMaxCurve(streak ? 1.5f : .6f); v.z = new ParticleSystem.MinMaxCurve(0f);
            if (!streak) { var no = p.noise; no.enabled = true; no.strength = .5f; no.frequency = .4f; }
            else p.GetComponent<ParticleSystemRenderer>().renderMode = ParticleSystemRenderMode.VerticalBillboard;
            p.Play();
            return p;
        }

        ParticleSystem Burst(string n, Color c, float size, float speed)
        {
            var p = Make(n, c, puff, 200);
            var m = p.main;
            m.startLifetime = .6f; m.startSpeed = speed; m.startSize = size; m.gravityModifier = .7f; m.loop = false; m.playOnAwake = false;
            var e = p.emission; e.enabled = false;
            var s = p.shape; s.shapeType = ParticleSystemShapeType.Sphere; s.radius = .1f;
            return p;
        }

        public void Blood(Vector3 at) { hit.transform.position = at; hit.Emit(14); }
        public void Feathers(Vector3 at) { feathers.transform.position = at + Vector3.up * .3f; feathers.Emit(26); }
    }
}
