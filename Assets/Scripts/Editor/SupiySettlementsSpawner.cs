using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Usivka3D.EditorTools
{
    public static class SupiySettlementsSpawner
    {
        private struct SettlementSpec
        {
            public readonly string Name;
            public readonly float NormX;
            public readonly float NormZ;
            public readonly float LateralOffsetM;
            public readonly int HouseCount;
            public readonly float RadiusM;

            public SettlementSpec(string name, float normX, float normZ, float lateralOffsetM, int houseCount, float radiusM)
            {
                Name = name;
                NormX = normX;
                NormZ = normZ;
                LateralOffsetM = lateralOffsetM;
                HouseCount = houseCount;
                RadiusM = radiusM;
            }
        }

        [MenuItem("Usivka3D/Hydrology/Spawn Floodplain Settlements")]
        public static void SpawnSettlements()
        {
#pragma warning disable CS0162
#if !USIVKA_ALLOW_LEGACY_TOOLS
            EditorUtility.DisplayDialog("Заблоковано (D05D-1)",
                "Цей інструмент може знищити D04/D05A. Деталі: D05D1_Safeguards_Report.md",
                "OK");
            return;
#endif
            Terrain terrain = Object.FindAnyObjectByType<Terrain>();
            if (terrain == null || terrain.terrainData == null)
            {
                Debug.LogError("[Usivka3D.Hydrology] Не знайдено активний Terrain з TerrainData у сцені.");
                return;
            }

            GameObject root = GameObject.Find("Floodplain_Settlements");
            if (root == null)
            {
                root = new GameObject("Floodplain_Settlements");
                Undo.RegisterCreatedObjectUndo(root, "Create Floodplain_Settlements");
            }

            Vector3 tPos = terrain.transform.position;
            Vector3 tSize = terrain.terrainData.size;

            // Розміщуємо базові поселення по обидва боки долини Супою вище рівня русла
            SettlementSpec[] settlements =
            {
                new SettlementSpec("Settlement_Usivka", 0.34f, 0.24f, -85f, 6, 38f),
                new SettlementSpec("Settlement_Zghurivka", 0.64f, 0.30f, 85f, 7, 42f),
                new SettlementSpec("Settlement_Cherevky", 0.36f, 0.52f, -90f, 5, 36f),
                new SettlementSpec("Settlement_NovyiBykiv", 0.62f, 0.72f, 85f, 6, 40f),
                new SettlementSpec("Settlement_StaryiBykiv", 0.38f, 0.84f, -80f, 5, 35f)
            };

            GameObject buildingTemplate = FindSampleBuildingInScene();

            for (int i = 0; i < settlements.Length; i++)
            {
                SettlementSpec spec = settlements[i];
                GameObject villageGo = GetOrCreateChild(root.transform, spec.Name);

                float worldX = tPos.x + tSize.x * spec.NormX + spec.LateralOffsetM;
                float worldZ = tPos.z + tSize.z * spec.NormZ;
                worldX = Mathf.Clamp(worldX, tPos.x + 30f, tPos.x + tSize.x - 30f);
                worldZ = Mathf.Clamp(worldZ, tPos.z + 30f, tPos.z + tSize.z - 30f);

                float groundY = tPos.y + terrain.SampleHeight(new Vector3(worldX, 0f, worldZ));
                villageGo.transform.position = new Vector3(worldX, groundY, worldZ);

                PopulateVillageMarkersAndBuildings(villageGo.transform, terrain, tPos, spec, buildingTemplate);
            }

            EditorUtility.SetDirty(root);
            Debug.Log($"[Usivka3D.Hydrology] Створено/оновлено {settlements.Length} поселень у '{root.name}' на рельєфі '{terrain.name}'.", root);
#pragma warning restore CS0162
        }

        private static void PopulateVillageMarkersAndBuildings(
            Transform villageParent,
            Terrain terrain,
            Vector3 terrainPos,
            SettlementSpec spec,
            GameObject buildingTemplate)
        {
            List<Transform> existingChildren = new List<Transform>();
            for (int c = 0; c < villageParent.childCount; c++)
            {
                existingChildren.Add(villageParent.GetChild(c));
            }
            for (int c = 0; c < existingChildren.Count; c++)
            {
                Undo.DestroyObjectImmediate(existingChildren[c].gameObject);
            }

            Vector3 center = villageParent.position;
            for (int h = 0; h < spec.HouseCount; h++)
            {
                float angle = (h / (float)Mathf.Max(1, spec.HouseCount)) * Mathf.PI * 2f;
                float dist = spec.RadiusM * (0.45f + 0.55f * ((h % 2 == 0) ? 1f : 0.65f));
                float bx = center.x + Mathf.Cos(angle) * dist;
                float bz = center.z + Mathf.Sin(angle) * dist;
                float by = terrainPos.y + terrain.SampleHeight(new Vector3(bx, 0f, bz));

                GameObject plotGo;
                if (buildingTemplate != null)
                {
                    plotGo = (GameObject)PrefabUtility.InstantiatePrefab(buildingTemplate, villageParent);
                    if (plotGo == null)
                    {
                        plotGo = Object.Instantiate(buildingTemplate, villageParent);
                    }
                    plotGo.name = $"{spec.Name}_Dwelling_{h + 1:00}";
                }
                else
                {
                    plotGo = new GameObject($"{spec.Name}_Plot_{h + 1:00}");
                    plotGo.transform.SetParent(villageParent, worldPositionStays: true);
                }

                Undo.RegisterCreatedObjectUndo(plotGo, "Create Settlement Plot");
                plotGo.transform.position = new Vector3(bx, by, bz);
                plotGo.transform.rotation = Quaternion.Euler(0f, (h * 53f) % 360f, 0f);
            }
        }

        private static GameObject GetOrCreateChild(Transform parent, string childName)
        {
            Transform found = parent.Find(childName);
            if (found != null)
            {
                return found.gameObject;
            }

            GameObject go = new GameObject(childName);
            Undo.RegisterCreatedObjectUndo(go, "Create Settlement Group");
            go.transform.SetParent(parent, worldPositionStays: true);
            return go;
        }

        private static GameObject FindSampleBuildingInScene()
        {
            string[] candidateNames = { "House", "Hut", "Village", "Barn", "Cabin" };
            Transform[] allTransforms = Object.FindObjectsByType<Transform>(FindObjectsInactive.Exclude);
            for (int i = 0; i < allTransforms.Length; i++)
            {
                string n = allTransforms[i].name;
                for (int k = 0; k < candidateNames.Length; k++)
                {
                    if (n.Contains(candidateNames[k]))
                    {
                        PrefabAssetType prefabType = PrefabUtility.GetPrefabAssetType(allTransforms[i].gameObject);
                        if (prefabType != PrefabAssetType.NotAPrefab)
                        {
                            return PrefabUtility.GetCorrespondingObjectFromSource(allTransforms[i].gameObject);
                        }
                    }
                }
            }
            return null;
        }
    }
}