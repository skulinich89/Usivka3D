using System;
using System.Linq;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

public static class UsivkaWorldFixer
{
    private static readonly string[] TreeKeywords =
    {
        "tree", "сосна", "ялина", "акація", "дуб", "берез", "верб", "лип", "клен", "дрова"
    };

    private static Terrain GetMainTerrain()
    {
        return UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include)
            .FirstOrDefault(t => t.terrainData != null);
    }

    private static bool IsTreeObject(Transform tr)
    {
        string n = tr.name.ToLowerInvariant();
        if (TreeKeywords.Any(k => n.Contains(k)))
            return true;

        foreach (var comp in tr.GetComponents<Component>())
        {
            if (comp == null) continue;
            var t = comp.GetType();
            if (t.Name == "StationView")
            {
                var fi = t.GetField("Kind");
                if (fi != null && string.Equals(fi.GetValue(comp)?.ToString(), "Timber", StringComparison.OrdinalIgnoreCase))
                    return true;

                var pi = t.GetProperty("Kind");
                if (pi != null && pi.GetIndexParameters().Length == 0 &&
                    string.Equals(pi.GetValue(comp)?.ToString(), "Timber", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        return false;
    }

    private static float GetGroundY(Terrain terrain, Vector3 worldPos)
    {
        // Спочатку пробуємо Raycast зверху вниз по колайдерах/рельєфу (ігноруючи воду/тригери)
        Vector3 rayOrigin = new Vector3(worldPos.x, worldPos.y + 80f, worldPos.z);
        var hits = Physics.RaycastAll(rayOrigin, Vector3.down, 200f, ~0, QueryTriggerInteraction.Ignore);
        if (hits != null && hits.Length > 0)
        {
            var best = hits
                .Where(h => !h.collider.name.ToLowerInvariant().Contains("water") &&
                             !h.collider.name.ToLowerInvariant().Contains("river"))
                .OrderByDescending(h => h.point.y)
                .FirstOrDefault();
            if (best.collider != null)
                return best.point.y;
        }

        if (terrain != null)
            return terrain.SampleHeight(worldPos) + terrain.transform.position.y;

        return worldPos.y;
    }

    [MenuItem("Usivka3D/World Fixer/1. Full Audit (Terrain, River, Trees, NavMesh)")]
    public static void FullAudit()
    {
        var terrain = GetMainTerrain();
        if (terrain != null)
        {
            var b = terrain.terrainData.bounds;
            Vector3 min = terrain.transform.position;
            Vector3 max = min + terrain.terrainData.size;
            Debug.Log($"[Audit] Terrain '{terrain.name}' size={terrain.terrainData.size} worldX=[{min.x:F1}..{max.x:F1}] worldZ=[{min.z:F1}..{max.z:F1}] boundsY=[{b.min.y:F2}..{b.max.y:F2}]");
        }
        else
        {
            Debug.LogWarning("[Audit] Terrain not found!");
        }

        var waterObjs = UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include)
            .Where(t => t.name.ToLowerInvariant().Contains("river") || t.name.ToLowerInvariant().Contains("water"))
            .ToArray();
        foreach (var w in waterObjs)
        {
            var rend = w.GetComponentInChildren<Renderer>(true);
            float tY = terrain != null ? terrain.SampleHeight(w.position) + terrain.transform.position.y : 0f;
            Debug.Log($"[Audit] Water '{w.name}' active={w.gameObject.activeInHierarchy} pos={w.position} scale={w.localScale} terrainYAtPos={tY:F2} hasRend={(rend != null)} rendEnabled={(rend && rend.enabled)}");
        }

        var surfaces = UnityEngine.Object.FindObjectsByType<NavMeshSurface>(FindObjectsInactive.Include);
        Debug.Log($"[Audit] NavMeshSurface count: {surfaces.Length}");
        foreach (var s in surfaces)
        {
            Debug.Log($"[Audit] NavMeshSurface '{s.name}' active={s.gameObject.activeInHierarchy} collect={s.collectObjects} size={s.size} center={s.center} hasData={(s.navMeshData != null)}");
        }

        var agents = UnityEngine.Object.FindObjectsByType<NavMeshAgent>(FindObjectsInactive.Include);
        int off = 0;
        foreach (var ag in agents)
        {
            bool ok = NavMesh.SamplePosition(ag.transform.position, out var hit, 8f, NavMesh.AllAreas);
            float d = ok ? Vector3.Distance(ag.transform.position, hit.position) : -1f;
            if (!ok || d > 1.5f)
            {
                off++;
                Debug.LogWarning($"[Audit] Agent '{ag.name}' pos={ag.transform.position} sampled={ok} dist={d:F2}");
            }
        }
        Debug.Log($"[Audit] Agents total={agents.Length}, off/suspicious={off}");
    }

    [MenuItem("Usivka3D/World Fixer/2. Ground All Trees (Raycast + Bounds)")]
    public static void GroundAllTrees()
    {
#pragma warning disable CS0162
#if !USIVKA_ALLOW_LEGACY_TOOLS
        EditorUtility.DisplayDialog("Заблоковано (D05D-1)",
            "Цей інструмент може знищити D04/D05A. Деталі: D05D1_Safeguards_Report.md",
            "OK");
        return;
#endif
        var terrain = GetMainTerrain();
        var trees = UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include)
            .Where(IsTreeObject)
            .ToArray();

        int moved = 0;
        foreach (var tr in trees)
        {
            float groundY = GetGroundY(terrain, tr.position);

            // Якщо у дерева є рендерери з bounds нижче pivot — враховуємо різницю
            float bottomOffset = 0f;
            var renderers = tr.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length > 0)
            {
                float minBoundsY = renderers.Min(r => r.bounds.min.y);
                if (!float.IsInfinity(minBoundsY) && minBoundsY < tr.position.y)
                    bottomOffset = tr.position.y - minBoundsY;
            }

            float targetY = groundY + bottomOffset - 0.1f;
            if (Mathf.Abs(tr.position.y - targetY) > 0.03f)
            {
                Undo.RecordObject(tr, "Ground Tree");
                var p = tr.position;
                p.y = targetY;
                tr.position = p;
                moved++;
            }
        }

        Debug.Log($"[FixTrees] Adjusted {moved} of {trees.Length} tree objects.");
#pragma warning restore CS0162
    }

    [MenuItem("Usivka3D/World Fixer/3. Expand NavMeshSurface To 8200x8200 & Bake")]
    public static void ExpandAndBakeNavMesh()
    {
#pragma warning disable CS0162
#if !USIVKA_ALLOW_LEGACY_TOOLS
        EditorUtility.DisplayDialog("Заблоковано (D05D-1)",
            "Цей інструмент може знищити D04/D05A. Деталі: D05D1_Safeguards_Report.md",
            "OK");
        return;
#endif
        var surfaces = UnityEngine.Object.FindObjectsByType<NavMeshSurface>(FindObjectsInactive.Include);
        if (surfaces.Length == 0)
        {
            Debug.LogWarning("[FixNavMesh] No NavMeshSurface found in scene.");
            return;
        }

        foreach (var s in surfaces)
        {
            Undo.RecordObject(s, "Expand NavMeshSurface");
            s.collectObjects = CollectObjects.All;
            s.size = new Vector3(8200f, 120f, 8200f);
            s.center = new Vector3(0f, 0f, 0f);
            s.BuildNavMesh();
            Debug.Log($"[FixNavMesh] Built NavMesh on '{s.name}' with size {s.size}.");
        }
#pragma warning restore CS0162
    }

    [MenuItem("Usivka3D/World Fixer/4. Snap Agents To NavMesh (Radius 25m)")]
    public static void SnapAgentsWide()
    {
#pragma warning disable CS0162
#if !USIVKA_ALLOW_LEGACY_TOOLS
        EditorUtility.DisplayDialog("Заблоковано (D05D-1)",
            "Цей інструмент може знищити D04/D05A. Деталі: D05D1_Safeguards_Report.md",
            "OK");
        return;
#endif
        var agents = UnityEngine.Object.FindObjectsByType<NavMeshAgent>(FindObjectsInactive.Include);
        int moved = 0;
        foreach (var ag in agents)
        {
            var pos = ag.transform.position;
            if (NavMesh.SamplePosition(pos, out var hit, 25f, NavMesh.AllAreas))
            {
                if (Vector3.Distance(pos, hit.position) > 0.25f)
                {
                    Undo.RecordObject(ag.transform, "Snap Agent To NavMesh");
                    ag.transform.position = hit.position;
                    moved++;
                }
            }
            else
            {
                Debug.LogWarning($"[FixAgents] No NavMesh within 25m for '{ag.name}' at {pos}");
            }
        }
        Debug.Log($"[FixAgents] Snapped {moved} of {agents.Length} agents.");
#pragma warning restore CS0162
    }
}