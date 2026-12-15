using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

public static class TreeGroundFixMenu
{
    private static readonly string[] Keywords =
    {
        "tree", "сосна", "ялина", "акація", "дуб", "берез", "верб", "лип", "клен", "дрова"
    };

    private static bool IsTreeObject(Transform tr)
    {
        string n = tr.name.ToLowerInvariant();
        if (Keywords.Any(k => n.Contains(k)))
            return true;

        foreach (var comp in tr.GetComponents<Component>())
        {
            if (comp == null) continue;
            var t = comp.GetType();
            if (t.Name == "StationView")
            {
                var fi = t.GetField("Kind");
                if (fi != null)
                {
                    var val = fi.GetValue(comp);
                    if (val != null && string.Equals(val.ToString(), "Timber", StringComparison.OrdinalIgnoreCase))
                        return true;
                }

                var pi = t.GetProperty("Kind");
                if (pi != null && pi.GetIndexParameters().Length == 0)
                {
                    var val = pi.GetValue(comp);
                    if (val != null && string.Equals(val.ToString(), "Timber", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
        }
        return false;
    }

    [MenuItem("Usivka3D/Snap Trees To Terrain")]
    public static void SnapTrees()
    {
        var terrain = UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include)
            .FirstOrDefault(t => t.terrainData != null);
        if (terrain == null)
        {
            Debug.LogWarning("[TreeFix] Terrain not found.");
            return;
        }

        var trees = UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include)
            .Where(IsTreeObject)
            .ToArray();

        float sinkOffset = -0.15f;
        int moved = 0;

        foreach (var tr in trees)
        {
            float groundY = terrain.SampleHeight(tr.position) + terrain.transform.position.y;
            float targetY = groundY + sinkOffset;
            if (Mathf.Abs(tr.position.y - targetY) > 0.05f)
            {
                Undo.RecordObject(tr, "Snap Tree To Terrain");
                var p = tr.position;
                p.y = targetY;
                tr.position = p;
                moved++;
            }
        }

        Debug.Log($"[TreeFix] Snapped {moved} of {trees.Length} tree/timber objects to terrain.");
    }
}