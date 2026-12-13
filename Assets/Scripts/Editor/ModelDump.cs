using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
namespace Sloboda.EditorTools
{
    public static class ModelDump
    {
        public static void Run()
        {
            var sb = new StringBuilder();
            foreach (var g in AssetDatabase.FindAssets("", new[] { "Assets/Art/Models" }))
            {
                var p = AssetDatabase.GUIDToAssetPath(g);
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                if (!go) continue;
                var inst = Object.Instantiate(go);
                var rs = inst.GetComponentsInChildren<Renderer>();
                var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                sb.AppendLine($"## {p} importer={AssetImporter.GetAtPath(p).GetType().Name} bounds c={b.center} s={b.size}");
                sb.AppendLine(" comps: " + string.Join(",", inst.GetComponentsInChildren<Component>().Where(c => c is Animator || c is Animation).Select(c => c.GetType().Name + "@" + c.name)));
                foreach (var r in rs) sb.AppendLine($"  R {r.name} {r.GetType().Name} tris={(r is SkinnedMeshRenderer s ? s.sharedMesh : r.GetComponent<MeshFilter>().sharedMesh).triangles.Length / 3} pos={r.transform.position} rot={r.transform.eulerAngles} scl={r.transform.lossyScale} b={r.bounds.size} mats={string.Join("|", r.sharedMaterials.Select(m => m.name + ":" + m.shader.name))}");
                var clips = AssetDatabase.LoadAllAssetsAtPath(p).OfType<AnimationClip>().ToArray();
                sb.AppendLine("  clips " + string.Join(",", clips.Take(3).Select(c => c.name + " len" + c.length + " legacy" + c.legacy + " loop" + c.isLooping)) + " n=" + clips.Length);
                var smr = inst.GetComponentInChildren<SkinnedMeshRenderer>();
                if (smr) sb.AppendLine("  bones " + string.Join(",", inst.GetComponentsInChildren<SkinnedMeshRenderer>().SelectMany(x => x.bones).Distinct().Select(t => $"{t.name}{t.position}")));
                Object.DestroyImmediate(inst);
            }
            System.IO.File.WriteAllText("TestResults/models.txt", sb.ToString());
        }
    }
}
