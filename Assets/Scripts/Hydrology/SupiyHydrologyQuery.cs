// ============================================================================
// SupiyHydrologyQuery.cs — Static Read-Only Runtime Hydrology Query Service
// Usivka3D | Unity 6.6 (6000.6.12f1) | Stage D06-B2 (D06-B2-FIX)
// ============================================================================
// PURPOSE:
//   Provides allocation-free, read-only spatial queries against the approved
//   111-station stepped Supiy centerline asset with per-station left/right
//   8-connected DEM wet half-widths:
//     Assets/Resources/Hydrology/SupiyCenterline.asset
//
// DEPENDENCIES:
//   - UnityEngine only (zero UnityEditor dependencies; safe for builds).
//   - Usivka3D.Hydrology.SupiyCenterline (SupiyCenterline.cs).
//   - Usivka3D.Hydrology.HydrologyStateId (HydrologyStateConfig.cs).
//   - Does NOT touch AudioHub, Terrain.SetHeights, Scene, or NavMesh.
//
// SIDE & INTERPOLATION CONVENTION:
//   For segment direction dir = (B.x - A.x, B.z - A.z) (downstream N -> S)
//   and offset o = (p.x - proj.x, p.z - proj.z):
//     cross2D = dir.x * o.z - dir.z * o.x
//       cross2D > 0  -> LEFT bank  (ENE / Zghurivka side) -> halfLeft*U
//       cross2D < 0  -> RIGHT bank (WSW / Usivka side)    -> halfRight*U
//       cross2D == 0 -> centerline -> max(halfLeft*U, halfRight*U)
//   Across the 3 dam steps (#021->#022, #072->#073, #096->#097, where
//   a.reach != b.reach), neither water elevation nor wet half-width is
//   smeared across the dam: values snap to upstream (t < 0.5) or downstream.
// ============================================================================

using System;
using UnityEngine;

namespace Usivka3D.Hydrology
{
    /// <summary>
    /// Runtime hydrology regime selector aligned with HydrologyStateId.
    /// </summary>
    public enum HydrologyMode
    {
        HistoricalHighWater = 0,
        ModernLowWater = 1
    }

    /// <summary>
    /// Read-only static runtime query service backed by Resources/Hydrology/SupiyCenterline.
    /// </summary>
    public static class SupiyHydrologyQuery
    {
        public const string DefaultResourcePath = "Hydrology/SupiyCenterline";

        private const float SideEpsilon = 1e-6f;

        private static SupiyCenterline cachedCenterline;
        private static bool loadAttempted;
        private static HydrologyMode defaultMode = HydrologyMode.HistoricalHighWater;

        /// <summary>
        /// Active default mode used by single-argument overloads WaterLevelAt(Vector3)
        /// and IsInWetCorridor(Vector3). Defaults to HistoricalHighWater (D06-B1 approved).
        /// </summary>
        public static HydrologyMode DefaultMode
        {
            get => defaultMode;
            set => defaultMode = value;
        }

        /// <summary>
        /// Returns true if SupiyCenterline asset is loaded and contains at least 2 stations.
        /// </summary>
        public static bool IsAvailable
        {
            get
            {
                SupiyCenterline data = ResolveCenterline();
                return data != null && data.StationCount >= 2;
            }
        }

        /// <summary>
        /// Clears the cached ScriptableObject reference (e.g., after hot-reloading assets in tests).
        /// </summary>
        public static void ClearCache()
        {
            cachedCenterline = null;
            loadAttempted = false;
        }

        /// <summary>
        /// Optionally binds an explicit SupiyCenterline instance (useful for Dry Run / unit tests
        /// without creating or loading from Resources). Pass null to fall back to Resources.Load.
        /// </summary>
        public static void SetCenterlineOverride(SupiyCenterline centerline)
        {
            cachedCenterline = centerline;
            loadAttempted = centerline != null;
        }

        /// <summary>
        /// Converts existing HydrologyStateId enum to HydrologyMode.
        /// </summary>
        public static HydrologyMode ToMode(HydrologyStateId stateId)
        {
            return stateId == HydrologyStateId.ModernLowWater
                ? HydrologyMode.ModernLowWater
                : HydrologyMode.HistoricalHighWater;
        }

        // ====================================================================
        // PRIMARY PUBLIC API (SIGNATURES PRESERVED)
        // ====================================================================

