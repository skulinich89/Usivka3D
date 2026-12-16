using System;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Usivka3D.EditorTools
{
    public static class SupiyPlayableBoundsExpander
    {
        private const float TargetSpanXZ = 8200f;
        private const float TargetHalfSpanXZ = TargetSpanXZ * 0.5f; // 4100f

        [MenuItem("Usivka3D/Hydrology/Expand Playable Bounds to 8200x8200m")]
        public static void ExpandPlayableBounds()
        {
#pragma warning disable CS0162
#if !USIVKA_ALLOW_LEGACY_TOOLS
            EditorUtility.DisplayDialog("Заблоковано (D05D-1)",
                "Цей інструмент може знищити D04/D05A. Деталі: D05D1_Safeguards_Report.md",
                "OK");
            return;
#endif
            Terrain terrain = UnityEngine.Object.FindAnyObjectByType<Terrain>();
            Vector3 centerXZ = Vector3.zero;
            float minY = -200f;
            float maxY = 200f;

            if (terrain != null && terrain.terrainData != null)
            {
                Vector3 tPos = terrain.transform.position;
                Vector3 tSize = terrain.terrainData.size;
                centerXZ = new Vector3(
                    tPos.x + Mathf.Max(tSize.x, TargetSpanXZ) * 0.5f,
                    0f,
                    tPos.z + Mathf.Max(tSize.z, TargetSpanXZ) * 0.5f
                );

                GameObject reliefMod = GameObject.Find("Supiy_Relief_Modifier");
                if (reliefMod != null)
                {
                    centerXZ.x = reliefMod.transform.position.x;
                    centerXZ.z = reliefMod.transform.position.z;
                }

                minY = Mathf.Min(minY, tPos.y - 50f);
                maxY = Mathf.Max(maxY, tPos.y + tSize.y + 100f);
            }

            Bounds targetBounds = new Bounds(
                new Vector3(centerXZ.x, (minY + maxY) * 0.5f, centerXZ.z),
                new Vector3(TargetSpanXZ, maxY - minY, TargetSpanXZ)
            );

            int disabledColliders = 0;
            Collider[] colliders = UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsInactive.Exclude);
            for (int i = 0; i < colliders.Length; i++)
            {
                Collider col = colliders[i];
                if (col == null || col is TerrainCollider || col.isTrigger)
                {
                    continue;
                }

                Renderer rend = col.GetComponent<Renderer>();
                bool invisible = rend == null || !rend.enabled;
                if (!invisible)
                {
                    continue;
                }

                string objName = col.gameObject.name.ToLowerInvariant();
                bool looksLikeBoundary =
                    objName.Contains("wall") ||
                    objName.Contains("border") ||
                    objName.Contains("bound") ||
                    objName.Contains("limit") ||
                    objName.Contains("barrier") ||
                    objName.Contains("edge");

                Vector3 c = col.bounds.center;
                Vector3 s = col.bounds.size;
                bool hugeSpan = s.x > 100f || s.z > 100f;
                bool onOldLandEdge =
                    (Mathf.Abs(c.x - (-98f)) < 3f && s.z > 50f) ||
                    (Mathf.Abs(c.x - 318f) < 3f && s.z > 50f) ||
                    (Mathf.Abs(c.z - (-328f)) < 3f && s.x > 50f) ||
                    (Mathf.Abs(c.z - 37f) < 10f && s.x > 50f);

                if (looksLikeBoundary || hugeSpan || onOldLandEdge)
                {
                    Undo.RecordObject(col, "Disable Old Playable Boundary Collider");
                    col.gameObject.SetActive(false);
                    disabledColliders++;
                    Debug.Log(
                        $"[Usivka3D.BoundsExpand] Вимкнено невидимий бар'єр: {col.gameObject.name} (center={c}, size={s})",
                        col.gameObject
                    );
                }
            }

            int updatedFields = ExpandSceneComponentBounds(targetBounds);
            int matchedScriptLines = ScanScriptsForHardcodedLimits();

            Debug.Log(
                $"[Usivka3D.Hydrology] Межі розширено до {TargetSpanXZ}×{TargetSpanXZ} m: " +
                $"вимкнено обмежувачів={disabledColliders}, оновлено полів={updatedFields}, " +
                $"рядків із потенційними межами у скриптах={matchedScriptLines}.",
                terrain != null ? (UnityEngine.Object)terrain : null
            );
#pragma warning restore CS0162
        }

        private static int ExpandSceneComponentBounds(Bounds targetBounds)
        {
            int updatedCount = 0;
            MonoBehaviour[] behaviours = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include);

            Regex boundFieldRegex = new Regex(
                @"(worldsize|mapsize|playablebounds|worldbounds|bounds|minx|maxx|minz|maxz|worldradius|maxradius|limitradius|halfsize|mapradius)",
                RegexOptions.IgnoreCase | RegexOptions.Compiled
            );

            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour mb = behaviours[i];
                if (mb == null)
                {
                    continue;
                }

                Type t = mb.GetType();
                FieldInfo[] fields = t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                for (int f = 0; f < fields.Length; f++)
                {
                    FieldInfo field = fields[f];
                    if (!boundFieldRegex.IsMatch(field.Name))
                    {
                        continue;
                    }

                    object val = field.GetValue(mb);
                    if (val == null)
                    {
                        continue;
                    }

                    if (field.FieldType == typeof(Bounds))
                    {
                        Bounds b = (Bounds)val;
                        if (b.size.x < TargetSpanXZ || b.size.z < TargetSpanXZ)
                        {
                            Undo.RecordObject(mb, "Expand Bounds to 8200x8200m");
                            field.SetValue(mb, targetBounds);
                            EditorUtility.SetDirty(mb);
                            updatedCount++;
                            Debug.Log($"[Usivka3D.BoundsExpand] {mb.GetType().Name} ({mb.name}).{field.Name} (Bounds) -> {targetBounds}");
                        }
                    }
                    else if (field.FieldType == typeof(Vector2))
                    {
                        Vector2 v2 = (Vector2)val;
                        if (Mathf.Abs(v2.x) < TargetSpanXZ || Mathf.Abs(v2.y) < TargetSpanXZ)
                        {
                            Undo.RecordObject(mb, "Expand Vector2 to 8200x8200m");
                            field.SetValue(mb, new Vector2(TargetSpanXZ, TargetSpanXZ));
                            EditorUtility.SetDirty(mb);
                            updatedCount++;
                            Debug.Log($"[Usivka3D.BoundsExpand] {mb.GetType().Name} ({mb.name}).{field.Name} (Vector2) -> ({TargetSpanXZ}, {TargetSpanXZ})");
                        }
                    }
                    else if (field.FieldType == typeof(float))
                    {
                        float fVal = (float)val;
                        string lower = field.Name.ToLowerInvariant();
                        if (lower.Contains("minx") && fVal > targetBounds.min.x)
                        {
                            Undo.RecordObject(mb, "Expand minX");
                            field.SetValue(mb, targetBounds.min.x);
                            EditorUtility.SetDirty(mb);
                            updatedCount++;
                            Debug.Log($"[Usivka3D.BoundsExpand] {mb.GetType().Name} ({mb.name}).{field.Name} -> {targetBounds.min.x}");
                        }
                        else if (lower.Contains("maxx") && fVal < targetBounds.max.x)
                        {
                            Undo.RecordObject(mb, "Expand maxX");
                            field.SetValue(mb, targetBounds.max.x);
                            EditorUtility.SetDirty(mb);
                            updatedCount++;
                            Debug.Log($"[Usivka3D.BoundsExpand] {mb.GetType().Name} ({mb.name}).{field.Name} -> {targetBounds.max.x}");
                        }
                        else if (lower.Contains("minz") && fVal > targetBounds.min.z)
                        {
                            Undo.RecordObject(mb, "Expand minZ");
                            field.SetValue(mb, targetBounds.min.z);
                            EditorUtility.SetDirty(mb);
                            updatedCount++;
                            Debug.Log($"[Usivka3D.BoundsExpand] {mb.GetType().Name} ({mb.name}).{field.Name} -> {targetBounds.min.z}");
                        }
                        else if (lower.Contains("maxz") && fVal < targetBounds.max.z)
                        {
                            Undo.RecordObject(mb, "Expand maxZ");
                            field.SetValue(mb, targetBounds.max.z);
                            EditorUtility.SetDirty(mb);
                            updatedCount++;
                            Debug.Log($"[Usivka3D.BoundsExpand] {mb.GetType().Name} ({mb.name}).{field.Name} -> {targetBounds.max.z}");
                        }
                        else if (lower.Contains("half") && fVal < TargetHalfSpanXZ)
                        {
                            Undo.RecordObject(mb, "Expand Half Span");
                            field.SetValue(mb, TargetHalfSpanXZ);
                            EditorUtility.SetDirty(mb);
                            updatedCount++;
                            Debug.Log($"[Usivka3D.BoundsExpand] {mb.GetType().Name} ({mb.name}).{field.Name} -> {TargetHalfSpanXZ}");
                        }
                        else if ((lower.Contains("radius") || lower.Contains("size")) && fVal < TargetSpanXZ)
                        {
                            float newVal = lower.Contains("radius") ? TargetHalfSpanXZ : TargetSpanXZ;
                            Undo.RecordObject(mb, "Expand Radius/Size");
                            field.SetValue(mb, newVal);
                            EditorUtility.SetDirty(mb);
                            updatedCount++;
                            Debug.Log($"[Usivka3D.BoundsExpand] {mb.GetType().Name} ({mb.name}).{field.Name} -> {newVal}");
                        }
                    }
                }
            }

            return updatedCount;
        }

        private static int ScanScriptsForHardcodedLimits()
        {
            string scriptsRoot = Path.Combine(Application.dataPath, "Scripts");
            if (!Directory.Exists(scriptsRoot))
            {
                return 0;
            }

            string[] csFiles = Directory.GetFiles(scriptsRoot, "*.cs", SearchOption.AllDirectories);
            Regex pattern = new Regex(
                @"(Mathf\.Clamp|Clamp\(|minX|maxX|minZ|maxZ|boundary|bounds|maxDistance|playable)",
                RegexOptions.IgnoreCase | RegexOptions.Compiled
            );

            int totalMatches = 0;
            for (int i = 0; i < csFiles.Length; i++)
            {
                string filePath = csFiles[i];
                if (filePath.EndsWith("SupiyPlayableBoundsExpander.cs") ||
                    filePath.EndsWith("UsivkaSceneAnalyzer.cs"))
                {
                    continue;
                }

                string[] lines = File.ReadAllLines(filePath);
                for (int lineIdx = 0; lineIdx < lines.Length; lineIdx++)
                {
                    if (pattern.IsMatch(lines[lineIdx]))
                    {
                        totalMatches++;
                    }
                }
            }

            return totalMatches;
        }
    }
}