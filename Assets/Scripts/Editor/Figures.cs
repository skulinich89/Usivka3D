using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Sloboda.EditorTools
{
    /// <summary>Turns the CC0 models into dressed villagers, animals and plants that use the Sloboda shader.</summary>
    public static class Figures
    {
        const string Models = "Assets/Art/Models/";

        public static GameObject Spawn(string model)
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(Models + model + ".glb");
            if (!src) throw new System.IO.FileNotFoundException(model);
            var go = Object.Instantiate(src);
            go.name = model;
            return go;
        }

        public static AnimationClip Clip(string model, string suffix) =>
            AssetDatabase.LoadAllAssetsAtPath(Models + model + ".glb").OfType<AnimationClip>().First(c => c.name == suffix || c.name.EndsWith("|" + suffix));

        /// <summary>Replace glTF materials by Sloboda/Lit ones. The palette overrides colours by "Mesh/Material" or "Material".</summary>
        public static void Dress(GameObject go, string key, Dictionary<string, Color> palette = null)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                var ms = r.sharedMaterials;
                for (int i = 0; i < ms.Length; i++)
                {
                    var src = ms[i];
                    if (!src) continue;
                    Color c = src.HasProperty("baseColorFactor") ? src.GetColor("baseColorFactor").gamma : Color.white;
                    if (palette != null && (palette.TryGetValue(r.name + "/" + src.name, out var o) || palette.TryGetValue(src.name, out o))) c = o;
                    ms[i] = Mats.Flat($"{key}_{r.name}_{src.name}", c, src.name.Contains("Metal") || src.name == "Gold" ? .55f : .12f, 0, 0);
                }
                r.sharedMaterials = ms;
            }
        }

        static Transform Bone(GameObject go, string n) => go.GetComponentsInChildren<Transform>().First(t => t.name == n);

        /// <summary>Parent a model-space prop to a bone, keeping its model-space placement.</summary>
        static void Attach(GameObject body, string bone, MeshKit k, string name)
        {
            var p = k.ToObject(name);
            p.transform.SetParent(body.transform, false);
            p.transform.SetParent(Bone(body, bone), true);
        }

        static GameObject Human(string model, string key, Dictionary<string, Color> palette, Color? sleeve = null)
        {
            var go = Spawn(model);
            go.name = key;
            Dress(go, key, palette);
            LongSleeves(go, key, sleeve is { } sc ? Mats.Flat(key + "_coat", sc, .1f, 0, 0) : Mats.Flat("Linen", Mats.Rgb(240, 234, 220), .05f, 0, 0));
            Clip(model, "Idle_Neutral").SampleAnimation(go, 0);
            return go;
        }

        /// <summary>The source models have bare arms. Moves arm and chest skin triangles to a linen material, leaving hands and neck.</summary>
        static void LongSleeves(GameObject go, string key, Material cloth_)
        {
            var body = go.GetComponentsInChildren<SkinnedMeshRenderer>().First(r => r.name.EndsWith("_Body"));
            var src = body.sharedMesh;
            int si = System.Array.FindIndex(body.sharedMaterials, m => m.name.EndsWith("_Skin"));
            if (si < 0) return;
            var w = src.boneWeights;
            var bones = body.bones.Select(b => b.name).ToArray();
            var tris = src.GetTriangles(si);
            List<int> skin = new(), sleeve = new();
            for (int i = 0; i < tris.Length; i += 3)
            {
                int cloth = 0;
                for (int j = 0; j < 3; j++)
                {
                    string b = bones[w[tris[i + j]].boneIndex0];
                    if (b.StartsWith("UpperArm") || b.StartsWith("LowerArm") || b.StartsWith("Shoulder") || b == "Chest" || b == "Torso") cloth++;
                }
                var dst = cloth >= 2 ? sleeve : skin;
                dst.Add(tris[i]); dst.Add(tris[i + 1]); dst.Add(tris[i + 2]);
            }
            var mesh = Object.Instantiate(src);
            mesh.name = key + "_body";
            mesh.subMeshCount = src.subMeshCount + 1;
            mesh.SetTriangles(skin, si);
            mesh.SetTriangles(sleeve, src.subMeshCount);
            body.sharedMesh = mesh;
            body.sharedMaterials = body.sharedMaterials.Append(cloth_).ToArray();
        }

        static Vector3 Local(GameObject go, string bone) => go.transform.InverseTransformPoint(Bone(go, bone).position);

        static void Skirt(MeshKit k, Vector3 hips, float top, float bottom, float rTop, float rBottom, float folds)
        {
            var rings = new List<Vector3[]>();
            const int n = 48;
            for (int i = 0; i <= 6; i++)
            {
                float t = i / 6f;
                var ring = new Vector3[n];
                for (int j = 0; j < n; j++)
                {
                    float a = j * Mathf.PI * 2 / n, r = Mathf.Lerp(rTop, rBottom, Mathf.Pow(t, .8f)) * (1 + folds * t * Mathf.Sin(a * 12));
                    ring[j] = new Vector3(hips.x + Mathf.Cos(a) * r, Mathf.Lerp(top, bottom, t), hips.z + Mathf.Sin(a) * r * .9f);
                }
                rings.Add(ring);
            }
            rings.Reverse();
            k.Loft(rings, true);
        }

        public static GameObject Cossack(string key, Color coat, Color trousers, Color hatCrown, bool saber, Color? sash = null, Color? trim = null, bool shlyk = true, Color? hair = null)
        {
            var dark = hair ?? Mats.Rgb(40, 30, 26);
            var go = Human("Worker", key, new Dictionary<string, Color>
            {
                ["Worker_Body/Worker_Yellow"] = trim ?? coat * .82f, ["Worker_Vest"] = coat, ["LightBrown"] = coat, ["Worker_Head/Worker_Yellow"] = dark,
                ["Worker_Legs/Brown"] = trousers, ["Worker_Legs/Brown2"] = trousers, ["Black"] = Mats.Rgb(150, 34, 30), ["Grey"] = Mats.Rgb(70, 30, 26),
                ["Skin"] = Mats.Rgb(222, 168, 130), ["Moustache"] = dark, ["Eyebrows"] = dark,
            }, coat);
            Vector3 hips = Local(go, "Hips"), head = Local(go, "Head");

            var k = new MeshKit();
            k.Use(Mats.Flat(key + "_coat", coat, .1f, 0, 0));
            Skirt(k, hips, hips.y + .13f, hips.y - .36f, .185f, .30f, .04f);
            // sash with hanging ends
            k.Use(Mats.Flat(key + "_sash", sash ?? Mats.Rgb(216, 164, 38), .2f, 0, 0));
            for (int i = 0; i < 3; i++)
            {
                float y = hips.y + .10f + i * .05f;
                k.Lathe(new Vector3(hips.x, y, hips.z), new Vector2[] { new(.185f, -.03f), new(.212f, 0), new(.185f, .03f) }, 24);
            }
            k.Box(new Vector3(hips.x - .12f, hips.y - .12f, hips.z + .23f), new Vector3(.07f, .42f, .02f), Quaternion.Euler(-12, 0, 6));
            k.Box(new Vector3(hips.x - .06f, hips.y - .09f, hips.z + .235f), new Vector3(.06f, .36f, .02f), Quaternion.Euler(-12, 0, -4));
            if (saber)
            {
                var path = new List<Vector3>();
                for (int i = 0; i <= 8; i++)
                {
                    float t = i / 8f;
                    path.Add(new Vector3(hips.x - .24f, hips.y + .12f - t * .62f, hips.z + .16f - t * .62f + Mathf.Sin(t * Mathf.PI) * -.10f));
                }
                k.Use(Mats.WoodDark); k.Tube(path, .026f, .016f, 6);
                k.Use(Mats.Gold);
                k.Cyl(path[0], path[0] + new Vector3(0, .10f, .12f), .018f, .022f, 6);
                k.Box(path[0], new Vector3(.03f, .04f, .16f));
                k.Sphere(path[^1], Vector3.one * .024f, 5, 6);
            }
            Attach(go, "Hips", k, "Coat");

            // fur hat with a coloured hanging crown (shlyk)
            k = new MeshKit();
            k.Use(Mats.Flat(key + "_fur", Mats.Rgb(52, 40, 34), .03f, 0, 0));
            var hc = new Vector3(head.x, head.y + .17f, head.z + .005f);
            k.Lathe(hc, new Vector2[] { new(.120f, -.02f), new(.158f, 0), new(.168f, .05f), new(.164f, .12f), new(.145f, .155f), new(0, .16f) }, 22);
            for (int i = 0; i < 90; i++)
            {
                float a = i * 2.39996f, y = (i % 15) / 15f * .14f;
                k.Sphere(hc + new Vector3(Mathf.Cos(a) * .160f, y, Mathf.Sin(a) * .160f), Vector3.one * .023f, 4, 5);
            }
            k.Use(Mats.Flat(key + "_shlyk", hatCrown, .15f, 0, 0));
            k.Sphere(hc + new Vector3(0, .13f, 0), new Vector3(.142f, .07f, .142f), 8, 18);
            if (shlyk) k.SmoothTube(new List<Vector3> { hc + new Vector3(.02f, .14f, 0), hc + new Vector3(.09f, .19f, -.01f), hc + new Vector3(.155f, .165f, -.02f), hc + new Vector3(.19f, .10f, -.03f), hc + new Vector3(.205f, .02f, -.04f) }, new[] { .11f, .085f, .06f, .042f, .02f });
            k.Use(Mats.Gold);
            if (shlyk) k.Sphere(hc + new Vector3(.205f, 0, -.04f), Vector3.one * .028f, 6, 8);
            Attach(go, "Head", k, "Hat");
            return go;
        }

        public static GameObject Peasant(string key, Color skirt, Color kerchief, bool wreath = false, Color? hair = null)
        {
            var go = Human("WomanGreenDress", key, new Dictionary<string, Color>
            {
                ["LimeGreen"] = Mats.Rgb(240, 234, 220), ["Gold"] = Mats.Rgb(188, 34, 34), ["Formal_Feet/Red"] = Mats.Rgb(160, 32, 30),
                ["Formad_Head/Red"] = hair ?? Mats.Rgb(112, 62, 34), ["Skin"] = Mats.Rgb(236, 190, 156),
            });
            Vector3 hips = Local(go, "Hips"), head = Local(go, "Head"), chest = Local(go, "Chest"), neck = Local(go, "Neck");
            var k = new MeshKit();
            k.Use(Mats.Flat(key + "_skirt", skirt, .1f, 0, 0));
            Skirt(k, hips, hips.y + .12f, .10f, .16f, .40f, .035f);
            k.Use(Mats.Yellow);
            k.Lathe(new Vector3(hips.x, 0, hips.z), new Vector2[] { new(.405f, .20f), new(.398f, .235f) }, 40, true);
            // apron
            k.Use(Mats.Flat("Linen", Mats.Rgb(240, 234, 220), .05f, 0, 0));
            k.Quad(new Vector3(hips.x - .10f, hips.y + .10f, hips.z + .165f), new Vector3(hips.x + .10f, hips.y + .10f, hips.z + .165f), new Vector3(hips.x + .17f, .28f, hips.z + .375f), new Vector3(hips.x - .17f, .28f, hips.z + .375f), Vector3.forward, true);
            for (int i = -1; i <= 1; i++) { k.Use(Mats.Red); k.Sphere(new Vector3(hips.x + i * .10f, .36f, hips.z + .362f), new Vector3(.035f, .035f, .008f), 4, 8); }
            k.Use(Mats.Flat(key + "_sash", Mats.Rgb(44, 92, 60), .1f, 0, 0));
            k.Lathe(new Vector3(hips.x, hips.y + .11f, hips.z), new Vector2[] { new(.155f, -.035f), new(.180f, 0), new(.155f, .035f) }, 24);
            Attach(go, "Hips", k, "Skirt");

            k = new MeshKit();
            k.Use(Mats.Red); // coral necklace
            for (int r = 0; r < 2; r++)
                for (int i = 0; i < 18; i++)
                {
                    float a = i * Mathf.PI * 2 / 18, rad = .085f + r * .02f;
                    k.Sphere(new Vector3(neck.x + Mathf.Cos(a) * rad, neck.y - .015f - r * .03f - Mathf.Max(0, Mathf.Sin(a)) * .03f, neck.z + Mathf.Sin(a) * rad), Vector3.one * .014f, 4, 6);
                }
            Attach(go, "Neck", k, "Beads");

            k = new MeshKit();
            var hc = new Vector3(head.x, head.y + .12f, head.z - .015f);
            if (wreath)
            {
                for (int i = 0; i < 14; i++)
                {
                    float a = i * Mathf.PI * 2 / 14;
                    k.Use(new[] { Mats.Red, Mats.Yellow, Mats.Blue, Mats.Flat("Linen", Color.white) }[i % 4]);
                    k.Sphere(hc + new Vector3(Mathf.Cos(a) * .125f, .075f, Mathf.Sin(a) * .135f), Vector3.one * .038f, 5, 7);
                }
            }
            else
            {
                k.Use(Mats.Flat(key + "_kerchief", kerchief, .1f, 0, 0));
                // hood: a tilted half-shell leaving the face open
                k.Push(hc, Quaternion.Euler(-38, 0, 0), Vector3.one);
                k.Sphere(Vector3.zero, new Vector3(.145f, .165f, .155f), 8, 20, .5f, 1, true);
                k.Pop();
                k.Sphere(hc + new Vector3(0, -.06f, -.06f), new Vector3(.125f, .15f, .10f), 8, 14);
                k.Sphere(hc + new Vector3(0, -.20f, .07f), new Vector3(.03f, .025f, .03f), 5, 8);
            }
            Attach(go, "Head", k, "Headdress");
            return go;
        }

        public static GameObject Animal(string model, string key, float scale, string pose, float t, Dictionary<string, Color> palette = null)
        {
            var go = Spawn(model);
            Dress(go, key, palette);
            Clip(model, pose).SampleAnimation(go, t);
            go.transform.localScale = Vector3.one * scale;
            return go;
        }

        /// <summary>A single static plant taken from a model (optionally one mesh of a pack), re-materialed with wind and seasons.</summary>
        public static GameObject Plant(string model, string mesh, float height, bool deciduous, Color leafTint, Color? leafColor = null)
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(Models + model + ".glb");
            var r = src.GetComponentsInChildren<MeshRenderer>().First(x => mesh == null || x.name == mesh);
            var root = new GameObject(mesh ?? model);
            var go = new GameObject("mesh");
            go.transform.SetParent(root.transform, false);
            go.transform.rotation = r.transform.rotation;
            go.transform.localScale = r.transform.lossyScale;
            go.AddComponent<MeshFilter>().sharedMesh = r.GetComponent<MeshFilter>().sharedMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = r.sharedMaterials.Select(s => Mats.Get($"{model}_{s.name}", m =>
            {
                bool leaf = !s.name.Contains("Bark");
                if (s.HasProperty("baseColorTexture")) m.SetTexture("_BaseMap", s.GetTexture("baseColorTexture"));
                m.SetColor("_BaseColor", leaf ? leafTint : Color.white);
                m.SetFloat("_Wind", .45f);
                if (leaf && leafColor is { } lc) m.SetColor("_LeafColor", lc);
                m.SetFloat("_SnowAmt", leaf ? .85f : .4f);
                if (!leaf) return;
                m.EnableKeyword("_ALPHATEST_ON"); m.SetFloat("_AlphaTest", 1);
                m.SetFloat("_Cull", 0); m.SetFloat("_Cutoff", .35f);
                m.SetFloat("_SeasonAmt", s.name.Contains("Pine") ? .05f : 1f);
                m.SetFloat("_UpNormal", .35f);
                m.SetFloat("_Deciduous", deciduous ? 1 : 0);
            })).ToArray();
            root.transform.localScale = Vector3.one * (height / mr.bounds.size.y);
            return root;
        }

        /// <summary>An older bearded man in a long robe: the priest and the forester.</summary>
        public static GameObject Elder(string key, Color robe, Color hair, bool priest)
        {
            var go = Human("King", key, new Dictionary<string, Color>
            {
                ["Metal"] = robe, ["Metal_Dark"] = robe * .8f, ["Blue"] = robe, ["Beige"] = priest ? Mats.Rgb(196, 160, 70) : robe * 1.25f, ["DarkBrown"] = Mats.Rgb(48, 34, 26),
                ["Hair_White"] = hair, ["Gold"] = hair, ["Skin"] = Mats.Rgb(224, 178, 146), ["King_Feet/Metal"] = Mats.Rgb(44, 32, 24),
            }, robe);
            Vector3 hips = Local(go, "Hips"), head = Local(go, "Head"), chest = Local(go, "Chest");
            var k = new MeshKit();
            k.Use(Mats.Flat(key + "_coat", robe, .1f, 0, 0));
            Skirt(k, hips, hips.y + .13f, priest ? .06f : .34f, .19f, priest ? .36f : .33f, .03f);
            k.Use(priest ? Mats.Flat("PriestBelt", Mats.Rgb(60, 24, 70), .2f, 0, 0) : Mats.WoodDark);
            k.Lathe(new Vector3(hips.x, hips.y + .12f, hips.z), new Vector2[] { new(.185f, -.04f), new(.208f, 0), new(.185f, .04f) }, 24);
            Attach(go, "Hips", k, "Robe");
            if (priest)
            {
                k = new MeshKit();
                k.Use(Mats.Gold);
                var c = new Vector3(chest.x, chest.y - .12f, chest.z + .185f);
                k.Box(c, new Vector3(.02f, .16f, .015f));
                k.Box(c + Vector3.up * .035f, new Vector3(.1f, .02f, .015f));
                for (int s = -1; s <= 1; s += 2) k.Cyl(c + Vector3.up * .08f, c + new Vector3(s * .09f, .24f, -.05f), .006f, .006f, 4);
                Attach(go, "Chest", k, "Cross");
            }
            k = new MeshKit();
            var hc = new Vector3(head.x, head.y + .15f, head.z + .005f);
            if (priest)
            {
                k.Use(Mats.Black);
                k.Lathe(hc, new Vector2[] { new(.13f, -.01f), new(.145f, .03f), new(.15f, .16f), new(.12f, .2f), new(0, .22f) }, 20);
            }
            else
            {
                k.Use(Mats.Flat(key + "_fur", Mats.Rgb(86, 60, 40), .03f, 0, 0));
                k.Lathe(hc, new Vector2[] { new(.13f, -.02f), new(.17f, .02f), new(.165f, .12f), new(.1f, .19f), new(0, .2f) }, 20);
                for (int i = 0; i < 80; i++)
                {
                    float a = i * 2.39996f;
                    k.Sphere(hc + new Vector3(Mathf.Cos(a) * .162f, i % 12 * .012f, Mathf.Sin(a) * .162f), Vector3.one * .025f, 4, 5);
                }
            }
            Attach(go, "Head", k, "Hat");
            return go;
        }

        public static GameObject Shepherd(string key)
        {
            var go = Human("Farmer", key, new Dictionary<string, Color>
            {
                ["Farmer_Body/LightBlue"] = Mats.Rgb(104, 76, 50), ["Farmer_Body/Brown"] = Mats.Rgb(238, 230, 212), ["Farmer_Body/Beige"] = Mats.Rgb(238, 230, 212), ["Farmer_Pants/LightBlue"] = Mats.Rgb(212, 204, 186),
                ["Farmer_Head/Beige"] = Mats.Rgb(220, 178, 84), ["Red"] = Mats.Rgb(176, 36, 34), ["Skin"] = Mats.Rgb(226, 176, 138), ["Eyebrows"] = Mats.Rgb(150, 104, 50),
            });
            var hips = Local(go, "Hips");
            var k = new MeshKit();
            k.Use(Mats.Red);
            k.Lathe(new Vector3(hips.x, hips.y + .12f, hips.z), new Vector2[] { new(.18f, -.05f), new(.205f, 0), new(.18f, .05f) }, 24);
            k.Box(new Vector3(hips.x - .1f, hips.y - .06f, hips.z + .2f), new Vector3(.06f, .3f, .02f), Quaternion.Euler(-8, 0, 5));
            Attach(go, "Hips", k, "Sash");
            return go;
        }

        /// <summary>Put an item in the right hand.</summary>
        public static void Arm(GameObject go, string item)
        {
            var w = Local(go, "Wrist.R");
            var f = Local(go, "Middle2.R");
            var k = new MeshKit();
            k.Push(Vector3.Lerp(w, f, .8f), Quaternion.Euler(78, 0, 0), Vector3.one);
            ItemModels.Build(k, item);
            k.Pop();
            Attach(go, "Wrist.R", k, "Weapon");
        }

        public static readonly string[] HumanClips = { "Idle_Neutral", "Walk", "Run", "Wave", "Idle_Sword", "Sword_Slash", "HitRecieve", "Death" };
        public static readonly string[] AnimalClips = { "Idle", "Walk", "Gallop", "Eating", "Attack", "Idle_HitReact_Left", "Death" };

        public static void Animate(GameObject go, string model, string[] clips)
        {
            var all = AssetDatabase.LoadAllAssetsAtPath(Models + model + ".glb").OfType<AnimationClip>().ToArray();
            var a = go.AddComponent<Sloboda.Game.ActorAnimator>();
            var found = clips.Select(n => (n, c: all.FirstOrDefault(c => c.name == n || c.name.EndsWith("|" + n)))).ToArray();
            foreach (var m in found.Where(x => !x.c)) Debug.LogWarning($"SLOBODA {model} has no clip {m.n}; it has {string.Join(", ", all.Select(x => x.name))}");
            a.names = found.Where(x => x.c).Select(x => x.n).ToArray();
            a.clips = found.Where(x => x.c).Select(x => x.c).ToArray();
        }
    }
}