        /// <summary>
        /// Horizontal distance in Unity units (&gt;= 0) from worldPos (X, Z) to the
        /// outer edge of the DEM 8-connected wet zone on the corresponding side
        /// (left or right of downstream centerline direction):
        ///   max(0, distanceToAxis - interpolatedWetHalfWidth(side, mode)).
        /// Returns float.PositiveInfinity if SupiyCenterline is unavailable.
        /// </summary>
        public static float DistanceToWater(Vector3 worldPos, HydrologyMode mode)
        {
            SupiyCenterline data = ResolveCenterline();
            if (data == null || data.StationCount < 2)
            {
                return float.PositiveInfinity;
            }

            if (!TryProjectOntoCenterline(data, worldPos.x, worldPos.z, out ProjectionResult proj))
            {
                return float.PositiveInfinity;
            }

            float halfWidth = InterpolateWetHalfWidth(data, proj, mode);
            float dist = proj.DistanceU - halfWidth;
            return dist > 0f ? dist : 0f;
        }

        /// <summary>
        /// Overload accepting HydrologyStateId from HydrologyStateConfig.
        /// </summary>
        public static float DistanceToWater(Vector3 worldPos, HydrologyStateId stateId)
        {
            return DistanceToWater(worldPos, ToMode(stateId));
        }

        /// <summary>
        /// Water surface elevation in Unity Y units at worldPos (X, Z) using DefaultMode.
        /// Returns float.NaN if SupiyCenterline is unavailable.
        /// </summary>
        public static float WaterLevelAt(Vector3 worldPos)
        {
            return WaterLevelAt(worldPos, defaultMode);
        }

        /// <summary>
        /// Water surface elevation in Unity Y units at worldPos (X, Z) for the given mode.
        /// Interpolates linearly within the nearest continuous reach (never across dam steps).
        /// Returns float.NaN if SupiyCenterline is unavailable.
        /// </summary>
        public static float WaterLevelAt(Vector3 worldPos, HydrologyMode mode)
        {
            SupiyCenterline data = ResolveCenterline();
            if (data == null || data.StationCount < 2)
            {
                return float.NaN;
            }

            if (!TryProjectOntoCenterline(data, worldPos.x, worldPos.z, out ProjectionResult proj))
            {
                return float.NaN;
            }

            return InterpolateWaterY(data, proj, mode);
        }

        /// <summary>
        /// Overload accepting HydrologyStateId from HydrologyStateConfig.
        /// </summary>
        public static float WaterLevelAt(Vector3 worldPos, HydrologyStateId stateId)
        {
            return WaterLevelAt(worldPos, ToMode(stateId));
        }

        /// <summary>
        /// Returns true if worldPos (X, Z) lies inside the interpolated per-station DEM
        /// wet zone on the corresponding side of the centerline for DefaultMode:
        ///   interpolatedWetHalfWidth &gt; 0 &amp;&amp; distanceToAxis &lt;= interpolatedWetHalfWidth.
        /// </summary>
        public static bool IsInWetCorridor(Vector3 worldPos)
        {
            return IsInWetCorridor(worldPos, defaultMode);
        }

        /// <summary>
        /// Returns true if worldPos (X, Z) lies inside the interpolated per-station DEM
        /// wet zone on the corresponding side of the centerline for the given mode.
        /// </summary>
        public static bool IsInWetCorridor(Vector3 worldPos, HydrologyMode mode)
        {
            SupiyCenterline data = ResolveCenterline();
            if (data == null || data.StationCount < 2)
            {
                return false;
            }

            if (!TryProjectOntoCenterline(data, worldPos.x, worldPos.z, out ProjectionResult proj))
            {
                return false;
            }

            float halfWidth = InterpolateWetHalfWidth(data, proj, mode);
            return halfWidth > 0f && proj.DistanceU <= halfWidth;
        }

        /// <summary>
        /// Overload accepting HydrologyStateId from HydrologyStateConfig.
        /// </summary>
        public static bool IsInWetCorridor(Vector3 worldPos, HydrologyStateId stateId)
        {
            return IsInWetCorridor(worldPos, ToMode(stateId));
        }

        // ====================================================================
        // READ-ONLY DIAGNOSTIC HELPERS
        // ====================================================================

