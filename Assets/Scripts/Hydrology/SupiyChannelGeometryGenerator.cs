using System;
using System.Collections.Generic;
using UnityEngine;

namespace Usivka3D.Hydrology
{
    [Serializable]
    public sealed class RiverSplinePoint
    {
        [Tooltip("Position in local scene space (meters).")]
        public Vector3 localPosition;

        [Tooltip("Half-width of the floodplain corridor around this centerline point (meters).")]
        public float corridorHalfWidthM = 150f;

        [Tooltip("Meander lateral offset amplitude (meters).")]
        public float meanderAmplitudeM = 35f;

        [Tooltip("Meander spatial frequency along the spline.")]
        public float meanderFrequency = 0.015f;
    }

    [DisallowMultipleComponent]
    public sealed class SupiyChannelGeometryGenerator : MonoBehaviour
    {
        [Header("Configuration & Target Containers")]
        [SerializeField]
        private HydrologyStateConfig hydrologyConfig;

        [SerializeField]
        private Transform generatedRoot;

        [SerializeField]
        private Material riverbedMaterial;

        [SerializeField]
        private Material waterSurfaceMaterial;

        [Header("Spline & Corridor (Design / Scene Reference)")]
        [SerializeField]
        private List<RiverSplinePoint> centerlinePoints = new List<RiverSplinePoint>();

        [SerializeField]
        [Range(8, 256)]
        private int alongSegments = 64;

        [SerializeField]
        [Range(8, 128)]
        private int acrossSegments = 24;

        [SerializeField]
        [Min(0.1f)]
        private float crossingClearanceRadiusM = 40f;

        [SerializeField]
        private List<Transform> lockedCrossingAnchors = new List<Transform>();

        [Header("Fallback Structural Mesh Parameters (When Nullable Spec Is Unset)")]
        [SerializeField]
        private float defaultWaterSurfaceY = 0f;

        [SerializeField]
        [Min(0.2f)]
        private float defaultMainChannelDepthM = 2.5f;

        [SerializeField]
        [Min(1f)]
        private float defaultMainChannelWidthM = 28f;

        [SerializeField]
        [Min(0.1f)]
        private float defaultOxbowDepthM = 1.1f;

        public HydrologyStateConfig HydrologyConfig => hydrologyConfig;

        public void RebuildGeometry(out string report)
        {
            if (hydrologyConfig == null)
            {
                report = "Помилка: не призначено HydrologyStateConfig.";
                return;
            }

            if (!hydrologyConfig.ValidateConfiguration(out var configError))
            {
                report = $"Помилка валідації конфігурації: {configError}";
                return;
            }

            if (centerlinePoints == null || centerlinePoints.Count < 2)
            {
                report = "Помилка: потрібно щонайменше 2 опорні точки русла (centerlinePoints).";
                return;
            }

            WaterStateProfile profile = hydrologyConfig.ActiveProfile;
            float fillRatio = Mathf.Clamp01(profile.targetFloodplainFillRatio);

            double waterYDouble = profile.absoluteWaterSurfaceElevationM.HasValue
                ? profile.absoluteWaterSurfaceElevationM.Value
                : (profile.relativeWaterSurfaceOffsetM.HasValue
                    ? defaultWaterSurfaceY + profile.relativeWaterSurfaceOffsetM.Value
                    : defaultWaterSurfaceY);
            float waterY = (float)waterYDouble;

            float mainDepth = profile.hydraulicGeometry != null &&
                              profile.hydraulicGeometry.mainChannelDepthFromSurfaceM.HasValue
                ? profile.hydraulicGeometry.mainChannelDepthFromSurfaceM.Value
                : defaultMainChannelDepthM;

            float mainWidth = profile.hydraulicGeometry != null &&
                              profile.hydraulicGeometry.mainChannelWidthM.HasValue
                ? profile.hydraulicGeometry.mainChannelWidthM.Value
                : defaultMainChannelWidthM;

            bool includeOxbows = profile.oxbowHydrology != null &&
                               profile.oxbowHydrology.includeOxbowsAndBays;

            float oxbowDepth = profile.oxbowHydrology != null &&
                               profile.oxbowHydrology.oxbowDepthFromSurfaceM.HasValue
                ? profile.oxbowHydrology.oxbowDepthFromSurfaceM.Value
                : defaultOxbowDepthM;

            Transform root = EnsureRoot();
            ClearGeneratedChildren(root);

            List<Vector3> sampledCenter = SampleCenterline(alongSegments);
            List<Vector3> sampledRight = ComputeLateralNormals(sampledCenter);

            int nearCrossingCount = 0;
            Mesh bedMesh = BuildRiverbedMesh(
                sampledCenter,
                sampledRight,
                waterY,
                fillRatio,
                mainDepth,
                mainWidth,
                includeOxbows,
                oxbowDepth,
                out nearCrossingCount
            );

            Mesh waterMesh = BuildWaterSurfaceMesh(
                sampledCenter,
                sampledRight,
                waterY,
                fillRatio,
                includeOxbows
            );

            CreateMeshChild(root, "Supiy_Riverbed_Mesh", bedMesh, riverbedMaterial);
            CreateMeshChild(root, "Supiy_WaterSurface_Mesh", waterMesh, waterSurfaceMaterial);

            report =
                $"Побудовано геометрію для стану '{profile.stateId}' " +
                $"(fillRatio={fillRatio:0.00} [{profile.fillRatioProvenance}], " +
                $"waterY={waterY:0.00}, mainWidth={mainWidth:0.0}, mainDepth={mainDepth:0.0}, " +
                $"oxbows={includeOxbows}, точок поблизу переправ={nearCrossingCount}).";
        }

