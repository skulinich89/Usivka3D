using System.Collections.Generic;
using System.IO;
using System.Linq;
using Sloboda.Core;
using Sloboda.Game;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace Sloboda.EditorTools
{
    /// <summary>Generates the whole game scene from code: Tools > Sloboda > Rebuild All.</summary>
    public static class WorldBuilder
    {
        const string Gen = "Assets/Generated", ScenePath = "Assets/Scenes/Sloboda.unity";
        static System.Random rng;
        static MeshBank bank;
        static Transform village, farm, forest, people, wild, ground;
        static Terrain terrain;
        static readonly List<Light> lamps = new();
        static Material particle;

        static float F(float a, float b) => a + (b - a) * (float)rng.NextDouble();
        static Vector3 V(float x, float y, float z) => new(x, y, z);

        [MenuItem("Tools/Sloboda/Rebuild All")]
        public static void RebuildAll()
        {
#pragma warning disable CS0162
#if !USIVKA_ALLOW_LEGACY_TOOLS
            EditorUtility.DisplayDialog("Заблоковано (D05D-1)",
                "Цей інструмент може знищити D04/D05A. Деталі: D05D1_Safeguards_Report.md",
                "OK");
            return;
#endif
            rng = new System.Random(2026);
            lamps.Clear();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Directory.CreateDirectory(Gen + "/Prefabs");
            Directory.CreateDirectory("Assets/Scenes");
            AssetDatabase.DeleteAsset(Gen + "/Meshes.asset");
            bank = ScriptableObject.CreateInstance<MeshBank>();
            AssetDatabase.CreateAsset(bank, Gen + "/Meshes.asset");
            particle = AssetDatabase.LoadAssetAtPath<Material>(Mats.Dir + "/Particle.mat");
            if (!particle) { Directory.CreateDirectory(Mats.Dir); particle = new Material(Shader.Find("Sloboda/Particle")); AssetDatabase.CreateAsset(particle, Mats.Dir + "/Particle.mat"); }

            ItemModels.Icons();
            Pipeline();
            Transform Group(string n) => new GameObject(n).transform;
            ground = Group("Ground"); village = Group("Village"); farm = Group("Farm"); forest = Group("Forest"); people = Group("People"); wild = Group("Wild");
            Ground();
            River();
            Houses();
            Centre();
            FarmYard();
            NewBuildings();
            Forest();
            Bounds();
            Physics.SyncTransforms();
            Navigation();
            var systems = Systems(out var root);
            Villagers();
            Wildlife();
            Doors();

            BankMeshes(Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Include).Select(m => m.sharedMesh));
            BankMeshes(Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Include).Select(m => m.sharedMesh));
            EditorUtility.SetDirty(root);
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
            Debug.Log("SLOBODA world built");
#pragma warning restore CS0162
        }

        [MenuItem("Tools/Sloboda/Build Windows Player")]
        public static void BuildPlayer()
        {
            PlayerSettings.companyName = "Sloboda";
            PlayerSettings.productName = "Козацька Усівка";
            PlayerSettings.defaultScreenWidth = 1920;
            PlayerSettings.defaultScreenHeight = 1080;
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.runInBackground = true;
            PlayerSettings.resizableWindow = true;
            var r = BuildPipeline.BuildPlayer(new[] { ScenePath }, "Build/Sloboda.exe", BuildTarget.StandaloneWindows64, BuildOptions.None);
            Debug.Log($"SLOBODA build {r.summary.result}, {r.summary.totalErrors} errors, {r.summary.totalSize / 1048576} MB");
            if (Application.isBatchMode && r.summary.result != BuildResult.Succeeded) EditorApplication.Exit(1);
        }

        public static void RebuildAndBuild()
        {
#pragma warning disable CS0162
#if !USIVKA_ALLOW_LEGACY_TOOLS
            EditorUtility.DisplayDialog("Заблоковано (D05D-1)",
                "Цей інструмент може знищити D04/D05A. Деталі: D05D1_Safeguards_Report.md",
                "OK");
            return;
#endif
            RebuildAll();
            BuildPlayer();
#pragma warning restore CS0162
        }

        static void BankMeshes(IEnumerable<Mesh> meshes)
        {
            foreach (var m in meshes.Where(m => m && !AssetDatabase.Contains(m)).Distinct().ToList()) AssetDatabase.AddObjectToAsset(m, bank);
        }

        static GameObject Prefab(GameObject go, string name)
        {
            go.name = name;
            BankMeshes(go.GetComponentsInChildren<MeshFilter>().Select(m => m.sharedMesh));
            var p = PrefabUtility.SaveAsPrefabAsset(go, $"{Gen}/Prefabs/{name}.prefab");
            Object.DestroyImmediate(go);
            return p;
        }

        // ------------------------------------------------------------------ helpers

        static float Y(float x, float z) => Land.Height(x, z);

        static GameObject Put(GameObject go, Transform parent, float x, float z, float yaw = 0, float dy = 0)
        {
            go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(V(x, Y(x, z) + dy, z), Quaternion.Euler(0, yaw, 0));
            return go;
        }

        static BoxCollider Solid(GameObject go, Vector3 c, Vector3 size, bool trigger = false)
        {
            var b = go.AddComponent<BoxCollider>();
            b.center = c;
            b.size = size;
            b.isTrigger = trigger;
            return b;
        }

        static StationView Station(GameObject go, StationKind kind, Transform[] parts = null, string title = null, string item = null)
        {
            var s = go.AddComponent<StationView>();
            s.kind = kind;
            s.parts = parts ?? new Transform[0];
            s.title = title;
            s.item = item;
            return s;
        }

        static void Lamp(Vector3 p, float range = 9, bool always = false)
        {
            var l = new GameObject("Lamp").AddComponent<Light>();
            l.transform.SetParent(village);
            l.transform.position = p + Vector3.up * Y(p.x, p.z);
            l.type = LightType.Point;
            l.color = Mats.Rgb(255, 176, 96);
            l.range = range;
            l.intensity = always ? 7 : 0;
            l.shadows = LightShadows.None;
            if (!always) lamps.Add(l);
        }

        static ParticleSystem Emitter(string name, Transform parent, Vector3 local, Color a, Color b, float rate, float life, float speed, float size, float grow, float radius)
        {
            var go = new GameObject(name) { layer = 2 };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local;
            go.transform.localRotation = Quaternion.Euler(-90, 0, 0);
            var p = go.AddComponent<ParticleSystem>();
            var m = p.main;
            m.startLifetime = life; m.startSpeed = speed; m.startSize = size; m.startColor = new ParticleSystem.MinMaxGradient(a, b); m.maxParticles = 200; m.prewarm = true;
            m.simulationSpace = ParticleSystemSimulationSpace.World;
            var e = p.emission; e.rateOverTime = rate;
            var s = p.shape; s.shapeType = ParticleSystemShapeType.Cone; s.angle = 8; s.radius = radius;
            var c = p.colorOverLifetime; c.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) }, new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, .15f), new GradientAlphaKey(0, 1) });
            c.color = g;
            var z = p.sizeOverLifetime; z.enabled = true; z.size = new ParticleSystem.MinMaxCurve(1, AnimationCurve.Linear(0, 1, 1, grow));
            var f = p.forceOverLifetime; f.enabled = grow > 1; f.space = ParticleSystemSimulationSpace.World; f.x = new ParticleSystem.MinMaxCurve(.25f);
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = particle;
            r.shadowCastingMode = ShadowCastingMode.Off;
            return p;
        }

        // ------------------------------------------------------------------ ground

        static TerrainLayer Layer(string name, Texture2D diffuse, Texture2D normal, float size, Color tint, float bump = 1)
        {
            var p = $"{Gen}/{name}.terrainlayer";
            var l = AssetDatabase.LoadAssetAtPath<TerrainLayer>(p);
            if (!l) { l = new TerrainLayer(); AssetDatabase.CreateAsset(l, p); }
            l.diffuseTexture = diffuse;
            l.normalMapTexture = normal;
            l.normalScale = bump;
            l.tileSize = Vector2.one * size;
            l.diffuseRemapMin = Vector4.zero;
            l.diffuseRemapMax = tint;
            l.smoothness = 0;
            EditorUtility.SetDirty(l);
            return l;
        }

        static Texture2D SnowTexture()
        {
            const string path = Gen + "/Snow.png";
            const int n = 512;
            var t = new Texture2D(n, n, TextureFormat.RGB24, false);
            float Tile(float x, float y, float f)
            {
                // blend four offset copies so the noise repeats seamlessly
                float u = x / n, v = y / n;
                float N(float a, float b) => Mathf.PerlinNoise(a * f + 3, b * f + 5);
                return Mathf.Lerp(Mathf.Lerp(N(u, v), N(u + 1, v), 1 - u), Mathf.Lerp(N(u, v + 1), N(u + 1, v + 1), 1 - u), 1 - v);
            }
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float a = Tile(x, y, 4) * .6f + Tile(x, y, 17) * .3f + Tile(x, y, 60) * .1f, s = .93f + .12f * (a - .5f);
                t.SetPixel(x, y, new Color(s * .965f, s * .985f, s * 1.01f));
            }
            File.WriteAllBytes(path, t.EncodeToPNG());
            Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(path);
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static readonly (string crop, float x, float z)[] fields =
        {
            ("alfalfa", -42, 14), ("wheat", -42, -6), ("oats", -42, 4), ("barley", -57, -6), ("hemp", -57, 4), ("sunflower", -72, -6), ("poppy", -72, 4), ("millet", -57, 14),
        };
        const float FieldW = 11, FieldD = 7.4f;

        // yard centre, width, depth, gate width (fence); houses stand inside
        static readonly (float x, float z, float w, float d, float gate)[] yards =
        {
            (-18, -26.5f, 13.5f, 13.5f, 2.8f), (-36, -20.5f, 12.5f, 12.5f, 2.6f), (-26, 25.5f, 12.5f, 12.5f, 2.6f), (36, -32, 15.5f, 14.5f, 2.8f), (-14, -43.5f, 12.5f, 12.5f, 2.6f),
            (26, 21.5f, 12.5f, 12.5f, 2.6f), (136, -24.5f, 12.5f, 12.5f, 2.6f), (32, -9.5f, 22, 19, 3.2f), (56, -26.5f, 13.5f, 13.5f, 2.6f),
        };
        // x, z, half width, half depth of things grass should not grow through
        static readonly (float x, float z, float hw, float hd)[] bare =
        {
            (-18, -28, 4.6f, 4.6f), (-36, -22, 4.3f, 3.7f), (-26, 24, 4.3f, 3.7f), (36, -34, 5.4f, 4), (-14, -45, 4.3f, 3.7f), (26, 20, 4.3f, 3.7f), (136, -26, 4, 3.4f), (30, -11, 3.5f, 5.5f),
            (56, -28, 4.3f, 3.7f), (-25, -2, 5, 4.2f), (-8, 8.5f, 2.6f, 2.2f), (11.5f, -8, 2.3f, 4), (-4.5f, 5.5f, 2, 1.2f), (4.5f, 6, 2.6f, 1.8f), (-14.2f, 5, 2.3f, 1.9f), (39.5f, -11.5f, 1.8f, 1.8f),
            (24.5f, -5.5f, 3, 1.3f), (-38, -34, 1.6f, 1.6f), (-74, 18, 2.7f, 2.7f), (-28, -36, 2.2f, 2.2f),
        };

        static float Inside(float x, float z, float cx, float cz, float hw, float hd, float soft) =>
            Mathf.Clamp01(1 - Mathf.Max(Mathf.Abs(x - cx) - hw, Mathf.Abs(z - cz) - hd) / soft);

        static void Ground()
        {
            foreach (var old in new[] { "Terrain.asset", "TerrainLit.mat" }) AssetDatabase.DeleteAsset($"{Gen}/{old}");
            const int res = 1025;
            var td = new TerrainData { heightmapResolution = res, alphamapResolution = 2048, size = V(Land.Size, Land.Range, Land.Size) };
            AssetDatabase.CreateAsset(td, Gen + "/Terrain.asset");
            var hm = new float[res, res];
            for (int z = 0; z < res; z++)
            for (int x = 0; x < res; x++)
                hm[z, x] = Mathf.Clamp01((Land.Height(Land.MinX + x / (res - 1f) * Land.Size, Land.MinZ + z / (res - 1f) * Land.Size) - Land.Base) / Land.Range);
            td.SetHeights(0, 0, hm);

            Texture2D D(string t) => Mats.Load(t + "_diff", false);
            Texture2D N(string t) => Mats.Load(t + "_nor", true);
            var snow = SnowTexture();
            summer = new[]
            {
                Layer("Grass", D("leafy_grass"), N("leafy_grass"), 3.5f, new Color(.52f, .70f, .30f)), Layer("Path", D("brown_mud_dry"), N("brown_mud_dry"), 3, new Color(1.5f, 1.12f, .76f)),
                Layer("Woods", D("brown_mud_leaves_01"), N("brown_mud_leaves_01"), 4, new Color(.75f, .72f, .55f)), Layer("Sand", D("sand_01"), N("sand_01"), 4, new Color(1.0f, .92f, .75f)),
            };
            winter = new[]
            {
                Layer("SnowGrass", snow, N("snow_02"), 6, Color.white, .5f), Layer("SnowPath", snow, N("brown_mud_dry"), 3, new Color(.80f, .78f, .78f), .8f),
                Layer("SnowWoods", snow, N("snow_02"), 5, new Color(.94f, .95f, 1), .5f), Layer("SnowSand", snow, N("sand_01"), 4, new Color(.9f, .91f, .95f), .5f),
            };
            td.terrainLayers = summer;

            const int ar = 2048;
            var am = new float[ar, ar, 4];
            for (int z = 0; z < ar; z++)
            for (int x = 0; x < ar; x++)
            {
                float wx = Land.MinX + (x + .5f) / ar * Land.Size, wz = Land.MinZ + (z + .5f) / ar * Land.Size;
                float n = Mathf.PerlinNoise(wx * .7f + 500, wz * .7f + 500) - .5f, n2 = Mathf.PerlinNoise(wx * .06f + 500, wz * .06f + 500);
                float path = 0;
                if (wx > -100 && wx < 320 && wz < 45 && wz > -330)
                {
                    path = Mathf.Clamp01(1.25f - (Land.PathDistance(wx, wz) - 1.0f + n * 1.1f) / .9f);
                    foreach (var b in bare) path = Mathf.Max(path, Inside(wx, wz, b.x, b.z, b.hw, b.hd, .9f + n));
                    foreach (var f in fields) path = Mathf.Max(path, Inside(wx, wz, f.x, f.z, FieldW / 2, FieldD / 2, .5f));
                    path = Mathf.Max(path, .55f * Inside(wx, wz, -24.5f, 6, 5.8f, 5.8f, .8f), .65f * Inside(wx, wz, -8, 15.7f, 5.2f, 5.2f, .6f), Inside(wx, wz, 0, 4, 6 + n * 2, 5 + n * 2, 2));
                    path = Mathf.Max(path, 1.2f - Vector2.Distance(new(wx, wz), new(Land.Camp.x, Land.Camp.z)) / 7 + n);
                }
                path = Mathf.Clamp01(path);
                float d = Mathf.Abs(wz + Mathf.Sin(wx * .03f) * .8f - Land.RiverZ);
                float sand = Mathf.Clamp01((10.2f + n * 2 - d) / 1.6f) * (1 - path);
                float woods = Mathf.Clamp01((wx - 108) / 18) * Mathf.Clamp01((24 - wz) / 10) * Mathf.Clamp01(n2 * 2.2f - .35f) * (1 - path) * (1 - sand);
                // under the far trees too
                woods = Mathf.Max(woods, Mathf.Clamp01((Mathf.Max(-105 - wx, -340 - wz) + n2 * 20) / 20) * Mathf.Clamp01(n2 * 1.6f - .3f) * (1 - path) * (1 - sand));
                am[z, x, 1] = path;
                am[z, x, 2] = woods;
                am[z, x, 3] = sand;
                am[z, x, 0] = Mathf.Max(0, 1 - path - woods - sand);
            }
            td.SetAlphamaps(0, 0, am);

            // grass
            GameObject Tuft(GameObject go, string n) { go.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off; return Prefab(go, n); }
            DetailPrototype Proto(GameObject p, float min, float max) => new()
            {
                usePrototypeMesh = true, prototype = p, useInstancing = true, renderMode = DetailRenderMode.VertexLit, minWidth = min, maxWidth = max, minHeight = min, maxHeight = max * 1.1f,
                healthyColor = Color.white, dryColor = Color.white, noiseSpread = .2f, density = 1,
            };
            td.SetDetailResolution(1024, 64);
            td.SetDetailScatterMode(DetailScatterMode.InstanceCountMode);
            td.detailPrototypes = new[]
            {
                Proto(Tuft(Props.GrassTuft(1), "Tuft1"), .8f, 1.3f), Proto(Tuft(Props.GrassTuft(2), "Tuft2"), .7f, 1.5f),
                Proto(Tuft(Props.FlowerTuft(3, new Color(.75f, .55f, .05f)), "Flower1"), .8f, 1.2f), Proto(Tuft(Props.FlowerTuft(4, new Color(.42f, .24f, .62f)), "Flower2"), .8f, 1.2f), Proto(Tuft(Props.FlowerTuft(5, new Color(.8f, .78f, .72f)), "Flower3"), .8f, 1.2f),
            };
            const int dr = 1024;
            var maps = new int[5][,];
            for (int i = 0; i < 5; i++) maps[i] = new int[dr, dr];
            for (int z = 0; z < dr; z++)
            for (int x = 0; x < dr; x++)
            {
                int ax = x * ar / dr, az = z * ar / dr;
                float g = Mathf.Min(am[az, ax, 0], am[az + 1, ax + 1, 0]) + am[az, ax, 2] * .3f;
                if (g < .35f) continue;
                float wx = Land.MinX + (x + .5f) / dr * Land.Size, wz = Land.MinZ + (z + .5f) / dr * Land.Size;
                if (Land.Height(wx, wz) < Land.WaterY + .3f) continue;
                float clump = Mathf.PerlinNoise(wx * .11f + 40, wz * .11f + 90);
                // mown short on the paths' edges and in yards
                bool yard = yards.Any(a => Mathf.Abs(wx - a.x) < a.w / 2 && Mathf.Abs(wz - a.z) < a.d / 2);
                float want = g * (yard ? .7f : .7f + clump * 1.5f);
                maps[0][z, x] = Mathf.FloorToInt(want + F(0, 1));
                maps[1][z, x] = Mathf.FloorToInt(want * .6f + F(0, 1));
                if (clump > .55f) for (int i = 0; i < 3; i++) if (Mathf.PerlinNoise(wx * .05f + 70 * i, wz * .05f + 20) > .58f && F(0, 1) < .35f) maps[2 + i][z, x] = 1;
            }
            for (int i = 0; i < 5; i++) td.SetDetailLayer(0, 0, i, maps[i]);

            var t = Terrain.CreateTerrainGameObject(td);
            t.name = "Terrain";
            t.transform.SetParent(ground);
            t.transform.position = V(Land.MinX, Land.Base, Land.MinZ);
            terrain = t.GetComponent<Terrain>();
            terrain.heightmapPixelError = 4;
            terrain.basemapDistance = 220;
            terrain.drawInstanced = true;
            terrain.detailObjectDistance = 75;
            terrain.shadowCastingMode = ShadowCastingMode.On;
            var mat = new Material(Shader.Find("Universal Render Pipeline/Terrain/Lit"));
            AssetDatabase.CreateAsset(mat, Gen + "/TerrainLit.mat");
            terrain.materialTemplate = mat;
        }
        static TerrainLayer[] summer, winter;

        static void River()
        {
            var path = Mats.Dir + "/Water.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) { m = new Material(Shader.Find("Sloboda/Water")); AssetDatabase.CreateAsset(m, path); }
            var k = new MeshKit();
            k.Use(m);
            for (int i = 0; i < 24; i++) k.Quad(V(Land.MinX + i * 30, 0, Land.RiverZ - 13), V(Land.MinX + i * 30 + 30, 0, Land.RiverZ - 13), V(Land.MinX + i * 30 + 30, 0, Land.RiverZ + 13), V(Land.MinX + i * 30, 0, Land.RiverZ + 13), Vector3.up);
            var go = k.ToObject("River", ground);
            go.transform.position = Vector3.up * Land.WaterY;
            go.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            go.layer = 4;
            var zone = new GameObject("FishingWater");
            zone.transform.SetParent(ground);
            zone.transform.position = V(110, Land.WaterY - .2f, Land.RiverZ + 2);
            Solid(zone, Vector3.zero, V(420, .5f, 16), true);
            Station(zone, StationKind.Fishing);

            var pier = Put(Props.Pier(), village, 0, 37.2f);
            pier.transform.position = V(0, 0, 37.2f);
            Solid(pier, V(0, .32f, 3.1f), V(3.2f, .16f, 8.4f));
            Solid(pier, V(0, .1f, -1.2f), V(3, .3f, .6f));
            Solid(pier, V(-1, .7f, 6.2f), V(.6f, .8f, .6f));
            // reeds along the bank
            for (int i = 0; i < 90; i++)
            {
                float x = F(-95, 315);
                if (Mathf.Abs(x) < 5) continue;
                float z = Land.RiverZ - Mathf.Sin(x * .03f) * .8f - F(6.8f, 8f);
                var r = Figures.Plant("TallGrass", null, F(1.1f, 1.9f), false, new Color(.5f, .8f, .4f), new Color(.22f, .36f, .08f, .8f));
                Put(r, ground, x, z, F(0, 360), -.1f);
            }
        }

        static void Bounds()
        {
            var b = Land.Bounds;
            void Wall(float x0, float x1, float z0, float z1)
            {
                var g = new GameObject("Edge") { layer = 2 };
                g.transform.SetParent(ground);
                g.transform.position = V((x0 + x1) / 2, 5, (z0 + z1) / 2);
                Solid(g, Vector3.zero, V(x1 - x0, 40, z1 - z0));
            }
            Wall(b.xMin - 1, b.xMin, b.yMin, b.yMax); Wall(b.xMax, b.xMax + 1, b.yMin, b.yMax); Wall(b.xMin, b.xMax, b.yMin - 1, b.yMin);
            Wall(b.xMin, -1.75f, 39, 39.6f); Wall(1.75f, b.xMax, 39, 39.6f);
            Wall(-1.95f, -1.55f, 37.4f, 45); Wall(1.55f, 1.95f, 37.4f, 45); Wall(-1.8f, 1.8f, 44.3f, 44.8f);
        }

        // ------------------------------------------------------------------ village

        static Mesh[] wattles;
        static Material[] wattleMats;

        static void Fence(Transform parent, Vector3 a, Vector3 b)
        {
            if (wattles == null || !wattles[0])
            {
                wattles = new Mesh[3];
                for (int i = 0; i < 3; i++)
                {
                    var k = new MeshKit();
                    k.Use(Mats.WoodDark); k.Use(Mats.Wicker); k.Use(Mats.Clay); // keep the material order the same in all three
                    Buildings.Wattle(k, Vector3.zero, V(1.5f, 0, 0), 11 + i * 7);
                    var g = k.ToObject("Wattle" + i);
                    wattles[i] = g.GetComponent<MeshFilter>().sharedMesh;
                    wattleMats = g.GetComponent<MeshRenderer>().sharedMaterials;
                    Object.DestroyImmediate(g);
                }
            }
            var dir = b - a;
            float len = dir.magnitude;
            int n = Mathf.Max(1, Mathf.RoundToInt(len / 1.5f));
            var side = new GameObject("Fence");
            side.transform.SetParent(parent);
            side.transform.SetPositionAndRotation(V(a.x, Y(a.x, a.z), a.z), Quaternion.FromToRotation(Vector3.right, dir / len));
            for (int i = 0; i < n; i++)
            {
                var s = new GameObject("Wattle");
                s.transform.SetParent(side.transform, false);
                s.transform.localPosition = V(i * len / n, 0, 0);
                s.transform.localScale = V(len / n / 1.5f, 1, 1);
                s.AddComponent<MeshFilter>().sharedMesh = wattles[rng.Next(3)];
                s.AddComponent<MeshRenderer>().sharedMaterials = wattleMats;
            }
            Solid(side, V(len / 2, .8f, 0), V(len, 1.9f, .22f));
        }

        static void Yard((float x, float z, float w, float d, float gate) y)
        {
            float l = y.x - y.w / 2, r = y.x + y.w / 2, b = y.z - y.d / 2, f = y.z + y.d / 2;
            Fence(village, V(l, 0, b), V(r, 0, b));
            Fence(village, V(l, 0, b), V(l, 0, f));
            Fence(village, V(r, 0, b), V(r, 0, f));
            Fence(village, V(l, 0, f), V(y.x - y.gate / 2, 0, f));
            Fence(village, V(y.x + y.gate / 2, 0, f), V(r, 0, f));
        }

        static readonly Dictionary<string, GameObject> homes = new();

        static void House(string owner, float x, float z, float w, float h, float d, bool ornament, bool shingles = false)
        {
            var go = Put(Buildings.Hata("Hata " + owner, w, h, d, ornament, shingles), village, x, z);
            Solid(go, V(0, h / 2, 0), V(w + .1f, h + 1, d + .1f));
            Solid(go, V(0, .1f, 0), V(w + .84f, .7f, d + .84f));
            float rh = Mathf.Min(w, d) * .48f;
            Emitter("Smoke", go.transform, V(w * .2f, h + rh * .55f + 1.9f, -d * .12f), new Color(.8f, .8f, .8f, .22f), new Color(.6f, .6f, .6f, .16f), 5, 6, .7f, .35f, 5, .1f);
            var door = new GameObject("Door");
            door.transform.SetParent(go.transform, false);
            Solid(door, V(0, 1.4f, d / 2 + .25f), V(1.3f, 2.2f, .5f));
            homes[owner] = door;
        }

        static void Houses()
        {
            homes.Clear();
            foreach (var y in yards) Yard(y);
            House(Npc.Hrytsko, -36, -22, 7.2f, 2.9f, 6, true);
            House(Npc.Vivdia, -26, 24, 7.2f, 2.9f, 6, true);
            House(Npc.Yarema, 36, -34, 9.4f, 3.3f, 6.6f, false, true);
            House(Npc.Yaryna, -14, -45, 7.2f, 2.9f, 6, true);
            House(Npc.Taras, 26, 20, 7.2f, 2.9f, 6, false);
            House(Npc.Bohun, 56, -28, 7.2f, 2.9f, 6, true);
            // the forester's log cabin
            var cabin = Put(Props.Cabin(6.4f, 2.7f, 5.4f), village, 136, -26);
            Solid(cabin, V(0, 1.5f, 0), V(6.8f, 3.4f, 5.8f));
            Emitter("Smoke", cabin.transform, V(1.6f, 6, -.8f), new Color(.8f, .8f, .8f, .22f), new Color(.6f, .6f, .6f, .16f), 5, 6, .7f, .35f, 5, .1f);
            var cd = new GameObject("Door");
            cd.transform.SetParent(cabin.transform, false);
            Solid(cd, V(0, 1.2f, 2.95f), V(1.3f, 2.2f, .5f));
            homes[Npc.Omelko] = cd;

            // sunflowers and flower bushes along the fences
            foreach (var y in yards.Take(6))
                for (int i = 0; i < 7; i++)
                {
                    float side = i % 2 == 0 ? -1 : 1;
                    var s = Buildings.Sunflower(50 + i);
                    Put(s, village, y.x + side * (y.w / 2 - .5f), y.z - y.d / 2 + 1.5f + i * 1.3f, F(0, 60) - 30);
                    s.tag = "Untagged";
                }
            foreach (var (x, z) in new[] { (-20.5f, -21f), (-39.5f, -15.5f), (-29, 30.5f), (31.5f, -26.5f), (-17.5f, -38.5f), (29.5f, 26.5f), (59.5f, -21.5f), (23, -1.2f), (41.5f, -1.2f) })
                Put(Figures.Plant("BushFlowers", null, F(.9f, 1.3f), true, new Color(.9f, 1, .85f), LeafGreen), village, x, z, F(0, 360));

            // the player's own house
            var (house, leaf) = Props.PlayerHouse(7.6f, 3.2f, 7.6f);
            Put(house, village, -18, -28);
            house.AddComponent<MeshCollider>().sharedMesh = house.GetComponent<MeshFilter>().sharedMesh;
            var door = leaf.gameObject.AddComponent<SwingDoor>();
            door.leaf = leaf;
            Solid(leaf.gameObject, V(.65f, 1.25f, 0), V(1.26f, 2.5f, .12f));
            Emitter("Smoke", house.transform, V(2.3f, 6.4f, -1.5f), new Color(.8f, .8f, .8f, .22f), new Color(.6f, .6f, .6f, .16f), 5, 6, .7f, .35f, 5, .1f);
            void Furnish(GameObject g, float x, float z, float yaw, StationKind kind, Vector3 c, Vector3 size)
            {
                g.transform.SetParent(house.transform, false);
                g.transform.localPosition = V(x, .1f, z);
                g.transform.localRotation = Quaternion.Euler(0, yaw, 0);
                Solid(g, c, size);
                Station(g, kind);
            }
            Furnish(Props.Bed(), -2.9f, -2.2f, 0, StationKind.Bed, V(0, .4f, 0), V(1.3f, .8f, 2.2f));
            Furnish(Props.Chest(), -2.9f, 2.4f, 90, StationKind.Chest, V(0, .45f, 0), V(1.3f, .9f, .7f));
            Furnish(Props.Stove(), 2.5f, -2.6f, -90, StationKind.Stove, V(0, 1, 0), V(2, 2, 1.8f));
            Lamp(V(-18, 2.4f, -27.5f), 8, true);

            var rack = Put(Props.WeaponRack(), village, 60.1f, -27, 90);
            Solid(rack, V(0, 1, .1f), V(2.4f, 2, .5f));
            Station(rack, StationKind.Rack);
        }

        static readonly Color LeafGreen = new(.26f, .44f, .12f, .65f);

        static void Centre()
        {
            var church = Put(Props.Church(), village, 30, -11);
            Solid(church, V(0, 4, 0), V(6.6f, 8, 9)); Solid(church, V(0, .1f, 5.1f), V(2.6f, .5f, 1.4f));
            var (tower, bell) = Props.BellTower();
            Put(tower, village, 39.5f, -11.5f);
            Solid(tower, V(0, 3, 0), V(3.4f, 6.4f, 3.4f));
            Station(tower, StationKind.Bell, bell);
            var (well, wp) = Props.Well();
            Put(well, village, 24.5f, -5.5f);
            Solid(well, V(0, .6f, 0), V(2, 1.3f, 2)); Solid(well, V(-2.6f, 1.5f, 0), V(.5f, 3, .5f));
            Station(well, StationKind.Well, wp);
            var gr = Put(Props.Granary(), village, 11.5f, -9);
            Solid(gr, V(0, 1.7f, 0), V(4.1f, 3.4f, 3.5f)); Solid(gr, V(0, .25f, 2.6f), V(4.4f, .6f, 2.6f)); Solid(gr, V(0, .1f, 4.3f), V(1.6f, .35f, .7f));
            foreach (int s in new[] { -1, 1 }) Solid(gr, V(s * 1.95f, 1.6f, 3.6f), V(.25f, 2.4f, .25f));
            Station(gr, StationKind.Granary);

            StationView Stall(float x, bool smith)
            {
                var g = Put(Props.Stall(smith), village, x, 5.5f, 180);
                Solid(g, V(0, .6f, 0), V(3.4f, 1.2f, 1.3f));
                if (smith) { Solid(g, V(-2.2f, .9f, -2.2f), V(1.5f, 1.8f, 1.3f)); Solid(g, V(-2.5f, .45f, .2f), V(.8f, .9f, .6f)); }
                return Station(g, smith ? StationKind.SmithStall : StationKind.FoodStall);
            }
            food = Stall(-4.5f, false);
            smithy = Stall(4.5f, true);

            void Tree(string title, string item, float x, float z, float s, int seed) => FruitTree(village, title, item, x, z, s, seed);
            Tree("Яблуня", "apple", 6, -12, 1.05f, 1); Tree("Груша", "pear", 16.2f, -9, 1.05f, 2); Tree("Слива", "plum", -4, -16, 1, 3); Tree("Вишня", "cherry", -15, -16, 1, 4);
            Tree("Яблуня садова", "apple", -34, -16, 1.15f, 5); Tree("Груша садова", "pear", -44, -16, 1.15f, 6); Tree("Слива садова", "plum", -54, -16, 1.15f, 7);
            Tree("Вишня садова", "cherry", -34, 21, 1.15f, 8); Tree("Яблуня медова", "apple", -46, 21, 1.2f, 9); Tree("Груша духмяна", "pear", -58, 21, 1.15f, 10);
            void Bush(string title, string item, float x, float z)
            {
                var g = Put(new GameObject(title), village, x, z, F(0, 360));
                var body = Figures.Plant("BushFlowers", null, 1.15f, true, new Color(.9f, 1, .85f), LeafGreen);
                body.transform.SetParent(g.transform, false);
                var fr = Props.Fruit(Colour(item), V(0, .55f, 0), V(.62f, .42f, .62f), .045f, 46, 3);
                fr.transform.SetParent(g.transform, false);
                var c = g.AddComponent<SphereCollider>(); c.center = V(0, .5f, 0); c.radius = .75f; c.isTrigger = true;
                Station(g, StationKind.FruitBush, new[] { body.transform, fr.transform }, title, item);
            }
            Bush("Кущ малини", "raspberry", 3.2f, -4.5f); Bush("Чорна смородина", "currant", -3.4f, .6f); Bush("Червона порічка", "redcurrant", 7.2f, 9); Bush("Кущ малини", "raspberry", -31.5f, 1.5f); Bush("Чорна смородина", "currant", -46, -13.5f);

            foreach (var p in new[] { V(-2.2f, 2.6f, 2.8f), V(2.2f, 2.6f, 2.8f), V(27.5f, 2.6f, -2), V(-15.6f, 2.6f, -19), V(2.4f, 2.4f, 36), V(2.6f, 2.6f, -13) }) { Lamp(p); LampPost(p); }
        }
        static StationView food, smithy;

        static void LampPost(Vector3 p)
        {
            var k = new MeshKit();
            k.Use(Mats.WoodDark);
            k.Cyl(V(0, -.3f, 0), V(0, p.y, 0), .07f, .06f, 7);
            k.Cyl(V(0, p.y - .15f, 0), V(.45f, p.y, 0), .04f, .035f, 6);
            k.Use(Mats.Black);
            k.Lathe(V(.45f, p.y - .12f, 0), new Vector2[] { new(.13f, 0), new(0, .12f) }, 6, true);
            k.Box(V(.45f, p.y - .42f, 0), V(.18f, .03f, .18f));
            k.Use(Mats.Glass);
            k.Cyl(V(.45f, p.y - .4f, 0), V(.45f, p.y - .12f, 0), .08f, .1f, 6);
            Put(k.ToObject("LampPost"), village, p.x - .45f, p.z);
        }

        static Color Colour(string item) => item switch
        {
            "apple" => Mats.Rgb(204, 42, 30), "pear" => Mats.Rgb(214, 196, 70), "plum" => Mats.Rgb(84, 44, 120), "cherry" => Mats.Rgb(150, 14, 30), "raspberry" => Mats.Rgb(214, 48, 76),
            "currant" => Mats.Rgb(34, 24, 50), "redcurrant" => Mats.Rgb(214, 30, 26), _ => Mats.Rgb(50, 24, 66),
        };

        static void FruitTree(Transform parent, string title, string item, float x, float z, float s, int seed)
        {
            var g = Put(new GameObject(title), parent, x, z, seed * 67);
            var tree = new GameObject("Tree");
            tree.transform.SetParent(g.transform, false);
            float h = 4.6f * s;
            Figures.Plant("TreeBig", "CommonTree_1", h, true, new Color(.92f, 1f, .85f), LeafGreen).transform.SetParent(tree.transform, false);
            var fr = Props.Fruit(Colour(item), V(0, h * .64f, 0), V(h * .24f, h * .2f, h * .24f), item == "cherry" ? .06f : .085f, 34, seed);
            fr.transform.SetParent(tree.transform, false);
            var st = Props.Stump(.22f);
            st.transform.SetParent(g.transform, false);
            var c = g.AddComponent<CapsuleCollider>(); c.center = V(0, 1.2f, 0); c.radius = .32f; c.height = 2.6f;
            var crown = g.AddComponent<SphereCollider>(); crown.center = V(0, h * .62f, 0); crown.radius = h * .24f; crown.isTrigger = true;
            Station(g, StationKind.FruitTree, new[] { tree.transform, fr.transform, st.transform }, title, item);
        }

        // ------------------------------------------------------------------ farm

        static void FarmYard()
        {
            var shed = Put(Props.Cowshed(), farm, -25, -3);
            Solid(shed, V(0, 1.6f, 0), V(9, 3.2f, 5.4f)); Solid(shed, V(0, .45f, 3.5f), V(6.9f, .9f, .9f));
            // paddock rails, with a gateway on the east
            var k = new MeshKit();
            void Rail(Vector3 a, Vector3 b)
            {
                int n = Mathf.Max(1, Mathf.RoundToInt((b - a).magnitude / 2.6f));
                for (int i = 0; i <= n; i++) { var p = Vector3.Lerp(a, b, i / (float)n); k.Use(Mats.WoodDark); k.Cyl(p + V(0, -.3f, 0), p + V(0, 1.3f, 0), .1f, .08f, 7); }
                k.Use(Mats.Wood);
                foreach (float y in new[] { .5f, 1.05f }) k.Cyl(a + V(0, y, 0), b + V(0, y, 0), .055f, .055f, 6);
                var g = new GameObject("Rail");
                g.transform.SetParent(farm);
                g.transform.SetPositionAndRotation((a + b) / 2, Quaternion.LookRotation(b - a));
                Solid(g, V(0, .8f, 0), V(.2f, 1.9f, (b - a).magnitude));
            }
            float x0 = -30.5f, x1 = -18.5f;
            Rail(V(x0, 0, -.5f), V(x0, 0, 12)); Rail(V(x0, 0, 12), V(x1, 0, 12)); Rail(V(x1, 0, 12), V(x1, 0, 3.5f)); Rail(V(x1, 0, .5f), V(x1, 0, -.5f));
            Rail(V(x0, 0, -.5f), V(-29.4f, 0, -.5f)); Rail(V(-20.6f, 0, -.5f), V(x1, 0, -.5f));
            k.ToObject("Paddock", farm);

            void Simple((GameObject go, Transform[] parts) m, StationKind kind, float x, float z, float yaw, Vector3 c, Vector3 size, bool trigger = false)
            {
                Put(m.go, farm, x, z, yaw);
                Solid(m.go, c, size, trigger);
                Station(m.go, kind, m.parts);
            }
            Simple(Props.MilkBarrel(), StationKind.Barrel, -17.2f, -.9f, 90, V(0, .6f, 0), V(1.1f, 1.3f, 1.1f));
            Simple(Props.CheesePress(), StationKind.Press, -17.2f, -3, 90, V(0, 1, 0), V(1.4f, 2, 1));
            Simple(Props.Compost(), StationKind.Compost, -38, -34, 0, V(0, .45f, 0), V(3.1f, 1, 3.1f));
            var (barn, bundles) = Props.HayBarn(HayBarn.Capacity);
            Put(barn, farm, -14.2f, 5, 180);
            Solid(barn, V(0, 1.3f, -1.5f), V(4, 2.6f, .2f)); foreach (int s in new[] { -1, 1 }) Solid(barn, V(s * 1.9f, 1.3f, 0), V(.2f, 2.6f, 3));
            Solid(barn, V(0, .9f, -.3f), V(3.4f, 1.8f, 2));
            Station(barn, StationKind.Barn, bundles);
            foreach (float x in new[] { -14f, -7, 7, 14 })
            {
                var d = Props.Dryer();
                Simple(d, StationKind.Dryer, x, 30.5f, 0, V(0, 1.1f, 0), V(3.2f, 2.2f, 2.6f));
            }
            for (int i = 0; i < 17; i++)
            {
                var g = Put(new GameObject("GrassPatch"), farm, -36 + i * 10, 34.8f);
                var t = Props.TallGrass(i % 4);
                t.SetParent(g.transform, false);
                Solid(g, V(0, .45f, 0), V(3.2f, .9f, 3), true);
                Station(g, StationKind.Grass, new[] { t });
            }
            foreach (var f in fields)
            {
                var (g, parts) = Props.Crop(f.crop, FieldW, FieldD, 5);
                Put(g, farm, f.x, f.z);
                Solid(g, V(0, .4f, 0), V(FieldW, f.crop is "hemp" or "sunflower" ? 1.6f : .8f, FieldD), true);
                Station(g, StationKind.Crop, parts, null, f.crop);
            }
            // hen house and run
            var coop = Put(Props.CoopHouse(), farm, -8, 8.5f);
            Solid(coop, V(0, 1.4f, 0), V(4.4f, 2.8f, 3.4f));
            Station(coop, StationKind.Coop);
            var (feeder, millet) = Props.Feeder();
            Put(feeder, farm, -8, 12.3f);
            Solid(feeder, V(0, .25f, 0), V(2.2f, .5f, .6f));
            Station(feeder, StationKind.Feeder, millet);
            Fence(farm, V(-13.5f, 0, 10.3f), V(-13.5f, 0, 21.1f)); Fence(farm, V(-2.5f, 0, 10.3f), V(-2.5f, 0, 21.1f)); Fence(farm, V(-13.5f, 0, 21.1f), V(-2.5f, 0, 21.1f));
        }

        static void NewBuildings()
        {
            void B((GameObject go, Transform[] parts) m, StationKind kind, float x, float z, float yaw, Vector3 size, bool solid)
            {
                Put(m.go, farm, x, z, yaw);
                Solid(m.go, V(0, size.y / 2, 0), size, !solid);
                Station(m.go, kind, m.parts);
                m.parts[1].gameObject.SetActive(false);
            }
            B(Props.Hives(), StationKind.Hives, -40, 26, 180, V(5.2f, 1.6f, 1.6f), true);
            B(Props.Mill(), StationKind.Mill, -74, 18, 150, V(4.6f, 4, 4.6f), true);
            B(Props.Loom(), StationKind.Loom, -28, -36, 0, V(2.6f, 1.8f, 2.4f), true);
            hiveBees = Emitter("Bees", farm.Find("Hives").Find("Built"), V(0, 1, .4f), new Color(.25f, .17f, .02f, 1), new Color(.5f, .35f, .05f, 1), 10, 2.5f, .5f, .045f, 1, 1.8f);
            var no = hiveBees.noise; no.enabled = true; no.strength = 1.2f; no.frequency = 1.2f;

            // the bandits' camp
            var c = Land.Camp;
            foreach (var (dx, dz, yaw, col) in new[] { (-6f, 3f, 110f, Mats.Rgb(122, 98, 70)), (4f, 6f, 200f, Mats.Rgb(96, 88, 76)), (6f, -4f, 300f, Mats.Rgb(112, 60, 48)) })
            {
                var t = Put(Props.Tent(col), wild, c.x + dx, c.z + dz, yaw);
                Solid(t, V(0, 1, 0), V(2.4f, 2, 3.4f));
            }
            var fire = Put(Props.Campfire(), wild, c.x, c.z);
            Emitter("Smoke", fire.transform, V(0, .8f, 0), new Color(.7f, .7f, .7f, .25f), new Color(.5f, .5f, .5f, .2f), 8, 6, 1.1f, .4f, 5, .15f);
            Lamp(V(c.x, 1.2f, c.z), 14, true);
            for (int i = 0; i < 3; i++) { var k = new MeshKit(); Props.Barrel(k, Vector3.zero, .4f, .95f); var g = Put(k.ToObject("Barrel"), wild, c.x - 4 + i * .9f, c.z - 5 + i % 2 * .5f); Solid(g, V(0, .5f, 0), V(.8f, 1, .8f)); }
        }
        static ParticleSystem hiveBees;

        // ------------------------------------------------------------------ forest

        static GameObject Species(string sp, float s, int seed)
        {
            var bright = new Color(.92f, 1f, .85f);
            var dark = new Color(.85f, .95f, .85f);
            switch (sp)
            {
                case "oak": return seed % 3 == 0 ? Figures.Plant("TreeBig", "CommonTree_1", 7.6f * s, true, bright, LeafGreen) : Figures.Plant("Trees", "NormalTree_" + (1 + seed % 2), 7f * s, true, bright, new Color(.25f, .40f, .10f, .8f));
                case "acacia": return Figures.Plant("BirchTrees", "BirchTree_" + (1 + seed % 3), 6.6f * s, true, bright, new Color(.34f, .48f, .13f, .85f));
                case "spruce": return Figures.Plant(seed % 2 == 0 ? "PineA" : "PineC", seed % 2 == 0 ? "Pine_5" : "Pine_3", 8.2f * s, false, dark);
                default: return Figures.Plant("PineB", "Pine_4", 9f * s, false, dark);
            }
        }

        static void Timber(string sp, string title, float x, float z, float s, int seed)
        {
            var g = Put(new GameObject(title), forest, x, z, seed * 71 % 360, -.08f);
            var tree = new GameObject("Tree");
            tree.transform.SetParent(g.transform, false);
            Species(sp, s, seed).transform.SetParent(tree.transform, false);
            var st = Props.SharedStump();
            st.transform.SetParent(g.transform, false);
            var c = g.AddComponent<CapsuleCollider>(); c.center = V(0, 1.6f, 0); c.radius = .42f; c.height = 4;
            Station(g, StationKind.Timber, new[] { tree.transform, null, st.transform }, title);
        }

        static bool Free(float x, float z, float pad)
        {
            if (Land.PathDistance(x, z) < 2.2f + pad) return false;
            if (yards.Any(a => Mathf.Abs(x - a.x) < a.w / 2 + pad && Mathf.Abs(z - a.z) < a.d / 2 + pad)) return false;
            if (bare.Any(b => Mathf.Abs(x - b.x) < b.hw + pad && Mathf.Abs(z - b.z) < b.hd + pad)) return false;
            if (fields.Any(f => Mathf.Abs(x - f.x) < FieldW / 2 + pad && Mathf.Abs(z - f.z) < FieldD / 2 + pad)) return false;
            if (Vector2.Distance(new(x, z), new(Land.Camp.x, Land.Camp.z)) < 13) return false;
            return !(x > -32 && x < 18 && z > -20 && z < 36);
        }

        static void Forest()
        {
            var named = new (string sp, string title, float x, float z, float s)[]
            {
                ("oak", "Дуб узлісний (дрова)", 26, 14, 1.0f), ("acacia", "Акація біла (дрова)", 32, 7, 1.0f), ("oak", "Дуб столітній (дрова)", 122, -25, 1.35f), ("pine", "Сосна висока (дрова)", 135, -55, 1.4f),
                ("spruce", "Ялина густа (дрова)", 148, -85, 1.35f), ("acacia", "Акація лісова (дрова)", 140, -115, 1.25f), ("pine", "Сосна вікова (дрова)", 165, -145, 1.45f), ("spruce", "Ялина карпатська (дрова)", 178, -175, 1.4f),
                ("oak", "Дуб пралісовий (дрова)", 185, -205, 1.4f), ("acacia", "Акація степова (дрова)", 198, -235, 1.3f), ("pine", "Сосна корабельна (дрова)", 212, -265, 1.45f), ("spruce", "Ялина темна (дрова)", 155, -40, 1.45f),
                ("oak", "Дуб лісовий (дрова)", 180, -95, 1.4f), ("pine", "Сосна борна (дрова)", 205, -155, 1.45f), ("spruce", "Ялина гірська (дрова)", 225, -210, 1.4f), ("acacia", "Акація дібровна (дрова)", 240, -125, 1.3f),
            };
            var spots = new List<Vector2>();
            int seed = 0;
            foreach (var n in named) { Timber(n.sp, n.title, n.x, n.z, n.s, seed++); spots.Add(new(n.x, n.z)); }
            string[] sp = { "oak", "pine", "spruce", "acacia" }, lbl = { "Дуб лісовий", "Сосна лісова", "Ялина лісова", "Акація лісова" };
            bool Try(out float x, out float z, System.Func<(float, float)> pick, float gap)
            {
                for (int t = 0; t < 40; t++)
                {
                    (x, z) = pick();
                    var p = new Vector2(x, z);
                    if (!Free(x, z, 1.2f) || spots.Any(s => (s - p).sqrMagnitude < gap * gap)) continue;
                    spots.Add(p);
                    return true;
                }
                x = z = 0;
                return false;
            }
            for (int i = 0; i < 620; i++)
                if (Try(out var x, out var z, () => (F(116, 308), F(-318, 26)), 3.8f)) Timber(sp[i % 4], lbl[i % 4] + " (дрова)", x, z, F(1.15f, 1.5f), seed++);
            // a few trees on the open land around the village
            for (int i = 0; i < 70; i++)
                if (Try(out var x, out var z, () => (F(-94, 112), F(-110, 34)), 7)) Timber(i % 3 == 0 ? "acacia" : "oak", i % 3 == 0 ? "Акація (дрова)" : "Дуб (дрова)", x, z, F(.8f, 1.1f), seed++);
            for (int i = 0; i < 60; i++)
                if (Try(out var x, out var z, () => (F(-94, 112), F(-320, -110)), 9)) Timber(sp[i % 4], lbl[i % 4] + " (дрова)", x, z, F(.9f, 1.3f), seed++);
            // undergrowth
            for (int i = 0; i < 260; i++)
                if (Try(out var x, out var z, () => (F(114, 300), F(-310, 26)), 2)) Put(Figures.Plant(i % 3 == 0 ? "BushFlowers" : "Bush", null, F(.7f, 1.3f), true, new Color(.8f, .95f, .7f), new Color(.18f, .32f, .08f, .7f)), forest, x, z, F(0, 360));
            // distant forest beyond the edge of the map, scenery only
            for (int i = 0; i < 1500; i++)
            {
                float x = F(-190, 410), z = F(-420, 150);
                float edge = Mathf.Max(Land.Bounds.xMin - x, x - Land.Bounds.xMax, Land.Bounds.yMin - z, z - 62);
                if (edge < 4 || Mathf.Abs(z - Land.RiverZ) < 14 || F(0, 1) > 1.15f - edge / 120) { continue; }
                var t = Species(i % 5 == 0 ? "oak" : i % 5 == 1 ? "acacia" : "spruce", F(.9f, 1.4f), i % 2 * 2 + (i % 5 < 2 ? 1 : 0));
                Put(t, forest, x, z, F(0, 360), -.1f);
            }

            void Forage(string item, float x, float z)
            {
                var g = Put(new GameObject("Forage " + item), forest, x, z, F(0, 360));
                var v = new GameObject("Visual");
                v.transform.SetParent(g.transform, false);
                if (item == "blackberry")
                {
                    Figures.Plant("Bush", null, 1.0f, true, new Color(.8f, .95f, .7f), new Color(.2f, .36f, .1f, .7f)).transform.SetParent(v.transform, false);
                    Props.Fruit(Colour(item), V(0, .4f, 0), V(.8f, .45f, .8f), .055f, 40, 5).transform.SetParent(v.transform, false);
                }
                else if (item == "mushrooms")
                    for (int i = 0; i < 4; i++) { var m = ItemModels.Make("mushrooms"); m.transform.SetParent(v.transform, false); m.transform.localPosition = V(Mathf.Cos(i * 1.6f) * .5f, 0, Mathf.Sin(i * 1.6f) * .5f); m.transform.localScale = Vector3.one * F(1, 1.6f); }
                else
                    for (int i = 0; i < 9; i++) { var m = ItemModels.Make(item); m.transform.SetParent(v.transform, false); m.transform.localPosition = V(F(-.7f, .7f), -.08f, F(-.7f, .7f)); m.transform.localScale = Vector3.one * F(1.2f, 1.7f); m.transform.localRotation = Quaternion.Euler(F(-8, 8), F(0, 360), F(-8, 8)); }
                var c = g.AddComponent<SphereCollider>(); c.center = V(0, .4f, 0); c.radius = .9f; c.isTrigger = true;
                Station(g, StationKind.Forage, new[] { v.transform }, null, item);
            }
            foreach (var (x, z) in new[] { (128f, -35f), (175, -140), (136, -58), (152, -88), (168, -112), (188, -165), (204, -190), (218, -220), (146, -25) }) Forage("blackberry", x, z);
            Forage("mushrooms", 142, -75); Forage("mushrooms", 202, -195); Forage("st_johns_wort", 135, -110); Forage("st_johns_wort", 190, -245); Forage("flax", 152, -50); Forage("flax", 215, -130);
        }

        // ------------------------------------------------------------------ navigation

        static void Navigation()
        {
            var go = new GameObject("NavMesh");
            go.transform.SetParent(ground);
            var s = go.AddComponent<NavMeshSurface>();
            s.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
            s.layerMask = ~(1 << 2);
            s.collectObjects = CollectObjects.Volume;
            var b = Land.Bounds;
            s.center = V(b.center.x, 0, b.center.y);
            s.size = V(b.width, 60, b.height + 8);
            s.overrideVoxelSize = true;
            s.voxelSize = .2f;
            s.BuildNavMesh();
            AssetDatabase.DeleteAsset(Gen + "/NavMesh.asset");
            AssetDatabase.CreateAsset(s.navMeshData, Gen + "/NavMesh.asset");
            Debug.Log("SLOBODA navmesh triangles " + NavMesh.CalculateTriangulation().indices.Length / 3);
        }

        static NavMeshAgent Agent(GameObject go, float speed, float radius = .35f, float height = 1.8f)
        {
            var a = go.AddComponent<NavMeshAgent>();
            a.speed = speed;
            a.radius = radius;
            a.height = height;
            a.acceleration = 14;
            a.angularSpeed = 400;
            a.autoTraverseOffMeshLink = false;
            return a;
        }

        static void Capsule(GameObject go, float r, float h)
        {
            // figures may be scaled, so give sizes in metres
            float s = go.transform.lossyScale.x;
            var c = go.AddComponent<CapsuleCollider>();
            c.radius = r / s;
            c.height = h / s;
            c.center = Vector3.up * (h / 2 / s);
        }

        /// <summary>Wrap a model in an unscaled root.</summary>
        static GameObject Wrap(GameObject model, string name)
        {
            var r = new GameObject(name);
            model.transform.SetParent(r.transform, false);
            return r;
        }

        // ------------------------------------------------------------------ people

        static GameObject Man(string key)
        {
            Color C(int r, int g, int b) => Mats.Rgb(r, g, b);
            return key switch
            {
                Npc.Bohun => Figures.Cossack("Bohun", C(150, 26, 30), C(38, 62, 120), C(176, 32, 32), true),
                Npc.Yarema => Figures.Cossack("Yarema", C(32, 52, 104), C(70, 34, 40), C(32, 62, 130), true, C(170, 40, 44), null, true, C(120, 112, 104)),
                Npc.Taras => Figures.Cossack("Taras", C(92, 74, 58), C(52, 46, 44), C(70, 58, 50), false, C(60, 44, 34), C(70, 54, 42), false),
                Npc.Hrytsko => Figures.Shepherd("Hrytsko"),
                Npc.Omelko => Figures.Elder("Omelko", C(84, 58, 38), C(52, 34, 22), false),
                _ => Figures.Elder("Onufriy", C(34, 32, 38), C(150, 146, 140), true),
            };
        }

        static void Villagers()
        {
            void Npcs(string person, string role, string model, GameObject fig, Vector3[] spots, float[] yaws)
            {
                Figures.Animate(fig, model, Figures.HumanClips);
                var anim = fig.GetComponent<ActorAnimator>();
                var r = Wrap(fig, fig.name);
                if (person == Npc.Omelko) fig.transform.localScale = Vector3.one * 1.13f;
                // the animator component lives on the model; the view looks for it on the root
                UnityEditorInternal.ComponentUtility.CopyComponent(anim);
                UnityEditorInternal.ComponentUtility.PasteComponentAsNew(r);
                Object.DestroyImmediate(anim);
                Put(r, people, spots[0].x, spots[0].z, yaws[0]);
                Agent(r, 1.6f);
                Capsule(r, .4f, 1.9f);
                var v = r.AddComponent<VillagerView>();
                v.person = person;
                v.role = role;
                v.spots = spots.Select(s => V(s.x, Y(s.x, s.z), s.z)).ToArray();
                v.yaws = yaws;
            }
            // each: work, home, fair, church
            Vector3 P(float x, float z) => V(x, 0, z);
            void Add(string person, string role, Vector3 work, float yw, Vector3 home, Vector3? fair = null, float yf = 180, Vector3? church = null)
            {
                bool woman = person is Npc.Vivdia or Npc.Yaryna;
                var fig = person == Npc.Vivdia ? Figures.Peasant("Vivdia", Mats.Rgb(58, 62, 84), Mats.Rgb(236, 230, 216), false, Mats.Rgb(176, 172, 166)) : person == Npc.Yaryna ? Figures.Peasant("Yaryna", Mats.Rgb(150, 28, 34), Mats.Rgb(206, 52, 50)) : Man(person);
                string model = woman ? "WomanGreenDress" : person == Npc.Hrytsko ? "Farmer" : person is Npc.Omelko or Npc.Onufriy ? "King" : "Worker";
                Npcs(person, role, model, fig, new[] { work, home, fair ?? work, church ?? work }, new[] { yw, 0, fair.HasValue ? yf : yw, 180 });
            }
            Add(Npc.Yaryna, "Торговка продуктами", P(-4.5f, 6.9f), 180, P(-14, -41.2f));
            Add(Npc.Taras, "Зброяр та ремісник", P(4.5f, 6.9f), 180, P(26, 23.8f));
            Add(Npc.Vivdia, "Птахівниця", P(-4.2f, 8.6f), 180, P(-26, 27.8f), null, 180, P(28, -5));
            Add(Npc.Hrytsko, "Пастух", P(-17.2f, 2.2f), 90, P(-36, -18.2f), P(-1.5f, 3), 0);
            Add(Npc.Omelko, "Лісник", P(136, -21.5f), 0, P(136, -22.2f));
            Add(Npc.Bohun, "Сотник", P(54.5f, -22.8f), 0, P(56, -24.2f), P(1.8f, 2.5f), 0);
            Add(Npc.Onufriy, "Священник", P(30, -5f), 0, P(30, -5.2f));
            Add(Npc.Yarema, "Землевласник", P(13, -14), 20, P(36, -30), null, 180, P(31.5f, -5));

            // strollers
            var stops = new[] { P(0, 0), P(0, 14), P(1, 30), P(-1, -10), P(8, -13.4f), P(20, -15), P(16, -1), P(30, 2), P(14, 10), P(40, 10), P(-12, -18), P(-33, -5), P(-33, 9), P(-60, 9.2f), P(46, 0), P(-3, -32), P(2.4f, 2.2f), P(-2.6f, 2.4f) }
                .Select(s => V(s.x, Y(s.x, s.z), s.z)).ToArray();
            for (int i = 0; i < 6; i++)
            {
                var fig = i % 2 == 0
                    ? Figures.Peasant("Villager" + i, new[] { Mats.Rgb(34, 70, 124), Mats.Rgb(60, 96, 52), Mats.Rgb(120, 70, 30) }[i / 2], new[] { Color.white, Mats.Rgb(230, 190, 70), Mats.Rgb(220, 90, 60) }[i / 2], i == 0)
                    : Figures.Cossack("Villager" + i, new[] { Mats.Rgb(70, 92, 60), Mats.Rgb(196, 186, 164), Mats.Rgb(84, 60, 90) }[i / 2], new[] { Mats.Rgb(120, 40, 34), Mats.Rgb(50, 70, 120), Mats.Rgb(60, 54, 50) }[i / 2], new[] { Mats.Rgb(60, 90, 50), Mats.Rgb(150, 40, 40), Mats.Rgb(60, 60, 120) }[i / 2], i == 5, i == 3 ? Mats.Rgb(170, 36, 40) : null, null, i != 3);
                Figures.Animate(fig, i % 2 == 0 ? "WomanGreenDress" : "Worker", Figures.HumanClips);
                var s0 = stops[i * 3];
                Put(fig, people, s0.x, s0.z, F(0, 360));
                Agent(fig, 1.5f);
                Capsule(fig, .35f, 1.8f);
                fig.AddComponent<Stroller>().stops = stops;
            }
            for (int i = 0; i < 4; i++)
            {
                var brown = i % 2 == 0;
                var cow = Figures.Animal("CowBrown", brown ? "CowBrown" : "CowRed", .34f + i * .01f, "Idle", .3f, brown ? null : new() { ["Main"] = i == 1 ? Mats.Rgb(122, 58, 34) : Mats.Rgb(216, 206, 190), ["Main_Light"] = Mats.Rgb(232, 214, 190) });
                Figures.Animate(cow, "CowBrown", Figures.AnimalClips);
                var p = new[] { P(-25, 3.5f), P(-21, 5), P(-24, 8), P(-21, 9.6f) }[i];
                Put(cow, people, p.x, p.z, 40 + i * 95);
                float s = cow.transform.localScale.x;
                var c = cow.AddComponent<CapsuleCollider>(); c.direction = 2; c.radius = .5f / s; c.height = 2.4f / s; c.center = V(0, .95f / s, .1f / s);
                cow.AddComponent<CowView>();
            }
        }

        static void Doors()
        {
            foreach (var v in Object.FindObjectsByType<VillagerView>())
                if (homes.TryGetValue(v.person, out var d)) Station(d, StationKind.KnockDoor).owner = v;
        }

        // ------------------------------------------------------------------ wildlife

        static void Wildlife()
        {
            void Beast(BeastKind kind, float x, float z, bool camp = false)
            {
                GameObject g;
                Transform[] hop = null;
                switch (kind)
                {
                    case BeastKind.Hare:
                        var (hare, body) = Props.Hare();
                        g = hare;
                        hop = new[] { body };
                        Put(g, wild, x, z, F(0, 360));
                        Agent(g, 2, .2f, .5f);
                        Capsule(g, .32f, .7f);
                        break;
                    case BeastKind.Wolf:
                    case BeastKind.Fox:
                        bool wolf = kind == BeastKind.Wolf;
                        var m = Figures.Animal(wolf ? "Wolf" : "Fox", wolf ? "Wolf" : "Fox", wolf ? .34f : .2f, "Idle", 0, wolf ? new() { ["Main"] = Mats.Rgb(88, 88, 92), ["Main_Light"] = Mats.Rgb(150, 148, 142) } : new() { ["Main"] = Mats.Rgb(206, 98, 36), ["Main_Light"] = Mats.Rgb(238, 226, 208) });
                        Figures.Animate(m, wolf ? "Wolf" : "Fox", Figures.AnimalClips);
                        g = m;
                        Put(g, wild, x, z, F(0, 360));
                        var ag = Agent(g, 2, (wolf ? .4f : .25f) / g.transform.localScale.x, 1 / g.transform.localScale.x);
                        Capsule(g, wolf ? .5f : .35f, 1.1f);
                        break;
                    default:
                        bool ataman = kind == BeastKind.Ataman;
                        var fig = ataman ? Figures.Cossack("Ataman", Mats.Rgb(40, 30, 34), Mats.Rgb(110, 24, 26), Mats.Rgb(130, 20, 24), false, Mats.Rgb(130, 24, 28), Mats.Rgb(150, 110, 40))
                            : Figures.Cossack("Bandit", Mats.Rgb(70, 60, 46), Mats.Rgb(40, 40, 44), Mats.Rgb(50, 44, 40), false, Mats.Rgb(90, 40, 34), null, false);
                        Figures.Arm(fig, ataman ? "hetman_saber" : "cossack_saber");
                        if (ataman) fig.transform.localScale = Vector3.one * 1.12f;
                        Figures.Animate(fig, "Worker", Figures.HumanClips);
                        g = fig;
                        Put(g, wild, x, z, F(0, 360));
                        Agent(g, 2);
                        Capsule(g, .45f, 1.9f);
                        break;
                }
                var v = g.AddComponent<BeastView>();
                v.kind = kind;
                v.camp = camp;
                v.hop = hop;
            }
            foreach (var (x, z) in new[] { (132f, -45f), (172, -125), (208, -215), (154, -72), (192, -155) }) Beast(BeastKind.Hare, x, z);
            foreach (var (x, z) in new[] { (148f, -90f), (195, -175), (166, -118), (214, -210) }) Beast(BeastKind.Fox, x, z);
            foreach (var (x, z) in new[] { (145f, -65f), (196, -165), (160, -98), (184, -138), (222, -228) }) Beast(BeastKind.Wolf, x, z);
            Beast(BeastKind.Bandit, 158, -105);
            Beast(BeastKind.Bandit, 210, -205);
            var c = Land.Camp;
            Beast(BeastKind.Bandit, c.x - 4, c.z - 2, true); Beast(BeastKind.Bandit, c.x + 3, c.z - 4, true); Beast(BeastKind.Bandit, c.x + 2, c.z + 4, true);
            Beast(BeastKind.Ataman, c.x - 2, c.z + 2, true);
            for (int i = 0; i < 9; i++)
            {
                var (b, l, r) = Props.SkyBird(i < 5 ? Mats.Rgb(40, 38, 40) : Mats.Rgb(230, 226, 220));
                b.transform.SetParent(wild);
                foreach (var r0 in b.GetComponentsInChildren<MeshRenderer>()) r0.shadowCastingMode = ShadowCastingMode.Off;
                var s = b.AddComponent<SkyBird>();
                s.wingL = l; s.wingR = r;
                s.centre = i < 5 ? V(F(-30, 40), F(22, 34), F(-30, 20)) : V(F(-20, 60), F(9, 15), 46);
                s.radius = F(14, 34); s.speed = F(.16f, .28f) * (i % 2 == 0 ? 1 : -1); s.phase = F(0, 6);
                if (i >= 5) b.transform.localScale = Vector3.one * .7f;
                b.transform.position = s.centre;
            }
        }

        // ------------------------------------------------------------------ systems

        static void Pipeline()
        {
            var rp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
            rp.shadowDistance = 80;
            rp.mainLightShadowmapResolution = 4096;
            rp.msaaSampleCount = 4;
            rp.supportsCameraDepthTexture = true;
            EditorUtility.SetDirty(rp);
            GraphicsSettings.defaultRenderPipeline = rp;
            for (int q = 0; q < QualitySettings.names.Length; q++) { QualitySettings.SetQualityLevel(q, false); QualitySettings.renderPipeline = rp; }
        }

        static VolumeProfile Grade()
        {
            const string p = Gen + "/Volume.asset";
            AssetDatabase.DeleteAsset(p);
            var prof = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(prof, p);
            var tm = prof.Add<Tonemapping>(true); tm.mode.value = TonemappingMode.ACES;
            var bl = prof.Add<Bloom>(true); bl.intensity.value = .35f; bl.threshold.value = 1.1f;
            var ca = prof.Add<ColorAdjustments>(true); ca.postExposure.value = .35f; ca.contrast.value = 6; ca.saturation.value = 10;
            var wb = prof.Add<WhiteBalance>(true); wb.temperature.value = 6;
            var vg = prof.Add<Vignette>(true); vg.intensity.value = .2f;
            foreach (var c in prof.components) { c.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy; AssetDatabase.AddObjectToAsset(c, prof); }
            return prof;
        }

        static GameObject Systems(out GameRoot root)
        {
            var go = new GameObject("Game");
            root = go.AddComponent<GameRoot>();
            root.terrain = terrain;
            root.foodStall = food;
            root.smithStall = smithy;

            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.transform.SetParent(go.transform);
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            sun.intensity = 2;
            sun.transform.rotation = Quaternion.Euler(45, 205, 0);
            RenderSettings.sun = sun;
            var sky = AssetDatabase.LoadAssetAtPath<Material>(Mats.Dir + "/Sky.mat");
            if (!sky) { sky = new Material(Shader.Find("Sloboda/Sky")); AssetDatabase.CreateAsset(sky, Mats.Dir + "/Sky.mat"); }
            RenderSettings.skybox = sky;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = .0052f;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            var vol = new GameObject("Volume").AddComponent<Volume>();
            vol.transform.SetParent(go.transform);
            vol.isGlobal = true;
            vol.sharedProfile = Grade();

            // a chunk of everything the chicken run needs
            ThingView Bird(string n, Color c, float s, bool comb)
            {
                var (b, h, l, r) = Props.Hen(c, s, comb);
                var v = b.AddComponent<BirdView>();
                v.head = h; v.legL = l; v.legR = r;
                var col = b.AddComponent<SphereCollider>(); col.center = V(0, .3f, 0); col.radius = .34f; col.isTrigger = true;
                return Prefab(b, n).GetComponent<ThingView>();
            }
            ThingView Drop(GameObject g, string n)
            {
                g.AddComponent<DropView>();
                var col = g.AddComponent<SphereCollider>(); col.center = V(0, .1f, 0); col.radius = .4f; col.isTrigger = true;
                return Prefab(g, n).GetComponent<ThingView>();
            }
            root.chicken = Bird("Chicken", Mats.Rgb(206, 122, 54), 1.15f, true);
            root.chick = Bird("Chick", Mats.Rgb(240, 204, 70), .5f, false);
            root.egg = Drop(Props.Egg(), "Egg");
            root.dirt = Drop(Props.Droppings(Mats.Rgb(206, 198, 176), .5f), "CoopDirt");
            root.manure = Drop(Props.Droppings(Mats.Rgb(74, 54, 32), 1), "Manure");

            var at = new GameObject("Atmosphere").AddComponent<Atmosphere>();
            at.transform.SetParent(go.transform);
            at.sun = sun;
            at.sky = sky;
            at.particle = at.puff = particle;
            at.summer = summer;
            at.winter = winter;
            at.lamps = lamps.ToArray();
            at.bees = new[] { hiveBees };
            root.atmosphere = at;

            var au = new GameObject("Sound").AddComponent<AudioHub>();
            au.transform.SetParent(go.transform);
            // the long loops and tunes stay compressed in memory
            foreach (var g in AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/Audio" }))
            {
                var imp = (AudioImporter)AssetImporter.GetAtPath(AssetDatabase.GUIDToAssetPath(g));
                var set = imp.defaultSampleSettings;
                bool big = AssetDatabase.LoadAssetAtPath<AudioClip>(imp.assetPath).length > 15;
                set.loadType = big ? AudioClipLoadType.CompressedInMemory : AudioClipLoadType.DecompressOnLoad;
                set.compressionFormat = big ? AudioCompressionFormat.Vorbis : AudioCompressionFormat.ADPCM;
                set.quality = .7f;
                imp.defaultSampleSettings = set;
                imp.SaveAndReimport();
            }
            au.clips = AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/Audio" }).Select(g => AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath(g))).ToArray();
            root.sound = au;

            var ui = new GameObject("Hud");
            ui.transform.SetParent(go.transform);
            var doc = ui.AddComponent<UIDocument>();
            doc.panelSettings = Panel();
            var hud = ui.AddComponent<Hud>();
            hud.doc = doc;
            (hud.iconIds, hud.icons) = ItemModels.LoadIcons();
            root.hud = hud;

            root.player = Player();
            return go;
        }

        static PanelSettings Panel()
        {
            const string tss = "Assets/UI/Sloboda.tss", path = "Assets/UI/Panel.asset";
            File.WriteAllText(tss, "@import url(\"unity-theme://default\");\n@import url(\"Sloboda.uss\");\n");
            AssetDatabase.ImportAsset(tss);
            var p = AssetDatabase.LoadAssetAtPath<PanelSettings>(path);
            if (!p) { p = ScriptableObject.CreateInstance<PanelSettings>(); AssetDatabase.CreateAsset(p, path); }
            p.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(tss);
            p.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            p.referenceResolution = new Vector2Int(1920, 1080);
            p.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            p.match = .5f;
            EditorUtility.SetDirty(p);
            return p;
        }

        static PlayerController Player()
        {
            var go = new GameObject("Player") { layer = 2 };
            go.transform.position = Land.Spawn;
            var cc = go.AddComponent<CharacterController>();
            cc.height = 1.8f;
            cc.radius = .35f;
            cc.center = V(0, .9f, 0);
            cc.stepOffset = .45f;
            cc.slopeLimit = 50;
            var p = go.AddComponent<PlayerController>();
            var cam = new GameObject("Camera") { tag = "MainCamera" }.AddComponent<Camera>();
            cam.transform.SetParent(go.transform, false);
            cam.transform.localPosition = V(0, 1.66f, 0);
            cam.nearClipPlane = .04f;
            cam.farClipPlane = 520;
            cam.fieldOfView = 68;
            cam.gameObject.AddComponent<AudioListener>();
            var extra = cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
            extra.renderPostProcessing = true;
            extra.stopNaN = true;
            p.cam = cam;

            // the right arm and everything it can hold
            var hands = new GameObject("Hands").AddComponent<ViewModel>();
            hands.transform.SetParent(cam.transform, false);
            hands.transform.localPosition = V(.27f, -.27f, .5f);
            var k = new MeshKit();
            k.Use(Mats.Flat("Linen", Mats.Rgb(240, 234, 220), .05f, 0, 0));
            k.SmoothTube(new List<Vector3> { V(.16f, -.22f, -.42f), V(.06f, -.1f, -.16f), V(.02f, -.045f, -.06f) }, new[] { .075f, .06f, .046f });
            k.Use(Mats.Red);
            k.SmoothTube(new List<Vector3> { V(.026f, -.054f, -.075f), V(.02f, -.045f, -.055f) }, new[] { .05f, .049f });
            k.Use(Mats.Flat("Hand", Mats.Rgb(222, 168, 130), .2f, 0, 0));
            k.Sphere(V(.004f, -.02f, -.015f), V(.036f, .045f, .05f), 8, 12);
            for (int i = 0; i < 4; i++) k.Cyl(V(.028f, -.045f + i * .019f, .012f), V(-.026f, -.045f + i * .019f, .028f), .0115f, .0105f, 7);
            k.Cyl(V(.0f, .02f, -.02f), V(-.028f, .034f, .012f), .013f, .011f, 7);
            hands.arm = k.ToObject("Arm", hands.transform);
            var grip = new GameObject("grip").transform;
            grip.SetParent(hands.transform, false);
            hands.grip = grip;
            foreach (var id in Items.All.Keys)
            {
                var m = ItemModels.Make(id);
                m.transform.SetParent(grip, false);
                bool blade = id is "knife" or "sword" or "cossack_saber" or "hetman_saber", tool = id is "axe" or "scythe" or "shovel" or "sickle" or "fishing_rod";
                if (blade) m.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(38, -14, 12));
                else if (id == "pistol") m.transform.SetLocalPositionAndRotation(V(-.005f, .03f, .02f), Quaternion.Euler(-2, -3, 0));
                else if (id == "fishing_rod") m.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(48, -12, 0));
                else if (id == "sickle") m.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(30, 60, 10));
                else if (id == "scythe") m.transform.SetLocalPositionAndRotation(V(0, -.12f, 0), Quaternion.Euler(20, 0, 14) * Quaternion.Euler(0, 200, 0));
                else if (tool) m.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(id == "axe" ? 22 : 32, id == "scythe" ? 160 : -10, 8));
                else if (id is "bucket" or "water_bucket") m.transform.SetLocalPositionAndRotation(V(-.02f, -.36f, .06f), Quaternion.Euler(0, 20, 0));
                else { m.transform.SetLocalPositionAndRotation(V(-.02f, .025f, .05f), Quaternion.Euler(-4, -20, 0)); m.transform.localScale = Vector3.one * .5f; }
                if (id == "scythe") m.transform.localScale = V(.75f, .75f, .75f);
                if (id == "shovel") m.transform.localScale = Vector3.one * .8f;
                if (id == "axe") m.transform.localScale = Vector3.one * .8f;
            }
            var puff = Emitter("Muzzle", hands.transform, V(0, .1f, .4f), new Color(.85f, .85f, .85f, .7f), new Color(.6f, .6f, .6f, .5f), 0, .9f, 1.8f, .12f, 4, .03f);
            puff.transform.localRotation = Quaternion.identity;
            var main = puff.main; main.loop = false; main.prewarm = false; main.playOnAwake = false;
            var em = puff.emission; em.SetBursts(new[] { new ParticleSystem.Burst(0, 14) });
            hands.muzzle = puff;
            foreach (var r in hands.GetComponentsInChildren<MeshRenderer>(true)) { r.shadowCastingMode = ShadowCastingMode.Off; r.gameObject.layer = 2; }
            p.hands = hands;
            return p;
        }
    }
}
