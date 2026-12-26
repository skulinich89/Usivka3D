// ============================================================================
// SupiyWaterModeSwitch.cs — Runtime Hydrology Water Level Switcher
// Usivka3D | Unity 6.6 (6000.6.12f1) | Stage D06-C3
// ============================================================================
// PURPOSE:
//   Attached to the Supiy_Water root GameObject (world origin (0, 0, 0)).
//   Reads SupiyHydrologyQuery.DefaultMode and shifts the Supiy_Water root Y:
//     - HistoricalHighWater -> Y = 0.00 u (default; mesh built at High level)
//     - ModernLowWater      -> Y = -0.28 u (exact -0.70 m drop on R2/R3 #043..#074)
//
// DEPENDENCIES:
//   - UnityEngine and Usivka3D.Hydrology.SupiyHydrologyQuery only.
//   - Zero UnityEditor dependencies (safe for player builds).
//   - Does NOT touch Terrain, NavMesh, AudioHub, or shader parameters.
// ============================================================================

using UnityEngine;

namespace Usivka3D.Hydrology
{
    [DisallowMultipleComponent]
    public sealed class SupiyWaterModeSwitch : MonoBehaviour
    {
        [Header("Root Vertical Positions (Unity Units)")]
        [Tooltip("Root local Y in HistoricalHighWater mode (mesh vertices are authored at HighWater).")]
        [SerializeField] private float highWaterRootY = 0.0f;

        [Tooltip("Vertical offset from HighWater to ModernLowWater (-0.28 u = -0.70 m exact on R2/R3 #043..#074).")]
        [SerializeField] private float lowWaterOffsetY = -0.28f;

        [Header("Synchronization")]
        [SerializeField] private bool syncOnEnable = true;
        [SerializeField] private bool syncInUpdate = true;

        private HydrologyMode lastAppliedMode = HydrologyMode.HistoricalHighWater;
        private bool hasAppliedOnce;

        public HydrologyMode AppliedMode => lastAppliedMode;
        public float HighWaterRootY => highWaterRootY;
        public float LowWaterOffsetY => lowWaterOffsetY;

        private void OnEnable()
        {
            if (syncOnEnable)
            {
                ApplyCurrentMode();
            }
        }

        private void Update()
        {
            if (!syncInUpdate)
            {
                return;
            }

            HydrologyMode current = SupiyHydrologyQuery.DefaultMode;
            if (!hasAppliedOnce || current != lastAppliedMode)
            {
                ApplyModeInternal(current);
            }
        }

        /// <summary>
        /// Applies SupiyHydrologyQuery.DefaultMode immediately to this transform's Y position.
        /// </summary>
        [ContextMenu("Apply Current Hydrology Mode")]
        public void ApplyCurrentMode()
        {
            ApplyModeInternal(SupiyHydrologyQuery.DefaultMode);
        }

        /// <summary>
        /// Sets SupiyHydrologyQuery.DefaultMode and updates the Supiy_Water root Y immediately.
        /// </summary>
        public void SetMode(HydrologyMode mode)
        {
            SupiyHydrologyQuery.DefaultMode = mode;
            ApplyModeInternal(mode);
        }

        [ContextMenu("Test: HistoricalHighWater (Y = 0.00)")]
        private void ContextTestHighWater()
        {
            SetMode(HydrologyMode.HistoricalHighWater);
            Debug.Log($"[SupiyWaterModeSwitch] Switched to HistoricalHighWater (root Y = {transform.localPosition.y:F3} u).");
        }

        [ContextMenu("Test: ModernLowWater (Y = -0.28)")]
        private void ContextTestLowWater()
        {
            SetMode(HydrologyMode.ModernLowWater);
            Debug.Log($"[SupiyWaterModeSwitch] Switched to ModernLowWater (root Y = {transform.localPosition.y:F3} u).");
        }

        [ContextMenu("Test: Toggle High / Low Water")]
        private void ContextToggleMode()
        {
            HydrologyMode next = lastAppliedMode == HydrologyMode.HistoricalHighWater
                ? HydrologyMode.ModernLowWater
                : HydrologyMode.HistoricalHighWater;
            SetMode(next);
            Debug.Log($"[SupiyWaterModeSwitch] Toggled to {next} (root Y = {transform.localPosition.y:F3} u).");
        }

        private void ApplyModeInternal(HydrologyMode mode)
        {
            float targetY = mode == HydrologyMode.ModernLowWater
                ? highWaterRootY + lowWaterOffsetY
                : highWaterRootY;

            Vector3 p = transform.localPosition;
            if (!hasAppliedOnce || Mathf.Abs(p.y - targetY) > 1e-5f)
            {
                p.y = targetY;
                transform.localPosition = p;
            }

            lastAppliedMode = mode;
            hasAppliedOnce = true;
        }
    }
}
