using System;
using System.Collections.Generic;
using UnityEngine;

namespace Usivka3D.Hydrology
{
    public enum HydrologyStateId
    {
        HistoricalHighWater,
        ModernLowWater
    }

    public enum ValueProvenance
    {
        ConfirmedFact,
        OralHistoryReference,
        DesignAssumption,
        Unspecified
    }

    [Serializable]
    public struct NullableDoubleSpec
    {
        [SerializeField]
        private bool hasValue;

        [SerializeField]
        private double value;

        public bool HasValue => hasValue;

        public double Value => value;

        public double? AsNullable() => hasValue ? value : (double?)null;

        public void Set(double? v)
        {
            if (v.HasValue)
            {
                hasValue = true;
                value = v.Value;
            }
            else
            {
                hasValue = false;
                value = 0.0;
            }
        }
    }

    [Serializable]
    public struct NullableFloatSpec
    {
        [SerializeField]
        private bool hasValue;

        [SerializeField]
        private float value;

        public bool HasValue => hasValue;

        public float Value => value;

        public float? AsNullable() => hasValue ? value : (float?)null;

        public void Set(float? v)
        {
            if (v.HasValue)
            {
                hasValue = true;
                value = v.Value;
            }
            else
            {
                hasValue = false;
                value = 0f;
            }
        }
    }

    [Serializable]
    public sealed class CrossingInvariantSpec
    {
        [Tooltip("Fixed crossing identifier (e.g., Usivka-Zghurivka_T-1024).")]
        public string crossingId;

        [Tooltip("Human-readable crossing label.")]
        public string label;

        [Tooltip("Road designation (e.g., T-1024, O-101004, H07).")]
        public string roadCode;

        [Tooltip("True when coordinate anchoring is locked for this crossing.")]
        public bool lockCoordinates = true;

        // Unset (hasValue == false) when exact coordinates/elevations/clearances are not confirmed.
        public NullableDoubleSpec lockedEasting;
        public NullableDoubleSpec lockedNorthing;
        public NullableDoubleSpec referenceWaterSurfaceElevationM;
        public NullableDoubleSpec minimumBridgeClearanceM;

        public bool IsValid(out string error)
        {
            if (string.IsNullOrWhiteSpace(crossingId))
            {
                error = "CrossingInvariantSpec.crossingId must not be empty.";
                return false;
            }
            if (!lockCoordinates)
            {
                error = $"Crossing '{crossingId}' must keep lockCoordinates = true.";
                return false;
            }
            error = null;
            return true;
        }
    }

    [Serializable]
    public sealed class SupiyCorridorSpec
    {
        // Corridor width refers to the overall floodplain corridor (not dry land width).
        // Unconfirmed bounds remain unset (HasValue == false).
        public NullableFloatSpec corridorMinWidthM;
        public NullableFloatSpec corridorMaxWidthM;
        public ValueProvenance corridorWidthProvenance = ValueProvenance.OralHistoryReference;

        public List<CrossingInvariantSpec> crossings = new List<CrossingInvariantSpec>();

        public static SupiyCorridorSpec CreateDefaultLockedCrossings()
        {
            return new SupiyCorridorSpec
            {
                corridorWidthProvenance = ValueProvenance.OralHistoryReference,
                crossings = new List<CrossingInvariantSpec>
                {
                    new CrossingInvariantSpec
                    {
                        crossingId = "Usivka-Zghurivka_T-1024",
                        label = "Усівка–Згурівка (T-1024)",
                        roadCode = "T-1024",
                        lockCoordinates = true
                    },
                    new CrossingInvariantSpec
                    {
                        crossingId = "Cherevky-Zghurivka_O-101004",
                        label = "Черевки–Згурівка (O-101004)",
                        roadCode = "O-101004",
                        lockCoordinates = true
                    },
                    new CrossingInvariantSpec
                    {
                        crossingId = "Novyi_Bykiv-Staryi_Bykiv_H07",
                        label = "Новий Биків–Старий Биків (H07)",
                        roadCode = "H07",
                        lockCoordinates = true
                    }
                }
            };
        }

