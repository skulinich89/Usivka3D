using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Sloboda.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Sloboda.EditorTools
{
    /// <summary>
    /// Writes the built scene for the Godot port into ../SlobodaGodot/Import. Read-only for this project.
    /// Everything is already in Godot space: x mirrored and v flipped. Triangle order stays: both engines draw clockwise faces and the mirrored camera keeps them so.
    /// </summary>
    public static class GodotExport
    {
        const string Out = "../SlobodaGodot/Import/";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static readonly List<Mesh> meshes = new();
        static readonly Dictionary<Mesh, int> meshId = new();
        static readonly Dictionary<string, Material> mats = new();
        static readonly Dictionary<Texture, string> texs = new();
        static readonly Dictionary<Transform, int> ids = new();
        static readonly List<string> nodes = new();

        static string S(string s) => s == null ? "null" : "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        static string N(float f) => (float.IsNaN(f) || float.IsInfinity(f) ? 0 : f).ToString("R", Inv);
        static string Pos(Vector3 v) => $"[{N(-v.x)},{N(v.y)},{N(v.z)}]";
        static string Vec(Vector3 v) => $"[{N(v.x)},{N(v.y)},{N(v.z)}]";
        static string Rot(Quaternion q) => $"[{N(q.x)},{N(-q.y)},{N(-q.z)},{N(q.w)}]";
        static string Col(Color c) => $"[{N(c.r)},{N(c.g)},{N(c.b)},{N(c.a)}]";
        static string Arr(IEnumerable<string> e) => "[" + string.Join(",", e) + "]";

        public static void Run()
        {
            Directory.CreateDirectory(Out + "Textures");
            EditorSceneManager.OpenScene("Assets/Scenes/Sloboda.unity", OpenSceneMode.Single);
            var roots = EditorSceneManager.GetActiveScene().GetRootGameObjects();
            int next = 0;
            foreach (var r in roots) foreach (var t in r.GetComponentsInChildren<Transform>(true)) ids[t] = next++;
            foreach (var r in roots) if (r.name is not ("Game" or "Player")) Walk(r.transform);
            File.WriteAllText(Out + "scene.json", "[\n" + string.Join(",\n", nodes) + "\n]");

            DumpTerrain(Object.FindAnyObjectByType<Terrain>());
            DumpMeshes();
            DumpMaterials();
            foreach (var f in Directory.GetFiles("Assets/Art/Textures", "*.jpg")) File.Copy(f, Out + "Textures/" + Path.GetFileName(f), true);
            File.Copy("Assets/Generated/Snow.png", Out + "Textures/Snow.png", true);
            Directory.CreateDirectory(Out + "Models");
            foreach (var f in Directory.GetFiles("Assets/Art/Models", "*.glb")) File.Copy(f, Out + "Models/" + Path.GetFileName(f), true);
            Debug.Log($"SLOBODA export ok: {nodes.Count} nodes, {meshes.Count} meshes, {mats.Count} materials, {texs.Count} model textures");
        }

        static int Id(Mesh m)
        {
            if (!m) return -1;
            if (meshId.TryGetValue(m, out var i)) return i;
            meshes.Add(m);
            return meshId[m] = meshes.Count - 1;
        }

        static string Names(IEnumerable<Material> ms) => Arr(ms.Select(m => { if (m) mats[m.name] = m; return S(m ? m.name : null); }));

        static string Trs(Transform t) => $"\"p\":{Pos(t.localPosition)},\"r\":{Rot(t.localRotation)},\"s\":{Vec(t.localScale)}";

        static void Walk(Transform t)
        {
            if (t.GetComponent<Terrain>()) return;
            var go = t.gameObject;
            var b = new StringBuilder();
            b.Append($"{{\"id\":{ids[t]},\"parent\":{(t.parent ? ids[t.parent] : -1)},\"name\":{S(go.name)},\"layer\":{go.layer},{Trs(t)}");
            if (!go.activeSelf) b.Append(",\"hidden\":true");
            if (t.TryGetComponent<MeshRenderer>(out var mr) && t.TryGetComponent<MeshFilter>(out var mf) && mr.enabled)
                b.Append($",\"mesh\":{Id(mf.sharedMesh)},\"mats\":{Names(mr.sharedMaterials)},\"shadow\":{(mr.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.Off ? 0 : 1)}");
            if (t.TryGetComponent<Light>(out var li)) b.Append($",\"light\":{{\"range\":{N(li.range)},\"intensity\":{N(li.intensity)},\"color\":{Col(li.color.linear)}}}");
            if (t.GetComponent<ParticleSystem>()) b.Append(",\"particles\":true");

            var cols = t.GetComponents<Collider>().Select(c => c switch
            {
                BoxCollider x => $"{{\"k\":\"box\",\"c\":{Pos(x.center)},\"size\":{Vec(x.size)},\"trigger\":{(x.isTrigger ? 1 : 0)}}}",
                SphereCollider x => $"{{\"k\":\"sphere\",\"c\":{Pos(x.center)},\"rad\":{N(x.radius)},\"trigger\":{(x.isTrigger ? 1 : 0)}}}",
                CapsuleCollider x => $"{{\"k\":\"capsule\",\"c\":{Pos(x.center)},\"rad\":{N(x.radius)},\"h\":{N(x.height)},\"dir\":{x.direction},\"trigger\":{(x.isTrigger ? 1 : 0)}}}",
                MeshCollider x => $"{{\"k\":\"mesh\",\"mesh\":{Id(x.sharedMesh)},\"trigger\":0}}",
                _ => null,
            }).Where(x => x != null).ToArray();
            if (cols.Length > 0) b.Append(",\"cols\":" + Arr(cols));

            string Ref(Transform x) => x ? ids[x].ToString() : "-1";
            if (t.TryGetComponent<StationView>(out var st)) b.Append($",\"station\":{{\"kind\":{S(st.kind.ToString())},\"title\":{S(st.title)},\"item\":{S(st.item)},\"owner\":{(st.owner ? ids[st.owner.transform] : -1)},\"parts\":{Arr(st.parts.Select(Ref))}}}");
            if (t.TryGetComponent<VillagerView>(out var vv)) b.Append($",\"villager\":{{\"person\":{S(vv.person)},\"role\":{S(vv.role)},\"spots\":{Arr(vv.spots.Select(Pos))},\"yaws\":{Arr(vv.yaws.Select(y => N(-y)))}}}");
            if (t.TryGetComponent<Stroller>(out var sr)) b.Append($",\"stroller\":{Arr(sr.stops.Select(Pos))}");
            if (t.TryGetComponent<BeastView>(out var bv)) b.Append($",\"beast\":{{\"kind\":{S(bv.kind.ToString())},\"camp\":{(bv.camp ? 1 : 0)},\"hop\":{Arr((bv.hop ?? new Transform[0]).Select(Ref))}}}");
            if (t.GetComponent<CowView>()) b.Append(",\"cow\":true");
            if (t.TryGetComponent<SwingDoor>(out var sd)) b.Append($",\"door\":{Ref(sd.leaf)}");
            if (t.TryGetComponent<SkyBird>(out var sb)) b.Append($",\"skybird\":{{\"l\":{Ref(sb.wingL)},\"r\":{Ref(sb.wingR)},\"centre\":{Pos(sb.centre)},\"radius\":{N(sb.radius)},\"speed\":{N(-sb.speed)},\"phase\":{N(sb.phase)}}}");
            if (t.TryGetComponent<UnityEngine.AI.NavMeshAgent>(out var ag)) b.Append($",\"agent\":{{\"speed\":{N(ag.speed)},\"radius\":{N(ag.radius * t.lossyScale.x)}}}");

            bool figure = t.TryGetComponent<Animator>(out _);
            if (figure) b.Append(",\"figure\":" + Figure(t));
            b.Append("}");
            nodes.Add(b.ToString());
            // a figure's skeleton comes from its own GLB; what hangs on the bones is listed in "figure"
            if (!figure) foreach (Transform c in t) Walk(c);
        }

        static string Figure(Transform t)
        {
            var anim = t.GetComponentInParent<ActorAnimator>(true);
            string model = anim ? Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(anim.clips[0])) : t.name;
            var skins = t.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var bones = new HashSet<Transform>(skins.SelectMany(s => s.bones));
            var worn = t.GetComponentsInChildren<MeshRenderer>(true);
            return $"{{\"model\":{S(model)},\"clips\":{Arr((anim ? anim.names : new string[0]).Select(S))}," +
                $"\"skins\":{Arr(skins.Select(s => $"{{\"name\":{S(s.name)},\"mats\":{Names(s.sharedMaterials)}}}"))}," +
                $"\"worn\":{Arr(worn.Select(w => $"{{\"name\":{S(w.name)},\"bone\":{S(w.transform.parent.name)},\"known\":{(bones.Contains(w.transform.parent) ? 1 : 0)},{Trs(w.transform)},\"mesh\":{Id(w.GetComponent<MeshFilter>().sharedMesh)},\"mats\":{Names(w.sharedMaterials)}}}"))}}}";
        }

        static void DumpMeshes()
        {
            using var w = new BinaryWriter(File.Create(Out + "meshes.bin"));
            w.Write(meshes.Count);
            foreach (var m in meshes)
            {
                Vector3[] v = m.vertices, n = m.normals;
                Vector4[] tan = m.tangents;
                Vector2[] uv = m.uv;
                Color[] c = m.colors;
                w.Write(m.name);
                w.Write(v.Length);
                w.Write(n.Length == v.Length); w.Write(tan.Length == v.Length); w.Write(uv.Length == v.Length); w.Write(c.Length == v.Length);
                foreach (var p in v) { w.Write(-p.x); w.Write(p.y); w.Write(p.z); }
                if (n.Length == v.Length) foreach (var p in n) { w.Write(-p.x); w.Write(p.y); w.Write(p.z); }
                if (tan.Length == v.Length) foreach (var p in tan) { w.Write(-p.x); w.Write(p.y); w.Write(p.z); w.Write(-p.w); }
                if (uv.Length == v.Length) foreach (var p in uv) { w.Write(p.x); w.Write(1 - p.y); }
                if (c.Length == v.Length) foreach (var p in c) { w.Write(p.r); w.Write(p.g); w.Write(p.b); w.Write(p.a); }
                w.Write(m.subMeshCount);
                for (int i = 0; i < m.subMeshCount; i++)
                {
                    var tri = m.GetTriangles(i);
                    w.Write(tri.Length);
                    for (int k = 0; k < tri.Length; k += 3) { w.Write(tri[k]); w.Write(tri[k + 1]); w.Write(tri[k + 2]); }
                }
            }
        }

        static string Tex(Texture t)
        {
            if (!t) return null;
            var path = AssetDatabase.GetAssetPath(t);
            if (path.StartsWith("Assets/Art/Textures/")) return Path.GetFileName(path);
            if (texs.TryGetValue(t, out var name)) return name;
            name = $"{Path.GetFileNameWithoutExtension(path)}_{t.name}.png";
            foreach (var ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
            var rt = RenderTexture.GetTemporary(t.width, t.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(t, rt);
            var old = RenderTexture.active;
            RenderTexture.active = rt;
            var copy = new Texture2D(t.width, t.height, TextureFormat.RGBA32, false);
            copy.ReadPixels(new Rect(0, 0, t.width, t.height), 0, 0);
            copy.Apply();
            RenderTexture.active = old;
            RenderTexture.ReleaseTemporary(rt);
            File.WriteAllBytes(Out + "Textures/" + name, copy.EncodeToPNG());
            return texs[t] = name;
        }

        static void DumpMaterials()
        {
            string[] floats = { "_BumpScale", "_Smoothness", "_Metallic", "_NightGlow", "_Cutoff", "_Wind", "_SeasonAmt", "_SnowAmt", "_Deciduous", "_UpNormal", "_Cull" };
            var o = new List<string>();
            foreach (var (name, m) in mats)
            {
                if (m.shader.name != "Sloboda/Lit") { o.Add($"{S(name)}:{{\"shader\":{S(m.shader.name)}}}"); Debug.Log($"SLOBODA material {name} uses {m.shader.name}"); continue; }
                var st = m.GetTextureScale("_BaseMap");
                o.Add($"{S(name)}:{{\"shader\":\"lit\",\"base\":{S(Tex(m.GetTexture("_BaseMap")))},\"normal\":{S(m.IsKeywordEnabled("_NORMALMAP") ? Tex(m.GetTexture("_BumpMap")) : null)},\"scale\":[{N(st.x)},{N(st.y)}]," +
                    $"\"color\":{Col(m.GetColor("_BaseColor").linear)},\"leaf\":{Col(m.GetColor("_LeafColor").linear)},\"emission\":{Col(m.GetColor("_EmissionColor"))},\"cut\":{(m.IsKeywordEnabled("_ALPHATEST_ON") ? 1 : 0)}," +
                    string.Join(",", floats.Select(f => $"\"{f.Substring(1)}\":{N(m.GetFloat(f))}")) + "}");
            }
            File.WriteAllText(Out + "materials.json", "{\n" + string.Join(",\n", o) + "\n}");
        }

        static void DumpTerrain(Terrain t)
        {
            var d = t.terrainData;
            int res = d.heightmapResolution, ar = d.alphamapResolution, dr = d.detailResolution;
            var h = d.GetHeights(0, 0, res, res);
            // rows run along z; x runs from west to east as in Unity (Godot's importer mirrors it)
            using (var w = new BinaryWriter(File.Create(Out + "height.bin")))
                for (int z = 0; z < res; z++) for (int x = 0; x < res; x++) w.Write(h[z, x] * d.size.y + t.transform.position.y);
            var am = d.GetAlphamaps(0, 0, ar, ar);
            var tex = new Texture2D(ar, ar, TextureFormat.RGB24, false, true);
            var px = new Color32[ar * ar];
            byte B(float f) => (byte)Mathf.RoundToInt(Mathf.Clamp01(f) * 255);
            // path, woods, sand; grass is the rest. Written top row first = lowest z, so flip.
            for (int z = 0; z < ar; z++) for (int x = 0; x < ar; x++) px[(ar - 1 - z) * ar + x] = new Color32(B(am[z, x, 1]), B(am[z, x, 2]), B(am[z, x, 3]), 255);
            tex.SetPixels32(px);
            File.WriteAllBytes(Out + "splat.png", tex.EncodeToPNG());
            var protos = new List<string>();
            using (var w = new BinaryWriter(File.Create(Out + "detail.bin")))
                for (int i = 0; i < d.detailPrototypes.Length; i++)
                {
                    var p = d.detailPrototypes[i];
                    protos.Add($"{{\"mesh\":{Id(p.prototype.GetComponent<MeshFilter>().sharedMesh)},\"mats\":{Names(p.prototype.GetComponent<MeshRenderer>().sharedMaterials)},\"wMin\":{N(p.minWidth)},\"wMax\":{N(p.maxWidth)},\"hMin\":{N(p.minHeight)},\"hMax\":{N(p.maxHeight)}}}");
                    var l = d.GetDetailLayer(0, 0, dr, dr, i);
                    for (int z = 0; z < dr; z++) for (int x = 0; x < dr; x++) w.Write((byte)Mathf.Clamp(l[z, x], 0, 255));
                }
            var q = t.transform.position;
            File.WriteAllText(Out + "terrain.json", $"{{\"res\":{res},\"splat\":{ar},\"detail\":{dr},\"size\":{N(d.size.x)},\"minX\":{N(q.x)},\"minZ\":{N(q.z)},\"protos\":{Arr(protos)}}}");
        }
    }
}