        private Transform EnsureRoot()
        {
            if (generatedRoot != null)
            {
                return generatedRoot;
            }

            Transform existing = transform.Find("Supiy_Generated_Hydrology");
            if (existing != null)
            {
                generatedRoot = existing;
                return generatedRoot;
            }

            GameObject go = new GameObject("Supiy_Generated_Hydrology");
            go.transform.SetParent(transform, false);
            generatedRoot = go.transform;
            return generatedRoot;
        }

        private static void ClearGeneratedChildren(Transform root)
        {
            for (int i = root.childCount - 1; i >= 0; i--)
            {
                GameObject child = root.GetChild(i).gameObject;
                if (Application.isPlaying)
                {
                    Destroy(child);
                }
                else
                {
                    DestroyImmediate(child);
                }
            }
        }

        private List<Vector3> SampleCenterline(int steps)
        {
            List<Vector3> result = new List<Vector3>(steps + 1);
            int segmentCount = centerlinePoints.Count - 1;

            for (int s = 0; s <= steps; s++)
            {
                float tGlobal = (s / (float)steps) * segmentCount;
                int idx = Mathf.Clamp(Mathf.FloorToInt(tGlobal), 0, segmentCount - 1);
                float tLocal = tGlobal - idx;

                RiverSplinePoint p0 = centerlinePoints[idx];
                RiverSplinePoint p1 = centerlinePoints[idx + 1];

                Vector3 basePos = Vector3.Lerp(p0.localPosition, p1.localPosition, tLocal);
                Vector3 dir = (p1.localPosition - p0.localPosition).normalized;
                Vector3 side = new Vector3(-dir.z, 0f, dir.x);

                float amp = Mathf.Lerp(p0.meanderAmplitudeM, p1.meanderAmplitudeM, tLocal);
                float freq = Mathf.Lerp(p0.meanderFrequency, p1.meanderFrequency, tLocal);
                float distanceAlong = Vector3.Distance(centerlinePoints[0].localPosition, basePos);

                float meanderOffset = Mathf.Sin(distanceAlong * freq) * amp;
                result.Add(basePos + side * meanderOffset);
            }

            return result;
        }

        private static List<Vector3> ComputeLateralNormals(List<Vector3> center)
        {
            List<Vector3> normals = new List<Vector3>(center.Count);
            for (int i = 0; i < center.Count; i++)
            {
                Vector3 tangent;
                if (i == 0)
                {
                    tangent = center[1] - center[0];
                }
                else if (i == center.Count - 1)
                {
                    tangent = center[i] - center[i - 1];
                }
                else
                {
                    tangent = center[i + 1] - center[i - 1];
                }

                tangent.y = 0f;
                if (tangent.sqrMagnitude < 1e-6f)
                {
                    tangent = Vector3.forward;
                }
                else
                {
                    tangent.Normalize();
                }

                normals.Add(new Vector3(-tangent.z, 0f, tangent.x));
            }
            return normals;
        }