        public bool IsValid(out string error)
        {
            var minW = corridorMinWidthM.AsNullable();
            var maxW = corridorMaxWidthM.AsNullable();
            if (minW.HasValue && maxW.HasValue && minW.Value > maxW.Value)
            {
                error = "SupiyCorridorSpec corridorMinWidthM cannot exceed corridorMaxWidthM.";
                return false;
            }

            if (crossings == null || crossings.Count != 3)
            {
                error = "SupiyCorridorSpec must define exactly 3 fixed crossings.";
                return false;
            }

            foreach (var crossing in crossings)
            {
                if (crossing == null)
                {
                    error = "SupiyCorridorSpec contains a null crossing entry.";
                    return false;
                }
                if (!crossing.IsValid(out var crossingError))
                {
                    error = crossingError;
                    return false;
                }
            }

            error = null;
            return true;
        }
    }

    [Serializable]
    public sealed class HydraulicGeometrySpec
    {
        // Depths are measured downward from the water surface to the bed.
        // Unverified dimensions remain unset (HasValue == false).
        public NullableFloatSpec mainChannelDepthFromSurfaceM;
        public NullableFloatSpec mainChannelWidthM;
        public NullableFloatSpec secondaryChannelDepthFromSurfaceM;
        public NullableFloatSpec secondaryChannelWidthM;
        public NullableFloatSpec waterSlopeAlongValley;
        public ValueProvenance geometryProvenance = ValueProvenance.Unspecified;

        public bool IsValid(out string error)
        {
            var mainDepth = mainChannelDepthFromSurfaceM.AsNullable();
            if (mainDepth.HasValue && mainDepth.Value <= 0f)
            {
                error = "mainChannelDepthFromSurfaceM must be positive when set.";
                return false;
            }

            var mainWidth = mainChannelWidthM.AsNullable();
            if (mainWidth.HasValue && mainWidth.Value <= 0f)
            {
                error = "mainChannelWidthM must be positive when set.";
                return false;
            }

            var secDepth = secondaryChannelDepthFromSurfaceM.AsNullable();
            if (secDepth.HasValue && secDepth.Value <= 0f)
            {
                error = "secondaryChannelDepthFromSurfaceM must be positive when set.";
                return false;
            }

            var secWidth = secondaryChannelWidthM.AsNullable();
            if (secWidth.HasValue && secWidth.Value <= 0f)
            {
                error = "secondaryChannelWidthM must be positive when set.";
                return false;
            }

            error = null;
            return true;
        }
    }

    [Serializable]
    public sealed class OxbowHydrologySpec
    {
        public bool includeOxbowsAndBays = true;
        public NullableFloatSpec oxbowDepthFromSurfaceM;
        public NullableFloatSpec wetlandTransitionBandM;
        public NullableFloatSpec dryIslandShare;
        public ValueProvenance oxbowProvenance = ValueProvenance.DesignAssumption;

        public bool IsValid(out string error)
        {
            var oxbowDepth = oxbowDepthFromSurfaceM.AsNullable();
            if (oxbowDepth.HasValue && oxbowDepth.Value <= 0f)
            {
                error = "oxbowDepthFromSurfaceM must be positive when set.";
                return false;
            }

            var wetlandBand = wetlandTransitionBandM.AsNullable();
            if (wetlandBand.HasValue && wetlandBand.Value < 0f)
            {
                error = "wetlandTransitionBandM cannot be negative when set.";
                return false;
            }

            var islandShare = dryIslandShare.AsNullable();
            if (islandShare.HasValue && (islandShare.Value < 0f || islandShare.Value > 1f))
            {
                error = "dryIslandShare must be within [0, 1] when set.";
                return false;
            }

            error = null;
            return true;
        }
    }

    [Serializable]
    public sealed class WaterStateProfile
    {
        public HydrologyStateId stateId;

        // Initial design assumptions for floodplain inundation ratio.
        public float targetFloodplainFillRatio;
        public ValueProvenance fillRatioProvenance = ValueProvenance.DesignAssumption;

        // Absolute water surface elevation and relative water surface offset are kept separate;
        // unconfirmed values remain unset (HasValue == false).
        public NullableDoubleSpec absoluteWaterSurfaceElevationM;
        public NullableDoubleSpec relativeWaterSurfaceOffsetM;

        public HydraulicGeometrySpec hydraulicGeometry = new HydraulicGeometrySpec();
        public OxbowHydrologySpec oxbowHydrology = new OxbowHydrologySpec();

