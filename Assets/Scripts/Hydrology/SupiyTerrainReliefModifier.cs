using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Usivka3D.Hydrology
{
    [DisallowMultipleComponent]
    public sealed class SupiyTerrainReliefModifier : MonoBehaviour
    {
        [Header("Target Terrain & Config")]
        [SerializeField]
        private Terrain targetTerrain;

        [SerializeField]
        private HydrologyStateConfig hydrologyConfig;

        [Header("Floodplain Corridor & Centerline")]
        [SerializeField]
        private List<RiverSplinePoint> centerlinePoints = new List<RiverSplinePoint>();

        [SerializeField]
        [Min(10f)]
        private float crossingClearanceRadiusM = 45f;

        [SerializeField]
        private List<Transform> lockedCrossingAnchors = new List<Transform>();

        [Header("Relief Carving Parameters (Meters)")]
        [SerializeField]
        [Range(8, 256)]
        private int sampleSteps = 128;

        [SerializeField]
        [Min(0.1f)]
        private float defaultMainChannelDepthM = 2.4f;

        [SerializeField]
        [Min(1f)]
        private float defaultMainChannelWidthM = 26f;

        [SerializeField]
        [Min(0.1f)]
        private float defaultOxbowDepthM = 1.1f;

        [SerializeField]
        [Min(0f)]
        private float dryIslandRiseM = 0.85f;

        [SerializeField]
        [Min(0f)]
        private float outerBankRiseM = 1.2f;

        [SerializeField]
        [Range(0.05f, 1f)]
        private float blendStrength = 1f;

        private static bool IsProtectedFinalTerrain(TerrainData data, out string assetPath, out string assetGuid)
        {
            assetPath = string.Empty;
            assetGuid = string.Empty;
            if (data == null)
            {
                return false;
            }

#if UNITY_EDITOR
            assetPath = AssetDatabase.GetAssetPath(data) ?? string.Empty;
            if (!string.IsNullOrEmpty(assetPath))
            {
                assetGuid = AssetDatabase.AssetPathToGUID(assetPath) ?? string.Empty;
            }

            if (string.Equals(assetPath, "Assets/Generated/Terrain_Final_4097.asset", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(assetGuid, "7ca44a898daae4c46a5f3bdb41f42702", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
#endif

            return string.Equals(data.name, "Terrain_Final_4097", StringComparison.OrdinalIgnoreCase);
        }

        public void ApplyReliefToTerrain(out string report)
        {
#pragma warning disable CS0162
#if !USIVKA_ALLOW_LEGACY_TOOLS
            report = "Заблоковано (D05D-1): цей інструмент може знищити D04/D05A. Деталі: D05D1_Safeguards_Report.md";
#if UNITY_EDITOR
            EditorUtility.DisplayDialog("Заблоковано (D05D-1)",
                "Цей інструмент може знищити D04/D05A. Деталі: D05D1_Safeguards_Report.md",
                "OK");
#endif
            return;
#endif
            if (targetTerrain == null || targetTerrain.terrainData == null)
            {
                report = "Помилка: не призначено Target Terrain або відсутній TerrainData.";
                return;
            }

            if (hydrologyConfig == null)
            {
                report = "Помилка: не призначено HydrologyStateConfig.";
                return;
            }

            if (!hydrologyConfig.ValidateConfiguration(out var configError))
            {
                report = $"Помилка конфігурації: {configError}";
                return;
            }

            if (centerlinePoints == null || centerlinePoints.Count < 2)
            {
                report = "Помилка: потрібно щонайменше 2 точки в centerlinePoints.";
                return;
            }

            TerrainData data = targetTerrain.terrainData;
            if (IsProtectedFinalTerrain(data, out string protectedPath, out string protectedGuid))
            {
                report = $"Заблоковано (D05D-1): Terrain_Final_4097.asset захищено від SetHeights (path='{protectedPath}', guid='{protectedGuid}').";
#if UNITY_EDITOR
                EditorUtility.DisplayDialog("Заблоковано (D05D-1)",
                    "Terrain_Final_4097.asset захищено від модифікації SetHeights навіть із USIVKA_ALLOW_LEGACY_TOOLS. Деталі: D05D1_Safeguards_Report.md",
                    "OK");
#endif
                return;
            }

            int res = data.heightmapResolution;
            Vector3 terrainPos = targetTerrain.transform.position;
            Vector3 terrainSize = data.size;

            if (terrainSize.y <= 0.0001f)
            {
                report = "Помилка: висота TerrainData.size.y має бути додатною.";
                return;
            }

#if UNITY_EDITOR
            Undo.RegisterCompleteObjectUndo(data, "Modify Supiy Floodplain Relief");
#endif

            WaterStateProfile profile = hydrologyConfig.ActiveProfile;
            float fillRatio = Mathf.Clamp01(profile.targetFloodplainFillRatio);

            float mainDepth = (profile.hydraulicGeometry != null &&
                               profile.hydraulicGeometry.mainChannelDepthFromSurfaceM.HasValue)
                ? profile.hydraulicGeometry.mainChannelDepthFromSurfaceM.Value
                : defaultMainChannelDepthM;

            float mainWidth = (profile.hydraulicGeometry != null &&
                               profile.hydraulicGeometry.mainChannelWidthM.HasValue)
                ? profile.hydraulicGeometry.mainChannelWidthM.Value
                : defaultMainChannelWidthM;

            bool includeOxbows = profile.oxbowHydrology != null &&
                               profile.oxbowHydrology.includeOxbowsAndBays;

            float oxbowDepth = (profile.oxbowHydrology != null &&
                               profile.oxbowHydrology.oxbowDepthFromSurfaceM.HasValue)
                ? profile.oxbowHydrology.oxbowDepthFromSurfaceM.Value
                : defaultOxbowDepthM;

            List<Vector3> sampledWorld = BuildSampledWorldCenterline(terrainPos, sampleSteps);
            if (sampledWorld.Count < 2)
            {
                report = "Помилка: не вдалося сформувати опорну лінію русла.";
                return;
            }

            float maxCorridorHalfW = 10f;
            for (int i = 0; i < centerlinePoints.Count; i++)
            {
                maxCorridorHalfW = Mathf.Max(maxCorridorHalfW, Mathf.Max(10f, centerlinePoints[i].corridorHalfWidthM));
            }

            float minX = float.MaxValue, maxX = float.MinValue;
            float minZ = float.MaxValue, maxZ = float.MinValue;
            for (int i = 0; i < sampledWorld.Count; i++)
            {
                Vector3 p = sampledWorld[i];
                minX = Mathf.Min(minX, p.x - maxCorridorHalfW);
                maxX = Mathf.Max(maxX, p.x + maxCorridorHalfW);
                minZ = Mathf.Min(minZ, p.z - maxCorridorHalfW);
                maxZ = Mathf.Max(maxZ, p.z + maxCorridorHalfW);
            }

            int xMinIdx = Mathf.Clamp(Mathf.FloorToInt(((minX - terrainPos.x) / terrainSize.x) * (res - 1)), 0, res - 1);
            int xMaxIdx = Mathf.Clamp(Mathf.CeilToInt(((maxX - terrainPos.x) / terrainSize.x) * (res - 1)), 0, res - 1);
            int zMinIdx = Mathf.Clamp(Mathf.FloorToInt(((minZ - terrainPos.z) / terrainSize.z) * (res - 1)), 0, res - 1);
            int zMaxIdx = Mathf.Clamp(Mathf.CeilToInt(((maxZ - terrainPos.z) / terrainSize.z) * (res - 1)), 0, res - 1);

            int widthIdx = xMaxIdx - xMinIdx + 1;
            int heightIdx = zMaxIdx - zMinIdx + 1;
            if (widthIdx <= 1 || heightIdx <= 1)
            {
                report = "Помилка: коридор русла не потрапляє в межі цільового Terrain.";
                return;
            }

            float[,] heights = data.GetHeights(xMinIdx, zMinIdx, widthIdx, heightIdx);
            float inundatedSpanRatio = Mathf.Lerp(0.20f, 0.85f, fillRatio);
            float mainHalfW = Mathf.Max(1.5f, mainWidth * 0.5f);

            int modifiedCells = 0;
            int protectedNearCrossingCells = 0;

            for (int gz = 0; gz < heightIdx; gz++)
            {
                int worldZIdx = zMinIdx + gz;
                float worldZ = terrainPos.z + (worldZIdx / (float)(res - 1)) * terrainSize.z;

                for (int gx = 0; gx < widthIdx; gx++)
                {
                    int worldXIdx = xMinIdx + gx;
                    float worldX = terrainPos.x + (worldXIdx / (float)(res - 1)) * terrainSize.x;

                    Vector3 cellWorld = new Vector3(worldX, 0f, worldZ);

                    float bestDistSq = float.MaxValue;
                    float bestSignedLat = 0f;
                    float bestAlongNorm = 0f;
                    float bestCorridorHalfW = 150f;

                    for (int s = 0; s < sampledWorld.Count - 1; s++)
                    {
                        Vector3 a = sampledWorld[s];
                        Vector3 b = sampledWorld[s + 1];
                        Vector2 ab = new Vector2(b.x - a.x, b.z - a.z);
                        float abLenSq = ab.sqrMagnitude;
                        if (abLenSq < 1e-6f)
                        {
                            continue;
                        }

                        Vector2 ap = new Vector2(worldX - a.x, worldZ - a.z);
                        float t = Mathf.Clamp01(Vector2.Dot(ap, ab) / abLenSq);
                        Vector2 proj = new Vector2(a.x, a.z) + ab * t;
                        Vector2 delta = new Vector2(worldX, worldZ) - proj;
                        float dSq = delta.sqrMagnitude;

                        if (dSq < bestDistSq)
                        {
                            bestDistSq = dSq;
                            Vector2 dir = ab.normalized;
                            Vector2 right = new Vector2(-dir.y, dir.x);
                            bestSignedLat = Vector2.Dot(delta, right);
                            bestAlongNorm = (s + t) / (sampledWorld.Count - 1);
                            bestCorridorHalfW = GetInterpolatedCorridorHalfWidth(bestAlongNorm);
                        }
                    }

                    float dist = Mathf.Sqrt(bestDistSq);
                    if (dist > bestCorridorHalfW)
                    {
                        continue;
                    }

                    float currentHeightNorm = heights[gz, gx];
                    float currentWorldY = terrainPos.y + currentHeightNorm * terrainSize.y;

                    float inundatedHalfW = bestCorridorHalfW * inundatedSpanRatio;
                    float absLat = Mathf.Abs(bestSignedLat);

                    float targetDeltaY;
                    if (absLat <= mainHalfW)
                    {
                        float tCh = 1f - (absLat / mainHalfW);
                        float meanderWave = 0.85f + 0.15f * Mathf.Sin(bestAlongNorm * Mathf.PI * 10f);
                        targetDeltaY = -mainDepth * meanderWave * (0.35f + 0.65f * tCh);
                    }
                    else if (absLat <= inundatedHalfW)
                    {
                        float tFlood = (absLat - mainHalfW) / Mathf.Max(0.01f, inundatedHalfW - mainHalfW);
                        float oxbowFactor = includeOxbows
                            ? Mathf.Max(0f, Mathf.Sin(bestAlongNorm * Mathf.PI * 16f + bestSignedLat * 0.045f))
                            : 0f;

                        float depression = includeOxbows
                            ? -Mathf.Lerp(0.4f, oxbowDepth, oxbowFactor * (1f - tFlood * 0.4f))
                            : -Mathf.Lerp(0.3f, 0.05f, tFlood);

                        float islandWave = Mathf.Cos(bestAlongNorm * Mathf.PI * 12f - bestSignedLat * 0.035f);
                        float dryIsland = islandWave > 0.35f ? ((islandWave - 0.35f) / 0.65f) * dryIslandRiseM : 0f;
                        targetDeltaY = depression + dryIsland * tFlood;
                    }
                    else
                    {
                        float tOuter = (absLat - inundatedHalfW) / Mathf.Max(0.01f, bestCorridorHalfW - inundatedHalfW);
                        targetDeltaY = tOuter * outerBankRiseM;
                    }

                    if (IsNearLockedCrossing(cellWorld))
                    {
                        protectedNearCrossingCells++;
                        targetDeltaY *= 0.15f;
                    }

                    float edgeFade = 1f - Mathf.SmoothStep(0.75f, 1f, dist / bestCorridorHalfW);
                    float nextWorldY = currentWorldY + targetDeltaY * blendStrength * edgeFade;
                    float nextHeightNorm = Mathf.Clamp01((nextWorldY - terrainPos.y) / terrainSize.y);

                    heights[gz, gx] = nextHeightNorm;
                    modifiedCells++;
                }
            }

            if (IsProtectedFinalTerrain(data, out _, out _))
            {
                report = "Заблоковано (D05D-1): виклик SetHeights для Terrain_Final_4097.asset заборонено.";
                return;
            }

            data.SetHeights(xMinIdx, zMinIdx, heights);

#if UNITY_EDITOR
            EditorUtility.SetDirty(data);
#endif

            report =
                $"Оновлено рельєф Terrain '{targetTerrain.name}' для стану '{profile.stateId}' " +
                $"(fillRatio={fillRatio:0.00} [{profile.fillRatioProvenance}], " +
                $"змінено точок={modifiedCells}, захищено біля переправ={protectedNearCrossingCells}).";
#pragma warning restore CS0162
        }

        private List<Vector3> BuildSampledWorldCenterline(Vector3 terrainPos, int steps)
        {
            List<Vector3> points = new List<Vector3>(steps + 1);
            int segCount = centerlinePoints.Count - 1;

            for (int i = 0; i <= steps; i++)
            {
                float g = (i / (float)steps) * segCount;
                int idx = Mathf.Clamp(Mathf.FloorToInt(g), 0, segCount - 1);
                float t = g - idx;

                RiverSplinePoint p0 = centerlinePoints[idx];
                RiverSplinePoint p1 = centerlinePoints[idx + 1];

                Vector3 baseLocal = Vector3.Lerp(p0.localPosition, p1.localPosition, t);
                Vector3 dir = (p1.localPosition - p0.localPosition).normalized;
                Vector3 side = new Vector3(-dir.z, 0f, dir.x);

                float amp = Mathf.Lerp(p0.meanderAmplitudeM, p1.meanderAmplitudeM, t);
                float freq = Mathf.Lerp(p0.meanderFrequency, p1.meanderFrequency, t);
                float distAlong = Vector3.Distance(centerlinePoints[0].localPosition, baseLocal);

                Vector3 worldPt = transform.TransformPoint(baseLocal + side * (Mathf.Sin(distAlong * freq) * amp));
                worldPt.y = terrainPos.y;
                points.Add(worldPt);
            }

            return points;
        }

        private float GetInterpolatedCorridorHalfWidth(float alongNorm)
        {
            int last = centerlinePoints.Count - 1;
            float scaled = Mathf.Clamp01(alongNorm) * last;
            int idx = Mathf.Clamp(Mathf.FloorToInt(scaled), 0, last - 1);
            float t = scaled - idx;
            return Mathf.Max(10f, Mathf.Lerp(centerlinePoints[idx].corridorHalfWidthM, centerlinePoints[idx + 1].corridorHalfWidthM, t));
        }

        private bool IsNearLockedCrossing(Vector3 worldPos)
        {
            if (lockedCrossingAnchors == null)
            {
                return false;
            }

            float sqrRadius = crossingClearanceRadiusM * crossingClearanceRadiusM;
            for (int i = 0; i < lockedCrossingAnchors.Count; i++)
            {
                Transform t = lockedCrossingAnchors[i];
                if (t == null)
                {
                    continue;
                }

                Vector3 d = t.position - worldPos;
                d.y = 0f;
                if (d.sqrMagnitude <= sqrRadius)
                {
                    return true;
                }
            }

            return false;
        }

        private void OnDrawGizmosSelected()
        {
            if (centerlinePoints == null || centerlinePoints.Count < 2)
            {
                return;
            }

            Vector3 basePos = targetTerrain != null ? targetTerrain.transform.position : transform.position;
            List<Vector3> pts = BuildSampledWorldCenterline(basePos, Mathf.Clamp(sampleSteps, 16, 128));

            for (int i = 0; i < pts.Count; i++)
            {
                float along = i / (float)(pts.Count - 1);
                float halfW = GetInterpolatedCorridorHalfWidth(along);

                Vector3 tangent = i < pts.Count - 1 ? (pts[i + 1] - pts[i]) : (pts[i] - pts[i - 1]);
                tangent.y = 0f;
                tangent = tangent.sqrMagnitude > 1e-6f ? tangent.normalized : Vector3.forward;
                Vector3 right = new Vector3(-tangent.z, 0f, tangent.x);

                float yOffset = targetTerrain != null ? targetTerrain.SampleHeight(pts[i]) + 0.5f : 0.5f;
                Vector3 c = new Vector3(pts[i].x, basePos.y + yOffset, pts[i].z);
                Vector3 leftEdge = c - right * halfW;
                Vector3 rightEdge = c + right * halfW;

                Gizmos.color = new Color(0.15f, 0.75f, 1f, 0.85f);
                Gizmos.DrawLine(leftEdge, rightEdge);

                if (i > 0)
                {
                    Vector3 prevC = pts[i - 1];
                    prevC.y = basePos.y + (targetTerrain != null ? targetTerrain.SampleHeight(prevC) + 0.5f : 0.5f);
                    Gizmos.color = Color.cyan;
                    Gizmos.DrawLine(prevC, c);
                }
            }

            if (lockedCrossingAnchors != null)
            {
                Gizmos.color = new Color(1f, 0.45f, 0.1f, 0.9f);
                for (int i = 0; i < lockedCrossingAnchors.Count; i++)
                {
                    if (lockedCrossingAnchors[i] != null)
                    {
                        Gizmos.DrawWireSphere(lockedCrossingAnchors[i].position, crossingClearanceRadiusM);
                    }
                }
            }
        }
    }
}