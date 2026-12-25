// ============================================================================
// SupiyCenterline.cs — ScriptableObject for 111-Station Stepped Supiy Profile
// Usivka3D | Unity 6.6 (6000.6.12f1) | Stage D06-B2 (D06-B2-FIX)
// ============================================================================
// Pure runtime data container (zero UnityEditor dependencies in builds).
// Must reside in its own file named SupiyCenterline.cs per Unity 6 MonoScript
// serialization rules for ScriptableObject assets.
//
// Stores:
//   - 111 stepped stations from D06_B1_Centerline_Proposal.csv (R1..R4);
//   - Per-station left/right DEM 8-connected wet half-widths from
//     D06B2_WetWidths.csv (HalfLeft/HalfRight for HighWater & LowWater);
//   - Separate nominal carved-channel widths (35 m = 14 u High; 22 m = 8.8 u Low),
//     kept strictly separate from the wet floodplain zone;
//   - Coordinate conversion metadata (K = 0.40, Ky = 0.40, Y formula) and
//     reference pier position (not placed in D06-B2).
// ============================================================================

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Usivka3D.Hydrology
{
    [Serializable]
    public struct SupiyCenterlineStation
    {
        public int index;
        public float sU;
        public float unityX;
        public float unityZ;
        public string reach;
        public float hBedDemM;
        public float yBedDem;
        public float hWaterHighM;
        public float yWaterHigh;
        public float hWaterLowM;
        public float yWaterLow;
        public string qaFlag;

        // Per-station 8-connected flood-fill wet half-widths (Unity units)
        // measured perpendicular to downstream direction:
        //   Left  (+cross2D, ENE / Zghurivka bank)
        //   Right (-cross2D, WSW / Usivka bank)
        public float halfLeftHighU;
        public float halfRightHighU;
        public float halfLeftLowU;
        public float halfRightLowU;
    }

    public sealed class SupiyCenterline : ScriptableObject
    {
        [Header("Provenance & Coordinate Conversion Metadata")]
        [SerializeField] private string sourceCsvName = "D06_B1_Centerline_Proposal.csv";
        [SerializeField] private string sourceCsvSha256 = string.Empty;
        [SerializeField] private string wetWidthsCsvName = "D06B2_WetWidths.csv";
        [SerializeField] private string wetWidthsCsvSha256 = string.Empty;
        [SerializeField] private float horizontalScaleK = 0.40f;
        [SerializeField] private float verticalScaleKy = 0.40f;
        [SerializeField] private float referenceElevationM = 120.0f;
        [SerializeField] private string yFormula = "UnityY = (H_real - 120.0) * 0.40";

        [Header("Nominal Carved-Channel Width Reference (Separate from Wet Floodplain Zone)")]
        [SerializeField] private float nominalChannelWidthHighM = 35.0f; // 14.0 u at K=0.40
        [SerializeField] private float nominalChannelWidthLowM = 22.0f;  // 8.8 u at K=0.40

        [Header("Reference Only (Not Placed in D06-B2)")]
        [SerializeField] private Vector3 pierReferencePosition = new Vector3(1179.2f, 1.334f, -66.5f);

        [Header("111 Stepped Centerline Stations (R1-R4)")]
        [SerializeField] private List<SupiyCenterlineStation> stations = new List<SupiyCenterlineStation>();

        public string SourceCsvName => sourceCsvName;
        public string SourceCsvSha256 => sourceCsvSha256;
        public string WetWidthsCsvName => wetWidthsCsvName;
        public string WetWidthsCsvSha256 => wetWidthsCsvSha256;
        public float HorizontalScaleK => horizontalScaleK;
        public float VerticalScaleKy => verticalScaleKy;
        public float ReferenceElevationM => referenceElevationM;
        public string YFormula => yFormula;

        /// <summary>Proposed carved main-channel width for HistoricalHighWater in real meters (35 m).</summary>
        public float NominalChannelWidthHighM => nominalChannelWidthHighM;

        /// <summary>Proposed carved main-channel width for HistoricalHighWater in Unity units (14.0 u).</summary>
        public float NominalChannelWidthHighU => nominalChannelWidthHighM * horizontalScaleK;

        /// <summary>Proposed carved main-channel width for ModernLowWater in real meters (22 m).</summary>
        public float NominalChannelWidthLowM => nominalChannelWidthLowM;

        /// <summary>Proposed carved main-channel width for ModernLowWater in Unity units (8.8 u).</summary>
        public float NominalChannelWidthLowU => nominalChannelWidthLowM * horizontalScaleK;

        public Vector3 PierReferencePosition => pierReferencePosition;
        public int StationCount => stations != null ? stations.Count : 0;

        public SupiyCenterlineStation GetStation(int index) => stations[index];

        public float RealMetersToUnityY(float realMeters)
        {
            return (realMeters - referenceElevationM) * verticalScaleKy;
        }

        public float UnityYToRealMeters(float unityY)
        {
            return referenceElevationM + (verticalScaleKy > 1e-6f ? unityY / verticalScaleKy : 0f);
        }

#if UNITY_EDITOR
        public void SetData(
            List<SupiyCenterlineStation> sourceStations,
            string sourceCsvName,
            string sourceCsvSha256,
            string wetWidthsCsvName,
            string wetWidthsCsvSha256,
            float horizontalScaleK,
            float verticalScaleKy,
            float referenceElevationM,
            string yFormula,
            float nominalChannelWidthHighM,
            float nominalChannelWidthLowM,
            Vector3 pierReferencePosition)
        {
            this.sourceCsvName = sourceCsvName;
            this.sourceCsvSha256 = sourceCsvSha256;
            this.wetWidthsCsvName = wetWidthsCsvName;
            this.wetWidthsCsvSha256 = wetWidthsCsvSha256;
            this.horizontalScaleK = horizontalScaleK;
            this.verticalScaleKy = verticalScaleKy;
            this.referenceElevationM = referenceElevationM;
            this.yFormula = yFormula;
            this.nominalChannelWidthHighM = nominalChannelWidthHighM;
            this.nominalChannelWidthLowM = nominalChannelWidthLowM;
            this.pierReferencePosition = pierReferencePosition;
            this.stations = new List<SupiyCenterlineStation>(sourceStations);
        }
#endif
    }
}