        /// <summary>
        /// Horizontal distance in Unity units from worldPos (X, Z) directly to the
        /// 111-station centerline polyline (without subtracting wet half-width).
        /// </summary>
        public static float DistanceToCenterline(Vector3 worldPos)
        {
            SupiyCenterline data = ResolveCenterline();
            if (data == null || data.StationCount < 2)
            {
                return float.PositiveInfinity;
            }

            return TryProjectOntoCenterline(data, worldPos.x, worldPos.z, out ProjectionResult proj)
                ? proj.DistanceU
                : float.PositiveInfinity;
        }

        /// <summary>
        /// Full read-only diagnostic breakdown for a world point (used by Dry Run QA
        /// and tests): distance to centerline axis, side sign (+1 Left, -1 Right, 0 Center),
        /// interpolated wet half-width on that side, DistanceToWater, and IsInWetCorridor.
        /// </summary>
        public static bool TryInspectPoint(
            Vector3 worldPos,
            HydrologyMode mode,
            out float distanceToAxisU,
            out int sideSign,
            out float interpolatedHalfWidthU,
            out float distanceToWaterU,
            out bool inWetCorridor)
        {
            SupiyCenterline data = ResolveCenterline();
            if (data == null || data.StationCount < 2 ||
                !TryProjectOntoCenterline(data, worldPos.x, worldPos.z, out ProjectionResult proj))
            {
                distanceToAxisU = float.PositiveInfinity;
                sideSign = 0;
                interpolatedHalfWidthU = 0f;
                distanceToWaterU = float.PositiveInfinity;
                inWetCorridor = false;
                return false;
            }

            distanceToAxisU = proj.DistanceU;
            sideSign = proj.SideSign;
            interpolatedHalfWidthU = InterpolateWetHalfWidth(data, proj, mode);
            float d = distanceToAxisU - interpolatedHalfWidthU;
            distanceToWaterU = d > 0f ? d : 0f;
            inWetCorridor = interpolatedHalfWidthU > 0f && distanceToAxisU <= interpolatedHalfWidthU;
            return true;
        }

        /// <summary>
        /// Real-world water surface elevation in meters (GEDTM30 datum)
        /// corresponding to WaterLevelAt(worldPos, mode).
        /// </summary>
        public static float WaterElevationMetersAt(Vector3 worldPos, HydrologyMode mode)
        {
            SupiyCenterline data = ResolveCenterline();
            if (data == null || data.StationCount < 2)
            {
                return float.NaN;
            }

            float waterY = WaterLevelAt(worldPos, mode);
            return float.IsNaN(waterY) ? float.NaN : data.UnityYToRealMeters(waterY);
        }

        /// <summary>
        /// Returns the reach identifier (e.g. R2_Dam3_Dam1_Usivka) of the nearest station,
        /// or string.Empty if unavailable.
        /// </summary>
        public static string ReachAt(Vector3 worldPos)
        {
            SupiyCenterline data = ResolveCenterline();
            if (data == null || data.StationCount < 2)
            {
                return string.Empty;
            }

            if (!TryProjectOntoCenterline(data, worldPos.x, worldPos.z, out ProjectionResult proj))
            {
                return string.Empty;
            }

            int idx = proj.SegmentT >= 0.5f ? proj.SegmentEndIndex : proj.SegmentStartIndex;
            return data.GetStation(idx).reach ?? string.Empty;
        }

        // ====================================================================
        // INTERNAL GEOMETRY & CACHE
        // ====================================================================

        private readonly struct ProjectionResult
        {
            public readonly int SegmentStartIndex;
            public readonly int SegmentEndIndex;
            public readonly float SegmentT;
            public readonly float DistanceU;
            public readonly int SideSign; // +1 = Left (ENE), -1 = Right (WSW/Usivka), 0 = Center

            public ProjectionResult(int startIndex, int endIndex, float t, float distanceU, int sideSign)
            {
                SegmentStartIndex = startIndex;
                SegmentEndIndex = endIndex;
                SegmentT = t;
                DistanceU = distanceU;
                SideSign = sideSign;
            }
        }

        private static SupiyCenterline ResolveCenterline()
        {
            if (cachedCenterline != null)
            {
                return cachedCenterline;
            }

            if (loadAttempted)
            {
                return null;
            }

            loadAttempted = true;
            cachedCenterline = Resources.Load<SupiyCenterline>(DefaultResourcePath);
            return cachedCenterline;
        }

