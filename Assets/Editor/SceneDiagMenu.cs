using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

public static class SceneDiagMenu
{
    [MenuItem("Usivka3D/Diagnose Scene")]
    public static void Diagnose()
    {
        // 1. Terrain & bounds
        var terrains = Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include);
        Debug.Log($"[Diag] Terrains count: {terrains.Length}");
        foreach (var t in terrains)
        {
            var td = t.terrainData;
            var size = td != null ? td.size : Vector3.zero;
            Debug.Log($"[Diag] Terrain '{t.name}' active={t.gameObject.activeInHierarchy} pos={t.transform.position} size={size}");
        }

        // 2. River / FishingWater
        var waterLike = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include)
            .Where(tr => tr.name.ToLower().Contains("river") || tr.name.ToLower().Contains("water") || tr.name.ToLower().Contains("flood"))
            .ToArray();
        foreach (var w in waterLike)
        {
            var rend = w.GetComponent<Renderer>();
            var col = w.GetComponent<Collider>();
            Debug.Log($"[Diag] WaterObj '{w.name}' active={w.gameObject.activeInHierarchy} pos={w.position} scale={w.localScale} rend={(rend ? rend.enabled.ToString() : "none")} col={(col ? col.enabled.ToString() : "none")}");
        }

        // 3. Floating trees (objects with "Tree" in name)
        var trees = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include)
            .Where(tr => tr.name.ToLower().Contains("tree"))
            .Take(30)
            .ToArray();
        var mainTerrain = terrains.FirstOrDefault(t => t.terrainData != null);
        foreach (var tr in trees)
        {
            float gapInfo = float.NaN;
            if (mainTerrain != null)
            {
                float groundY = mainTerrain.SampleHeight(tr.position) + mainTerrain.transform.position.y;
                gapInfo = tr.position.y - groundY;
            }
            Debug.Log($"[Diag] Tree '{tr.name}' active={tr.gameObject.activeInHierarchy} pos={tr.position} yAboveTerrain={gapInfo:F2}");
        }

        // 4. NavMeshAgents off NavMesh
        var agents = Object.FindObjectsByType<NavMeshAgent>(FindObjectsInactive.Include);
        int offCount = 0;
        foreach (var ag in agents)
        {
            bool sampled = NavMesh.SamplePosition(ag.transform.position, out var hit, 5f, NavMesh.AllAreas);
            float dist = sampled ? Vector3.Distance(ag.transform.position, hit.position) : -1f;
            if (!sampled || dist > 1.5f)
            {
                offCount++;
                Debug.LogWarning($"[Diag] OffNavMesh Agent '{ag.name}' active={ag.gameObject.activeInHierarchy} enabled={ag.enabled} pos={ag.transform.position} sampled={sampled} dist={dist:F2}");
            }
        }
        Debug.Log($"[Diag] Total NavMeshAgents: {agents.Length}, suspicious/off: {offCount}");
    }
}