        public bool IsValid(out string error)
        {
            if (targetFloodplainFillRatio < 0f || targetFloodplainFillRatio > 1f)
            {
                error = $"State {stateId}: targetFloodplainFillRatio must be in [0, 1].";
                return false;
            }
            if (hydraulicGeometry == null)
            {
                error = $"State {stateId}: hydraulicGeometry must not be null.";
                return false;
            }
            if (!hydraulicGeometry.IsValid(out var geometryError))
            {
                error = geometryError;
                return false;
            }
            if (oxbowHydrology == null)
            {
                error = $"State {stateId}: oxbowHydrology must not be null.";
                return false;
            }
            if (!oxbowHydrology.IsValid(out var oxbowError))
            {
                error = oxbowError;
                return false;
            }
            error = null;
            return true;
        }
    }

    [CreateAssetMenu(
        fileName = "HydrologyStateConfig",
        menuName = "Usivka3D/Hydrology/Hydrology State Config"
    )]
    public sealed class HydrologyStateConfig : ScriptableObject
    {
        [SerializeField]
        private HydrologyStateId activeState = HydrologyStateId.HistoricalHighWater;

        [SerializeField]
        private SupiyCorridorSpec corridor = SupiyCorridorSpec.CreateDefaultLockedCrossings();

        [SerializeField]
        private WaterStateProfile historicalHighWater = new WaterStateProfile
        {
            stateId = HydrologyStateId.HistoricalHighWater,
            targetFloodplainFillRatio = 0.75f,
            fillRatioProvenance = ValueProvenance.DesignAssumption,
            hydraulicGeometry = new HydraulicGeometrySpec
            {
                geometryProvenance = ValueProvenance.OralHistoryReference
            },
            oxbowHydrology = new OxbowHydrologySpec
            {
                includeOxbowsAndBays = true,
                oxbowProvenance = ValueProvenance.DesignAssumption
            }
        };

        [SerializeField]
        private WaterStateProfile modernLowWater = new WaterStateProfile
        {
            stateId = HydrologyStateId.ModernLowWater,
            targetFloodplainFillRatio = 0.15f,
            fillRatioProvenance = ValueProvenance.DesignAssumption,
            hydraulicGeometry = new HydraulicGeometrySpec
            {
                geometryProvenance = ValueProvenance.Unspecified
            },
            oxbowHydrology = new OxbowHydrologySpec
            {
                includeOxbowsAndBays = false,
                oxbowProvenance = ValueProvenance.Unspecified
            }
        };

        public HydrologyStateId ActiveState => activeState;

        public WaterStateProfile ActiveProfile => GetProfile(activeState);

        public SupiyCorridorSpec Corridor => corridor;

        public WaterStateProfile GetProfile(HydrologyStateId stateId)
        {
            return stateId == HydrologyStateId.ModernLowWater ? modernLowWater : historicalHighWater;
        }

        public void SetActiveState(HydrologyStateId nextState)
        {
            activeState = nextState;
        }

        public bool ValidateConfiguration(out string error)
        {
            if (corridor == null)
            {
                error = "HydrologyStateConfig corridor must not be null.";
                return false;
            }
            if (!corridor.IsValid(out var corridorError))
            {
                error = corridorError;
                return false;
            }
            if (historicalHighWater == null)
            {
                error = "HydrologyStateConfig historicalHighWater profile must not be null.";
                return false;
            }
            if (!historicalHighWater.IsValid(out var highWaterError))
            {
                error = highWaterError;
                return false;
            }
            if (modernLowWater == null)
            {
                error = "HydrologyStateConfig modernLowWater profile must not be null.";
                return false;
            }
            if (!modernLowWater.IsValid(out var lowWaterError))
            {
                error = lowWaterError;
                return false;
            }
            error = null;
            return true;
        }

        private void OnValidate()
        {
            if (corridor == null)
            {
                corridor = SupiyCorridorSpec.CreateDefaultLockedCrossings();
            }
            if (historicalHighWater != null)
            {
                historicalHighWater.stateId = HydrologyStateId.HistoricalHighWater;
            }
            if (modernLowWater != null)
            {
                modernLowWater.stateId = HydrologyStateId.ModernLowWater;
            }
        }
    }
}