        private float GetCorridorHalfWidthAt(float normalizedAlong)
        {
            int last = centerlinePoints.Count - 1;
            float scaled = normalizedAlong * last;
            int idx = Mathf.Clamp(Mathf.FloorToInt(scaled), 0, last - 1);
            float t = scaled - idx;
            float halfW = Mathf.Lerp(
                centerlinePoints[idx].corridorHalfWidthM,
                centerlinePoints[idx + 1].corridorHalfWidthM,
                t
            );
            return Mathf.Max(10f, halfW);
        }

        private bool IsNearLockedCrossing(Vector3 worldOrLocalPos)
        {
            if (lockedCrossingAnchors == null)
            {
                return false;
            }

            float sqrRadius = crossingClearanceRadiusM * crossingClearanceRadiusM;
            for (int i = 0; i < lockedCrossingAnchors.Count; i++)
            {
                Transform anchor = lockedCrossingAnchors[i];
                if (anchor == null)
                {
                    continue;
                }

                Vector3 diff = anchor.position - worldOrLocalPos;
                diff.y = 0f;
                if (diff.sqrMagnitude <= sqrRadius)
                {
                    return true;
                }
            }

            return false;
        }

        private Mesh BuildRiverbedMesh(
            List<Vector3> center,
            List<Vector3> normals,
            float waterY,
            float fillRatio,
            float mainDepth,
            float mainWidth,
            bool includeOxbows,
            float oxbowDepth,
            out int nearCrossingCount)
        {
            nearCrossingCount = 0;
            int rows = center.Count;
            int cols = acrossSegments + 1;

            Vector3[] vertices = new Vector3[rows * cols];
            Vector2[] uvs = new Vector2[rows * cols];
            int[] triangles = new int[(rows - 1) * acrossSegments * 6];

            float mainHalfWidth = Mathf.Max(2f, mainWidth * 0.5f);
            // Floodplain inundation scale tied to target fill ratio (e.g. 0.75 in high water).
            float inundatedSpanRatio = Mathf.Lerp(0.20f, 0.85f, fillRatio);

            int triIdx = 0;
            for (int r = 0; r < rows; r++)
            {
                float uAlong = r / (float)(rows - 1);
                float corridorHalfW = GetCorridorHalfWidthAt(uAlong);
                float inundatedHalfW = corridorHalfW * inundatedSpanRatio;

                for (int c = 0; c < cols; c++)
                {
                    float vAcross = c / (float)acrossSegments; // 0..1 across corridor
                    float signedLat = (vAcross * 2f - 1f) * corridorHalfW;
                    Vector3 pos = center[r] + normals[r] * signedLat;

                    float absLat = Mathf.Abs(signedLat);
                    float elevationY;

                    if (absLat <= mainHalfWidth)
                    {
                        float tChannel = 1f - (absLat / mainHalfWidth);
                        float poolFactor = 0.85f + 0.15f * Mathf.Sin(uAlong * Mathf.PI * 6f);
                        elevationY = waterY - mainDepth * poolFactor * (0.35f + 0.65f * tChannel);
                    }
                    else if (absLat <= inundatedHalfW)
                    {
                        float tFlood = (absLat - mainHalfWidth) / Mathf.Max(0.001f, inundatedHalfW - mainHalfWidth);
                        float oxbowWave = includeOxbows
                            ? Mathf.Max(0f, Mathf.Sin(uAlong * Mathf.PI * 10f + signedLat * 0.04f))
                            : 0f;

                        // Blend between submerged floodplain/oxbow depression and elevated dry islands/banks.
                        float depressionDepth = includeOxbows
                            ? Mathf.Lerp(0.45f, oxbowDepth, oxbowWave * (1f - tFlood * 0.5f))
                            : Mathf.Lerp(0.35f, 0.05f, tFlood);

                        // Dry island / bank rise on ~25% higher parts of the corridor.
                        float islandRise = Mathf.Max(0f, Mathf.Cos(uAlong * Mathf.PI * 8f - signedLat * 0.03f)) * 0.9f * tFlood;
                        elevationY = (waterY - depressionDepth) + islandRise;
                    }
                    else
                    {
                        float tOuter = (absLat - inundatedHalfW) / Mathf.Max(0.001f, corridorHalfW - inundatedHalfW);
                        elevationY = waterY + 0.35f + tOuter * 1.4f;
                    }

                    if (IsNearLockedCrossing(pos))
                    {
                        nearCrossingCount++;
                        // Keep elevation smooth near crossings without moving crossing anchors.
                        elevationY = Mathf.Max(elevationY, waterY - 0.6f);
                    }

                    pos.y = elevationY;
                    int vertIndex = r * cols + c;
                    vertices[vertIndex] = pos;
                    uvs[vertIndex] = new Vector2(uAlong * 10f, vAcross * 4f);

                    if (r < rows - 1 && c < acrossSegments)
                    {
                        int a = r * cols + c;
                        int b = (r + 1) * cols + c;
                        int d = (r + 1) * cols + (c + 1);
                        int e = r * cols + (c + 1);

                        triangles[triIdx++] = a;
                        triangles[triIdx++] = b;
                        triangles[triIdx++] = e;

                        triangles[triIdx++] = e;
                        triangles[triIdx++] = b;
                        triangles[triIdx++] = d;
                    }
                }
            }

            Mesh mesh = new Mesh
            {
                name = "Supiy_Riverbed_Mesh",
                vertices = vertices,
                uv = uvs,
                triangles = triangles
            };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private Mesh BuildWaterSurfaceMesh(
            List<Vector3> center,
            List<Vector3> normals,
            float waterY,
            float fillRatio,
            bool includeOxbows)
        {
            int rows = center.Count;
            int cols = acrossSegments + 1;

            Vector3[] vertices = new Vector3[rows * cols];
            Vector2[] uvs = new Vector2[rows * cols];
            int[] triangles = new int[(rows - 1) * acrossSegments * 6];

            float inundatedSpanRatio = Mathf.Lerp(0.20f, 0.85f, fillRatio);
            int triIdx = 0;

            for (int r = 0; r < rows; r++)
            {
                float uAlong = r / (float)(rows - 1);
                float corridorHalfW = GetCorridorHalfWidthAt(uAlong);
                float halfW = corridorHalfW * inundatedSpanRatio * (includeOxbows ? 1.05f : 0.7f);

                for (int c = 0; c < cols; c++)
                {
                    float vAcross = c / (float)acrossSegments;
                    float signedLat = (vAcross * 2f - 1f) * halfW;
                    Vector3 pos = center[r] + normals[r] * signedLat;
                    pos.y = waterY;

                    int vertIndex = r * cols + c;
                    vertices[vertIndex] = pos;
                    uvs[vertIndex] = new Vector2(uAlong * 8f, vAcross * 3f);

                    if (r < rows - 1 && c < acrossSegments)
                    {
                        int a = r * cols + c;
                        int b = (r + 1) * cols + c;
                        int d = (r + 1) * cols + (c + 1);
                        int e = r * cols + (c + 1);

                        triangles[triIdx++] = a;
                        triangles[triIdx++] = b;
                        triangles[triIdx++] = e;

                        triangles[triIdx++] = e;
                        triangles[triIdx++] = b;
                        triangles[triIdx++] = d;
                    }
                }
            }

            Mesh mesh = new Mesh
            {
                name = "Supiy_WaterSurface_Mesh",
                vertices = vertices,
                uv = uvs,
                triangles = triangles
            };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void CreateMeshChild(Transform parent, string name, Mesh mesh, Material mat)
        {
            GameObject obj = new GameObject(name);
            obj.transform.SetParent(parent, false);

            MeshFilter mf = obj.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;

            MeshRenderer mr = obj.AddComponent<MeshRenderer>();
            if (mat != null)
            {
                mr.sharedMaterial = mat;
            }
        }
    }
}