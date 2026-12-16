using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Usivka3D.EditorTools
{
    public static class SupiyFloodplainAutoSetup
    {
        private const string ModifierTypeName = "Usivka3D.Hydrology.SupiyTerrainReliefModifier";
        private const string ConfigAssetPath = "Assets/Scripts/Hydrology/HydrologyStateConfig.asset";

        [MenuItem("Usivka3D/Hydrology/Auto Configure & Apply Floodplain Relief")]
        public static void AutoConfigureAndApply()
        {
#pragma warning disable CS0162
#if !USIVKA_ALLOW_LEGACY_TOOLS
            EditorUtility.DisplayDialog("Заблоковано (D05D-1)",
                "Цей інструмент може знищити D04/D05A. Деталі: D05D1_Safeguards_Report.md",
                "OK");
            return;
#endif
            Terrain terrain = UnityEngine.Object.FindAnyObjectByType<Terrain>();
            if (terrain == null || terrain.terrainData == null)
            {
                Debug.LogError("[Usivka3D.Hydrology] Не знайдено активний Terrain з TerrainData у сцені.");
                return;
            }

            string terrainAssetPath = AssetDatabase.GetAssetPath(terrain.terrainData);
            string terrainAssetGuid = string.IsNullOrEmpty(terrainAssetPath)
                ? string.Empty
                : AssetDatabase.AssetPathToGUID(terrainAssetPath);
            if (string.Equals(terrainAssetPath, "Assets/Generated/Terrain_Final_4097.asset", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(terrainAssetGuid, "7ca44a898daae4c46a5f3bdb41f42702", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(terrain.terrainData.name, "Terrain_Final_4097", StringComparison.OrdinalIgnoreCase))
            {
                EditorUtility.DisplayDialog("Заблоковано (D05D-1)",
                    "Terrain_Final_4097.asset захищено від модифікації SetHeights навіть із USIVKA_ALLOW_LEGACY_TOOLS. Деталі: D05D1_Safeguards_Report.md",
                    "OK");
                Debug.LogError($"[Usivka3D.Hydrology] Заблоковано модифікацію захищеного TerrainData '{terrain.terrainData.name}' (path='{terrainAssetPath}', guid='{terrainAssetGuid}').");
                return;
            }

            GameObject modifierObj = GameObject.Find("Supiy_Relief_Modifier");
            if (modifierObj == null)
            {
                modifierObj = new GameObject("Supiy_Relief_Modifier");
                Undo.RegisterCreatedObjectUndo(modifierObj, "Create Supiy_Relief_Modifier");
            }

            modifierObj.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            modifierObj.transform.localScale = Vector3.one;

            Type modifierType = FindTypeByFullName(ModifierTypeName);
            if (modifierType == null)
            {
                Debug.LogError($"[Usivka3D.Hydrology] Не знайдено тип '{ModifierTypeName}'. Перевір наявність скрипту в Assets/Scripts/Hydrology.");
                return;
            }

            Component modifierComp = modifierObj.GetComponent(modifierType);
            if (modifierComp == null)
            {
                modifierComp = Undo.AddComponent(modifierObj, modifierType);
            }

            UnityEngine.Object configAsset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(ConfigAssetPath);
            List<Transform> crossingAnchors = FindOrCreateCrossingAnchors(modifierObj.transform, terrain);

            SerializedObject so = new SerializedObject(modifierComp);
            so.Update();

            SetObjectReference(so, "targetTerrain", terrain);
            if (configAsset != null)
            {
                SetObjectReference(so, "hydrologyConfig", configAsset);
            }

            PopulateCenterlineFromTerrain(so, terrain);
            PopulateCrossingAnchors(so, crossingAnchors);

            so.ApplyModifiedProperties();

            string report = InvokeApplyRelief(modifierComp);
            EditorUtility.SetDirty(modifierComp);
            Debug.Log($"[Usivka3D.Hydrology] {report}", modifierComp);
#pragma warning restore CS0162
        }

        private static void PopulateCenterlineFromTerrain(SerializedObject so, Terrain terrain)
        {
            SerializedProperty listProp = so.FindProperty("centerlinePoints");
            if (listProp == null || !listProp.isArray)
            {
                return;
            }

            Vector3 pos = terrain.transform.position;
            Vector3 size = terrain.terrainData.size;

            float padX = Mathf.Min(120f, size.x * 0.15f);
            float padZ = Mathf.Min(100f, size.z * 0.12f);

            float minX = pos.x + padX;
            float maxX = pos.x + size.x - padX;
            float minZ = pos.z + padZ;
            float maxZ = pos.z + size.z - padZ;

            float midX = (minX + maxX) * 0.5f;
            float spanX = Mathf.Max(40f, (maxX - minX) * 0.22f);

            // Половина ширини коридору 100..140 м -> повна ширина ~200..280 м (у межах 150-450 м)
            Vector3[] waypoints =
            {
                new Vector3(midX - spanX * 0.4f, 0f, minZ),
                new Vector3(midX + spanX * 0.6f, 0f, Mathf.Lerp(minZ, maxZ, 0.35f)),
                new Vector3(midX - spanX * 0.2f, 0f, Mathf.Lerp(minZ, maxZ, 0.70f)),
                new Vector3(midX + spanX * 0.5f, 0f, maxZ)
            };

            float[] halfWidths = { 100f, 140f, 125f, 105f };
            float[] amplitudes = { 10f, 14f, 12f, 10f };
            float[] frequencies = { 0.03f, 0.035f, 0.03f, 0.03f };

            listProp.arraySize = waypoints.Length;
            for (int i = 0; i < waypoints.Length; i++)
            {
                SerializedProperty elem = listProp.GetArrayElementAtIndex(i);
                SerializedProperty localPosProp = elem.FindPropertyRelative("localPosition");
                SerializedProperty halfWidthProp = elem.FindPropertyRelative("corridorHalfWidthM");
                SerializedProperty ampProp = elem.FindPropertyRelative("meanderAmplitudeM");
                SerializedProperty freqProp = elem.FindPropertyRelative("meanderFrequency");

                if (localPosProp != null) localPosProp.vector3Value = waypoints[i];
                if (halfWidthProp != null) halfWidthProp.floatValue = halfWidths[i];
                if (ampProp != null) ampProp.floatValue = amplitudes[i];
                if (freqProp != null) freqProp.floatValue = frequencies[i];
            }
        }

        private static List<Transform> FindOrCreateCrossingAnchors(Transform parent, Terrain terrain)
        {
            string[] names =
            {
                "Anchor_T1024_Usivka_Zghurivka",
                "Anchor_O101004_Cherevky_Zghurivka",
                "Anchor_H07_NovyiBykiv_StaryiBykiv"
            };

            Vector3 pos = terrain.transform.position;
            Vector3 size = terrain.terrainData.size;
            float cx = pos.x + size.x * 0.5f;

            Vector3[] fallbackPositions =
            {
                new Vector3(cx, pos.y, pos.z + size.z * 0.28f),
                new Vector3(cx, pos.y, pos.z + size.z * 0.52f),
                new Vector3(cx, pos.y, pos.z + size.z * 0.78f)
            };

            List<Transform> result = new List<Transform>(names.Length);
            for (int i = 0; i < names.Length; i++)
            {
                GameObject existing = GameObject.Find(names[i]);
                if (existing != null)
                {
                    result.Add(existing.transform);
                    continue;
                }

                GameObject go = new GameObject(names[i]);
                Undo.RegisterCreatedObjectUndo(go, "Create Crossing Anchor");
                go.transform.SetParent(parent, worldPositionStays: true);
                Vector3 p = fallbackPositions[i];
                p.y = pos.y + terrain.SampleHeight(p);
                go.transform.position = p;
                result.Add(go.transform);
            }

            return result;
        }

        private static void PopulateCrossingAnchors(SerializedObject so, List<Transform> anchors)
        {
            SerializedProperty listProp = so.FindProperty("lockedCrossingAnchors");
            if (listProp == null || !listProp.isArray)
            {
                return;
            }

            listProp.arraySize = anchors.Count;
            for (int i = 0; i < anchors.Count; i++)
            {
                listProp.GetArrayElementAtIndex(i).objectReferenceValue = anchors[i];
            }
        }

        private static void SetObjectReference(SerializedObject so, string propName, UnityEngine.Object value)
        {
            SerializedProperty prop = so.FindProperty(propName);
            if (prop != null)
            {
                prop.objectReferenceValue = value;
            }
        }

        private static string InvokeApplyRelief(UnityEngine.Object componentTarget)
        {
            Type type = componentTarget.GetType();
            MethodInfo method = type.GetMethod(
                "ApplyReliefToTerrain",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            if (method == null)
            {
                return "Не знайдено метод ApplyReliefToTerrain.";
            }

            object[] args = new object[] { string.Empty };
            method.Invoke(componentTarget, args);
            return args[0] as string ?? "Готово.";
        }

        private static Type FindTypeByFullName(string fullName)
        {
            TypeCache.TypeCollection candidates = TypeCache.GetTypesDerivedFrom<Component>();
            for (int i = 0; i < candidates.Count; i++)
            {
                Type t = candidates[i];
                if (t.FullName == fullName)
                {
                    return t;
                }
            }
            return null;
        }
    }
}