        private static bool TryProjectOntoCenterline(
            SupiyCenterline data,
            float px,
            float pz,
            out ProjectionResult best)
        {
            int count = data.StationCount;
            if (count < 2)
            {
                best = default;
                return false;
            }

            float bestDistSq = float.PositiveInfinity;
            int bestStart = 0;
            int bestEnd = 1;
            float bestT = 0f;
            float bestAbx = 0f;
            float bestAbz = 0f;
            float bestOx = 0f;
            float bestOz = 0f;

            for (int i = 0; i < count - 1; i++)
            {
                SupiyCenterlineStation a = data.GetStation(i);
                SupiyCenterlineStation b = data.GetStation(i + 1);

                float abx = b.unityX - a.unityX;
                float abz = b.unityZ - a.unityZ;
                float lenSq = abx * abx + abz * abz;

                float t;
                if (lenSq > 1e-8f)
                {
                    t = ((px - a.unityX) * abx + (pz - a.unityZ) * abz) / lenSq;
                    if (t < 0f) t = 0f;
                    else if (t > 1f) t = 1f;
                }
                else
                {
                    t = 0f;
                }

                float cx = a.unityX + abx * t;
                float cz = a.unityZ + abz * t;
                float ox = px - cx;
                float oz = pz - cz;
                float distSq = ox * ox + oz * oz;

                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    bestStart = i;
                    bestEnd = i + 1;
                    bestT = t;
                    bestAbx = abx;
                    bestAbz = abz;
                    bestOx = ox;
                    bestOz = oz;
                }
            }

            // 2D cross product of downstream segment direction and (p - proj):
            //   > 0 => Left bank (ENE / Zghurivka)
            //   < 0 => Right bank (WSW / Usivka)
            float cross2D = bestAbx * bestOz - bestAbz * bestOx;
            int sideSign = cross2D > SideEpsilon ? 1 : (cross2D < -SideEpsilon ? -1 : 0);

            best = new ProjectionResult(bestStart, bestEnd, bestT, Mathf.Sqrt(bestDistSq), sideSign);
            return true;
        }

        private static float InterpolateWetHalfWidth(
            SupiyCenterline data,
            ProjectionResult proj,
            HydrologyMode mode)
        {
            SupiyCenterlineStation a = data.GetStation(proj.SegmentStartIndex);
            SupiyCenterlineStation b = data.GetStation(proj.SegmentEndIndex);

            bool isLow = mode == HydrologyMode.ModernLowWater;
            float wA;
            float wB;

            if (proj.SideSign > 0)
            {
                wA = isLow ? a.halfLeftLowU : a.halfLeftHighU;
                wB = isLow ? b.halfLeftLowU : b.halfLeftHighU;
            }
            else if (proj.SideSign < 0)
            {
                wA = isLow ? a.halfRightLowU : a.halfRightHighU;
                wB = isLow ? b.halfRightLowU : b.halfRightHighU;
            }
            else
            {
                wA = isLow ? Mathf.Max(a.halfLeftLowU, a.halfRightLowU) : Mathf.Max(a.halfLeftHighU, a.halfRightHighU);
                wB = isLow ? Mathf.Max(b.halfLeftLowU, b.halfRightLowU) : Mathf.Max(b.halfLeftHighU, b.halfRightHighU);
            }

            if (!string.Equals(a.reach, b.reach, StringComparison.Ordinal))
            {
                return proj.SegmentT < 0.5f ? wA : wB;
            }

            return Mathf.Lerp(wA, wB, proj.SegmentT);
        }

        private static float InterpolateWaterY(
            SupiyCenterline data,
            ProjectionResult proj,
            HydrologyMode mode)
        {
            SupiyCenterlineStation a = data.GetStation(proj.SegmentStartIndex);
            SupiyCenterlineStation b = data.GetStation(proj.SegmentEndIndex);

            float yA = mode == HydrologyMode.ModernLowWater ? a.yWaterLow : a.yWaterHigh;
            float yB = mode == HydrologyMode.ModernLowWater ? b.yWaterLow : b.yWaterHigh;

            // Never interpolate smoothly across a dam step between different reaches:
            // snap to the upstream reach (t < 0.5) or downstream reach (t >= 0.5).
            if (!string.Equals(a.reach, b.reach, StringComparison.Ordinal))
            {
                return proj.SegmentT < 0.5f ? yA : yB;
            }

            return Mathf.Lerp(yA, yB, proj.SegmentT);
        }
    }
}
