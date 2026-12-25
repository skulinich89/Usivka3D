// ============================================================================
// D06B2_HydroData.cs — Supiy Hydrology Data & Crossing Anchors Setup Tool
// Unity 6.6 (6000.6.12f1) | Editor-only tool (Stage D06-B2 / D06-B2-FIX)
// ============================================================================
// SCOPE:
//   1. Create Assets/Resources/Hydrology/SupiyCenterline.asset (SupiyCenterline
//      ScriptableObject) populated with:
//        - 111 stations from E:\Usivka3D\D06_B1_Centerline_Proposal.csv;
//        - Per-station left/right 8-connected DEM wet half-widths from
//          E:\Usivka3D\D06B2_Script\D06B2_WetWidths.csv (both SHA-256 verified);
//        - Separate nominal carved-channel width reference (35 m High / 22 m Low),
//          strictly NOT mixed with the wet floodplain zone;
//        - K/Ky/Y-formula metadata + reference pier position (not placed).
//   2. Populate Assets/Scripts/Hydrology/HydrologyStateConfig.asset via
//      SerializedObject:
//        - corridor.crossings[0..2].lockedEasting / lockedNorthing (UTM EPSG:32636
//          from Assets/RoadNetwork_Data/Usivka3D_coordinates_v2.csv);
//        - historicalHighWater.absoluteWaterSurfaceElevationM = 122.91 m (#059);
//        - modernLowWater.absoluteWaterSurfaceElevationM      = 122.22 m (#059);
//        - mainChannelDepthFromSurfaceM & mainChannelWidthM MUST remain unset
//          (hasValue == false) for both regimes.
//   3. Move the 3 Supiy_Relief_Modifier crossing anchors (Y = SampleHeight,
//      Rotation and Scale untouched):
//        - GO:40116435   Supiy_Relief_Modifier/Anchor_T1024_Usivka_Zghurivka
//            -> Dam 1 (1910.4, SampleHeight, -982.9)
//        - GO:111645882  Supiy_Relief_Modifier/Anchor_O101004_Cherevky_Zghurivka
//            -> Dam 2 (3028.3, SampleHeight, -2761.4)
//        - GO:1004072037 Supiy_Relief_Modifier/Anchor_H07_NovyiBykiv_StaryiBykiv
//            -> Dam 3 (-201.9, SampleHeight, +2794.7)
//   4. Dry Run & Post-Check query verification via SupiyHydrologyQuery on:
//        Church, Hata Фермерка Ярина, Farm/Paddock, People/Villager5, Player
//        (expect IsInWetCorridor=false, DistanceToWater(High) >= 150 u) and
//        Pier_Cand_B_Closest (1179.2, -66.5) (expect DistanceToWater <= 20 u).
//
// SAFETY GUARANTEES:
//   - Default mode is Dry Run (strictly read-only; writes CSV log outside repo).
//   - EXECUTE requires EditorUtility.DisplayDialog confirmation, uses ONE Undo
//     group with full rollback (Undo.RevertAllDownToGroup + DeleteAsset if new)
//     on any exception or post-check failure.
//   - NEVER calls SaveScene, SaveOpenScenes, SaveAssets, BuildNavMesh,
//     TerrainData.SetHeights, WorldBuilder, or modifies Terrain_Final_4097.asset.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Usivka3D.Hydrology;
using Object = UnityEngine.Object;

public static class D06B2_HydroData
{
    private const string LogPrefix = "[D06B2_HydroData]";

    private const string MenuDryRun = "Usivka3D/D06-B2/1 Dry Run";
    private const string MenuExecute = "Usivka3D/D06-B2/2 EXECUTE";

    // Verified project & external paths
    private const string ExpectedScenePath = "Assets/Scenes/Usivka3D.unity";
    private const string ExpectedTerrainAssetPath = "Assets/Generated/Terrain_Final_4097.asset";
    private const string ExpectedTerrainAssetGuid = "7ca44a898daae4c46a5f3bdb41f42702";
    private const string HydrologyConfigAssetPath = "Assets/Scripts/Hydrology/HydrologyStateConfig.asset";
    private const string HydrologyConfigAssetGuid = "0bbdae7241cc92444a3b6f0fcb26cd0a";
    private const string CenterlineAssetPath = "Assets/Resources/Hydrology/SupiyCenterline.asset";
    private const string GisCoordinatesCsvRelPath = "Assets/RoadNetwork_Data/Usivka3D_coordinates_v2.csv";

    private const string CenterlineSourceCsvPath = @"E:\Usivka3D\D06_B1_Centerline_Proposal.csv";
    private const string ExpectedCenterlineCsvSha256 = "8D3D78872AB7690E64EFEBE8012E14049F749DFE12EF501B36C7B4B672A06D32";
    private const string WetWidthsSourceCsvPath = @"E:\Usivka3D\D06B2_Script\D06B2_WetWidths.csv";
    private const string ExpectedWetWidthsCsvSha256 = "70694B0D0B5343DF6385D836637D4A53E7C8CC19C239A11FE1D5F05828DBE2F4";
    private const string ExternalLogDir = @"E:\Usivka3D\D05A_Logs";
    private const string LogFilePrefix = "D06B2_";

    // Terrain invariants (Terrain_Final_4097)
    private const ulong ExpectedTerrainGoId = 1742740867UL;
    private const string ExpectedTerrainPath = "Ground/Terrain";
    private static readonly Vector3 ExpectedTerrainPos = new Vector3(-4100.0f, -12.0f, -4100.0f);
    private static readonly Vector3 ExpectedTerrainSize = new Vector3(8200.0f, 32.0f, 8200.0f);
    private const int ExpectedTerrainHeightmapRes = 4097;

    // Supiy_Relief_Modifier parent & metadata constants
    private const ulong ExpectedModifierGoId = 83086410UL;
    private const string ExpectedModifierPath = "Supiy_Relief_Modifier";
    private const int ExpectedStationCount = 111;
    private const int UsivkaReferenceStationIdx = 59; // s = 5900 u, near Pier_Cand_B_Closest
    private const double ExpectedUsivkaWaterHighM = 122.91;
    private const double ExpectedUsivkaWaterLowM = 122.22;

    // Separate nominal carved-channel widths (D06-C reference, NOT mixed with wet floodplain zone)
    private const float NominalChannelWidthHighM = 35.0f; // 14.0 u at K=0.40
    private const float NominalChannelWidthLowM = 22.0f;  // 8.8 u at K=0.40
    private static readonly Vector3 PierCandidateRefPos = new Vector3(1179.2f, 1.334f, -66.5f);

    // Dry Run / Post-Check query QA thresholds
    private const float VillageMinDistToWaterHighU = 150.0f;
    private const float PierMaxDistToWaterU = 20.0f;

    private const float PosMatchTolerance = 0.01f;
    private const float PostPosTolerance = 0.001f;
    private const double UtmTolerance = 1e-4;
    private const double ElevTolerance = 1e-4;

    private readonly struct CrossingSpec
    {
        public readonly int ConfigIndex;
        public readonly string CrossingId;
        public readonly string RoadCode;
        public readonly string GisFeatureId;
        public readonly double ExpectedUtmE;
        public readonly double ExpectedUtmN;
        public readonly ulong AnchorGoId;
        public readonly string AnchorPath;
        public readonly Vector3 OldAnchorPos;
        public readonly Vector2 TargetUnityXZ;

        public CrossingSpec(
            int configIndex,
            string crossingId,
            string roadCode,
            string gisFeatureId,
            double expectedUtmE,
            double expectedUtmN,
            ulong anchorGoId,
            string anchorPath,
            Vector3 oldAnchorPos,
            Vector2 targetUnityXZ)
        {
            ConfigIndex = configIndex;
            CrossingId = crossingId;
            RoadCode = roadCode;
            GisFeatureId = gisFeatureId;
            ExpectedUtmE = expectedUtmE;
            ExpectedUtmN = expectedUtmN;
            AnchorGoId = anchorGoId;
            AnchorPath = anchorPath;
            OldAnchorPos = oldAnchorPos;
            TargetUnityXZ = targetUnityXZ;
        }
    }

    private readonly struct QueryCheckpointSpec
    {
        public readonly string Label;
        public readonly ulong GoId; // 0 for non-scene reference point (Pier)
        public readonly string ExpectedPath;
        public readonly Vector3 FallbackPos;
        public readonly bool IsPierCandidate;

        public QueryCheckpointSpec(string label, ulong goId, string expectedPath, Vector3 fallbackPos, bool isPierCandidate)
        {
            Label = label;
            GoId = goId;
            ExpectedPath = expectedPath;
            FallbackPos = fallbackPos;
            IsPierCandidate = isPierCandidate;
        }
    }

    // Verified 1-to-1 mapping from Assets/Scenes/Usivka3D.unity + HydrologyStateConfig.asset
    // + Assets/RoadNetwork_Data/Usivka3D_coordinates_v2.csv
    private static readonly CrossingSpec[] CrossingSpecs =
    {
        new CrossingSpec(
            configIndex: 0,
            crossingId: "Usivka-Zghurivka_T-1024",
            roadCode: "T-1024",
            gisFeatureId: "dam_1_usivka_zhurivka",
            expectedUtmE: 409759.46382927365,
            expectedUtmN: 5595909.107364558,
            anchorGoId: 40116435UL,
            anchorPath: "Supiy_Relief_Modifier/Anchor_T1024_Usivka_Zghurivka",
            oldAnchorPos: new Vector3(110.0f, 0.045705795f, -278.4f),
            targetUnityXZ: new Vector2(1910.4f, -982.9f)),
        new CrossingSpec(
            configIndex: 1,
            crossingId: "Cherevky-Zghurivka_O-101004",
            roadCode: "O-101004",
            gisFeatureId: "dam_2_cherevky_zhurivka",
            expectedUtmE: 412554.33137091296,
            expectedUtmN: 5591462.859904727,
            anchorGoId: 111645882UL,
            anchorPath: "Supiy_Relief_Modifier/Anchor_O101004_Cherevky_Zghurivka",
            oldAnchorPos: new Vector3(110.0f, 0.074931145f, -105.60001f),
            targetUnityXZ: new Vector2(3028.3f, -2761.4f)),
        new CrossingSpec(
            configIndex: 2,
            crossingId: "Novyi_Bykiv-Staryi_Bykiv_H07",
            roadCode: "H07",
            gisFeatureId: "dam_3_staryi_bykiv_novyi_bykiv",
            expectedUtmE: 404478.8815066828,
            expectedUtmN: 5605353.278969725,
            anchorGoId: 1004072037UL,
            anchorPath: "Supiy_Relief_Modifier/Anchor_H07_NovyiBykiv_StaryiBykiv",
            oldAnchorPos: new Vector3(110.0f, 1.8627319f, 81.599976f),
            targetUnityXZ: new Vector2(-201.9f, 2794.7f)),
    };

    // 6 required query verification points (5 scene objects + Pier_Cand_B_Closest)
    private static readonly QueryCheckpointSpec[] QueryCheckpoints =
    {
        new QueryCheckpointSpec("Village/Church", 1126039104UL, "Village/Church", Vector3.zero, false),
        new QueryCheckpointSpec("Village/Hata Фермерка Ярина", 533911501UL, "Village/Hata Фермерка Ярина", Vector3.zero, false),
        new QueryCheckpointSpec("Farm/Paddock", 100809266UL, "Farm/Paddock", Vector3.zero, false),
        new QueryCheckpointSpec("People/Villager5", 1005292299UL, "People/Villager5", Vector3.zero, false),
        new QueryCheckpointSpec("Player", 1026542058UL, "Player", Vector3.zero, false),
        new QueryCheckpointSpec("Pier_Cand_B_Closest", 0UL, "(reference)", PierCandidateRefPos, true),
    };

    private sealed class AnchorPlan
    {
        public CrossingSpec Spec;
        public GameObject Go;
        public Vector3 OldPos;
        public Quaternion OldRot;
        public Vector3 OldScale;
        public Vector3 TargetPos;
        public float SampledTerrainY;
        public float TargetRealH;
        public bool AlreadyAtTarget;
        public bool AtExpectedOld;
        public double CsvUtmE;
        public double CsvUtmN;
    }

    private sealed class QueryCheckResult
    {
        public QueryCheckpointSpec Spec;
        public Vector3 WorldPos;
        public float DistToAxisU;
        public int SideSign;
        public float HalfWidthHighU;
        public float HalfWidthLowU;
        public float DistToWaterHighU;
        public float DistToWaterLowU;
        public bool InWetHigh;
        public bool InWetLow;
        public bool Passed;
    }

    private sealed class PlanContext
    {
        public Scene ActiveScene;
        public Terrain Terrain;
        public TerrainData TerrainDataBefore;
        public SupiyTerrainReliefModifier ReliefModifier;
        public HydrologyStateConfig ConfigAsset;
        public string CenterlineCsvSha256;
        public string WetWidthsCsvSha256;
        public readonly List<SupiyCenterlineStation> Stations = new List<SupiyCenterlineStation>(ExpectedStationCount);
        public double TargetWaterHighM;
        public double TargetWaterLowM;
        public readonly List<AnchorPlan> AnchorPlans = new List<AnchorPlan>(3);
        public readonly List<QueryCheckResult> QueryChecks = new List<QueryCheckResult>(6);
        public bool CenterlineAlreadyExists;
        public bool ConfigAlreadyApplied;
        public bool AnchorsAlreadyApplied;
        public bool AlreadyApplied;
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> Warnings = new List<string>();
        public bool Passed;
    }

    // ========================================================================
    // MENU 1: DRY RUN (DEFAULT, STRICTLY READ-ONLY)
    // ========================================================================
    [MenuItem(MenuDryRun, false, 1)]
    public static void RunDryRun()
    {
        PlanContext ctx = BuildAndValidatePlan();
        if (!ctx.Passed)
        {
            string header = ctx.AlreadyApplied
                ? "DRY RUN ЗУПИНЕНО (ІДЕМПОТЕНТНІСТЬ — D06-B2 ВЖЕ ЗАСТОСОВАНО)"
                : "DRY RUN ЗУПИНЕНО (ПОМИЛКИ ПЕРЕДПЕРЕВІРКИ)";
            LogFailure(header, ctx);
            return;
        }

        string csvPath = WriteCsvLog("DryRun", ctx, executed: false);
        LogReport("DRY RUN PASS (ЗМІН У СЦЕНІ ТА ASSETS НЕ ВИКОНУВАЛОСЬ)", ctx, csvPath, executed: false);
    }

    // ========================================================================
    // MENU 2: EXECUTE (CONFIRMED, ONE UNDO GROUP WITH ROLLBACK, NO SAVE/BAKE)
    // ========================================================================
    [MenuItem(MenuExecute, false, 2)]
    public static void RunExecute()
    {
        PlanContext ctx = BuildAndValidatePlan();
        if (!ctx.Passed)
        {
            string header = ctx.AlreadyApplied
                ? "EXECUTE ЗУПИНЕНО (ІДЕМПОТЕНТНІСТЬ — D06-B2 ВЖЕ ЗАСТОСОВАНО)"
                : "EXECUTE ЗУПИНЕНО (ПОМИЛКИ ПЕРЕДПЕРЕВІРКИ)";
            LogFailure(header, ctx);
            return;
        }

        string confirmMsg =
            "Виконати D06-B2 (Hydrology Data & Crossing Anchors)?\n\n" +
            $"1) Створити: {CenterlineAssetPath}\n" +
            $"   - {ctx.Stations.Count} станцій (R1-R4) + постанційні ліві/праві півширини (D06B2_WetWidths.csv)\n" +
            $"   - Окрема номінальна ширина русла: {NominalChannelWidthHighM:F0} м High / {NominalChannelWidthLowM:F0} м Low\n" +
            $"2) Оновити через SerializedObject: {HydrologyConfigAssetPath}\n" +
            $"   - 3 переправи lockedEasting / lockedNorthing (UTM EPSG:32636)\n" +
            $"   - HistoricalHighWater = {ctx.TargetWaterHighM:F2} м, ModernLowWater = {ctx.TargetWaterLowM:F2} м\n" +
            $"   - mainChannelDepth/Width залишаються hasValue=0\n" +
            $"3) Перенести 3 анкери Supiy_Relief_Modifier на GIS-координати гребель:\n" +
            $"   - Dam1 T-1024   (GO:40116435)   -> (1910.4, {ctx.AnchorPlans[0].TargetPos.y:F3}, -982.9)\n" +
            $"   - Dam2 O-101004 (GO:111645882)  -> (3028.3, {ctx.AnchorPlans[1].TargetPos.y:F3}, -2761.4)\n" +
            $"   - Dam3 H07      (GO:1004072037) -> (-201.9, {ctx.AnchorPlans[2].TargetPos.y:F3}, +2794.7)\n\n" +
            "Terrain_Final_4097.asset, SaveScene, SaveAssets та NavMesh Bake НЕ виконуються.\n" +
            "Усі зміни об'єднано в одну групу Undo з автоматичним відкатом при помилці.";

        if (!EditorUtility.DisplayDialog("D06-B2 EXECUTE — Підтвердження", confirmMsg, "Виконати EXECUTE", "Скасувати"))
        {
            Debug.Log($"{LogPrefix} EXECUTE скасовано користувачем.");
            return;
        }

        // Snapshot terrain spot heights to verify Terrain_Final_4097 was not touched
        float[] terrainSpotBefore = new float[ctx.AnchorPlans.Count];
        for (int i = 0; i < ctx.AnchorPlans.Count; i++)
        {
            terrainSpotBefore[i] = SampleTerrainWorldY(ctx.Terrain, ctx.AnchorPlans[i].Spec.TargetUnityXZ);
        }

        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName("D06-B2 Hydrology Data & Crossing Anchors");
        int undoGroup = Undo.GetCurrentGroup();

        bool createdResourcesFolder = false;
        bool createdHydrologyFolder = false;
        bool createdCenterlineAsset = false;
        bool ok = false;

        try
        {
            // Step 1: Ensure Assets/Resources/Hydrology folder & create SupiyCenterline.asset
            if (!AssetDatabase.IsValidFolder("Assets/Resources"))
            {
                string guid = AssetDatabase.CreateFolder("Assets", "Resources");
                if (string.IsNullOrEmpty(guid))
                {
                    throw new InvalidOperationException("Не вдалося створити папку Assets/Resources.");
                }
                createdResourcesFolder = true;
            }

            if (!AssetDatabase.IsValidFolder("Assets/Resources/Hydrology"))
            {
                string guid = AssetDatabase.CreateFolder("Assets/Resources", "Hydrology");
                if (string.IsNullOrEmpty(guid))
                {
                    throw new InvalidOperationException("Не вдалося створити папку Assets/Resources/Hydrology.");
                }
                createdHydrologyFolder = true;
            }

            SupiyCenterline centerline = ScriptableObject.CreateInstance<SupiyCenterline>();
            centerline.name = "SupiyCenterline";
            PopulateCenterlineInstance(centerline, ctx);

            AssetDatabase.CreateAsset(centerline, CenterlineAssetPath);
            createdCenterlineAsset = true;

            // Step 2: Update HydrologyStateConfig.asset via SerializedObject (Undo-recorded)
            SerializedObject cfgSo = new SerializedObject(ctx.ConfigAsset);
            cfgSo.Update();

            SerializedProperty crossingsProp = cfgSo.FindProperty("corridor.crossings");
            if (crossingsProp == null || crossingsProp.arraySize != 3)
            {
                throw new InvalidOperationException("corridor.crossings у HydrologyStateConfig.asset не знайдено або має розмір != 3.");
            }

            for (int i = 0; i < ctx.AnchorPlans.Count; i++)
            {
                AnchorPlan ap = ctx.AnchorPlans[i];
                SerializedProperty item = crossingsProp.GetArrayElementAtIndex(ap.Spec.ConfigIndex);
                SetNullableDouble(item.FindPropertyRelative("lockedEasting"), ap.CsvUtmE);
                SetNullableDouble(item.FindPropertyRelative("lockedNorthing"), ap.CsvUtmN);
            }

            SetNullableDouble(cfgSo.FindProperty("historicalHighWater.absoluteWaterSurfaceElevationM"), ctx.TargetWaterHighM);
            SetNullableDouble(cfgSo.FindProperty("modernLowWater.absoluteWaterSurfaceElevationM"), ctx.TargetWaterLowM);

            // NOTE: mainChannelDepthFromSurfaceM and mainChannelWidthM are intentionally NOT modified.
            cfgSo.ApplyModifiedProperties();
            EditorUtility.SetDirty(ctx.ConfigAsset);

            // Step 3: Move the 3 Supiy_Relief_Modifier crossing anchors (Y = SampleHeight, Rot/Scale preserved)
            for (int i = 0; i < ctx.AnchorPlans.Count; i++)
            {
                AnchorPlan ap = ctx.AnchorPlans[i];
                Undo.RecordObject(ap.Go.transform, $"D06-B2 Move {ap.Spec.RoadCode} Anchor");
                ap.Go.transform.position = ap.TargetPos;
            }

            // Step 4: Post-execution verification BEFORE committing Undo group
            List<string> postErrors = RunPostExecutionChecks(ctx, terrainSpotBefore);
            if (postErrors.Count > 0)
            {
                RollbackExecute(undoGroup, createdCenterlineAsset, createdHydrologyFolder, createdResourcesFolder);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine($"{LogPrefix} EXECUTE ВІДКОТЕНО (ПРОВАЛ ПОСТПЕРЕВІРКИ, {postErrors.Count} помилок):");
                for (int i = 0; i < postErrors.Count; i++)
                {
                    sb.AppendLine($"  [POST-ERR] {postErrors[i]}");
                }
                Debug.LogError(sb.ToString());
                return;
            }

            ok = true;
        }
        catch (Exception ex)
        {
            RollbackExecute(undoGroup, createdCenterlineAsset, createdHydrologyFolder, createdResourcesFolder);
            Debug.LogError($"{LogPrefix} EXECUTE ПЕРЕРВАНО ВИНЯТКОМ, УСІ ЗМІНИ ВІДКОТЕНО: {ex}");
            return;
        }
        finally
        {
            if (ok)
            {
                Undo.CollapseUndoOperations(undoGroup);
            }
        }

        string csvPath = WriteCsvLog("Execute", ctx, executed: true);
        LogReport(
            "EXECUTE PASS (СЦЕНУ І HYDROLOGYSTATECONFIG НЕ ЗБЕРЕЖЕНО АВТОМАТИЧНО — ПЕРЕВІР І ЗБЕРЕЖИ ВРУЧНУ)",
            ctx,
            csvPath,
            executed: true);
    }

    private static void PopulateCenterlineInstance(SupiyCenterline target, PlanContext ctx)
    {
        target.SetData(
            ctx.Stations,
            sourceCsvName: "D06_B1_Centerline_Proposal.csv",
            sourceCsvSha256: ctx.CenterlineCsvSha256,
            wetWidthsCsvName: "D06B2_WetWidths.csv",
            wetWidthsCsvSha256: ctx.WetWidthsCsvSha256,
            horizontalScaleK: 0.40f,
            verticalScaleKy: 0.40f,
            referenceElevationM: 120.0f,
            yFormula: "UnityY = (H_real - 120.0) * 0.40",
            nominalChannelWidthHighM: NominalChannelWidthHighM,
            nominalChannelWidthLowM: NominalChannelWidthLowM,
            pierReferencePosition: PierCandidateRefPos);
    }

    private static void RollbackExecute(
        int undoGroup,
        bool createdCenterlineAsset,
        bool createdHydrologyFolder,
        bool createdResourcesFolder)
    {
        Undo.RevertAllDownToGroup(undoGroup);

        if (createdCenterlineAsset && AssetDatabase.LoadMainAssetAtPath(CenterlineAssetPath) != null)
        {
            AssetDatabase.DeleteAsset(CenterlineAssetPath);
        }

        if (createdHydrologyFolder && IsAssetFolderEmpty("Assets/Resources/Hydrology"))
        {
            AssetDatabase.DeleteAsset("Assets/Resources/Hydrology");
        }

        if (createdResourcesFolder && IsAssetFolderEmpty("Assets/Resources"))
        {
            AssetDatabase.DeleteAsset("Assets/Resources");
        }
    }

    // ========================================================================
    // PRE-CHECK & PLAN BUILDER (STRICTLY READ-ONLY)
    // ========================================================================
    private static PlanContext BuildAndValidatePlan()
    {
        PlanContext ctx = new PlanContext();

        // 1. Play Mode guard
        if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
        {
            ctx.Errors.Add("Unity Editor перебуває у Play Mode. Зупини Play Mode перед запуском.");
            return ctx;
        }

        // 2. Active scene guard
        if (SceneManager.loadedSceneCount != 1)
        {
            ctx.Errors.Add($"Очікується рівно 1 завантажена сцена, фактично: {SceneManager.loadedSceneCount}.");
            return ctx;
        }

        ctx.ActiveScene = SceneManager.GetActiveScene();
        if (!string.Equals(ctx.ActiveScene.path, ExpectedScenePath, StringComparison.OrdinalIgnoreCase))
        {
            ctx.Errors.Add($"Активна сцена '{ctx.ActiveScene.path}', очікується '{ExpectedScenePath}'.");
            return ctx;
        }

        // 3. Unity 6 MonoScript guard for SupiyCenterline ScriptableObject
        if (!VerifySupiyCenterlineMonoScript(out string monoErr))
        {
            ctx.Errors.Add(monoErr);
            return ctx;
        }

        // 4. Build scene GO ID map
        Dictionary<ulong, GameObject> byGoId = BuildSceneGoIdMap(ctx.ActiveScene, ctx.Errors);
        if (ctx.Errors.Count > 0)
        {
            return ctx;
        }

        // 5. Terrain_Final_4097 guard (read-only)
        ValidateTerrain(byGoId, ctx);

        // 6. Supiy_Relief_Modifier parent & HydrologyStateConfig.asset guard
        ValidateModifierAndConfig(byGoId, ctx);

        // 7. Parse & verify D06_B1_Centerline_Proposal.csv (111 stations + SHA-256 + monotonicity)
        LoadAndVerifyCenterlineCsv(ctx);

        // 8. Parse & verify D06B2_WetWidths.csv (111 stations + SHA-256 + coordinate match)
        if (ctx.Stations.Count == ExpectedStationCount)
        {
            LoadAndVerifyWetWidthsCsv(ctx);
        }

        // 9. Parse & cross-check GIS UTM coordinates from Usivka3D_coordinates_v2.csv
        Dictionary<string, (double easting, double northing)> gisUtm = LoadGisCoordinatesCsv(ctx);

        // 10. Resolve & plan the 3 crossing anchors
        if (ctx.Terrain != null)
        {
            BuildAnchorPlans(byGoId, gisUtm, ctx);
        }

        // 11. Run 6-point SupiyHydrologyQuery verification in-memory (read-only)
        if (ctx.Stations.Count == ExpectedStationCount && ctx.Errors.Count == 0)
        {
            RunInMemoryQueryCheckpoints(byGoId, ctx);
        }

        // 12. Idempotency / partial-state guard
        EvaluateIdempotency(ctx);

        ctx.Passed = ctx.Errors.Count == 0 && !ctx.AlreadyApplied;
        return ctx;
    }

    private static bool VerifySupiyCenterlineMonoScript(out string error)
    {
        SupiyCenterline probe = null;
        try
        {
            probe = ScriptableObject.CreateInstance<SupiyCenterline>();
            MonoScript script = MonoScript.FromScriptableObject(probe);
            if (script == null)
            {
                error = "Unity 6 MonoScript для SupiyCenterline не знайдено! " +
                        "Клас SupiyCenterline : ScriptableObject ПОВИНЕН знаходитися в окремому файлі " +
                        "Assets/Scripts/Hydrology/SupiyCenterline.cs.";
                return false;
            }
            error = null;
            return true;
        }
        finally
        {
            if (probe != null)
            {
                Object.DestroyImmediate(probe);
            }
        }
    }

    private static void ValidateTerrain(Dictionary<ulong, GameObject> byGoId, PlanContext ctx)
    {
        if (!byGoId.TryGetValue(ExpectedTerrainGoId, out GameObject terrainGo))
        {
            ctx.Errors.Add($"Не знайдено Terrain GO:{ExpectedTerrainGoId} ({ExpectedTerrainPath}).");
            return;
        }

        string path = GetHierarchyPath(terrainGo.transform);
        if (!string.Equals(path, ExpectedTerrainPath, StringComparison.Ordinal))
        {
            ctx.Errors.Add($"Terrain GO:{ExpectedTerrainGoId} має шлях '{path}', очікується '{ExpectedTerrainPath}'.");
            return;
        }

        Terrain terrain = terrainGo.GetComponent<Terrain>();
        TerrainCollider collider = terrainGo.GetComponent<TerrainCollider>();
        if (terrain == null || terrain.terrainData == null || collider == null)
        {
            ctx.Errors.Add("Ground/Terrain не має Terrain, TerrainData або TerrainCollider.");
            return;
        }

        if (collider.terrainData != terrain.terrainData)
        {
            ctx.Errors.Add("Terrain.terrainData != TerrainCollider.terrainData.");
            return;
        }

        string tdPath = AssetDatabase.GetAssetPath(terrain.terrainData);
        string tdGuid = AssetDatabase.AssetPathToGUID(tdPath);
        if (!string.Equals(tdPath, ExpectedTerrainAssetPath, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(tdGuid, ExpectedTerrainAssetGuid, StringComparison.OrdinalIgnoreCase))
        {
            ctx.Errors.Add($"Очікується '{ExpectedTerrainAssetPath}' (GUID {ExpectedTerrainAssetGuid}), фактично '{tdPath}' (GUID {tdGuid}).");
            return;
        }

        if (!ApproxVec3(terrain.transform.position, ExpectedTerrainPos, PosMatchTolerance))
        {
            ctx.Errors.Add($"Terrain position = {FmtVec3(terrain.transform.position)}, очікується {FmtVec3(ExpectedTerrainPos)}.");
            return;
        }

        if (!ApproxVec3(terrain.terrainData.size, ExpectedTerrainSize, PosMatchTolerance))
        {
            ctx.Errors.Add($"Terrain size = {FmtVec3(terrain.terrainData.size)}, очікується {FmtVec3(ExpectedTerrainSize)}.");
            return;
        }

        if (terrain.terrainData.heightmapResolution != ExpectedTerrainHeightmapRes)
        {
            ctx.Errors.Add($"Terrain heightmapResolution = {terrain.terrainData.heightmapResolution}, очікується {ExpectedTerrainHeightmapRes}.");
            return;
        }

        ctx.Terrain = terrain;
        ctx.TerrainDataBefore = terrain.terrainData;
    }

    private static void ValidateModifierAndConfig(Dictionary<ulong, GameObject> byGoId, PlanContext ctx)
    {
        if (!byGoId.TryGetValue(ExpectedModifierGoId, out GameObject modGo))
        {
            ctx.Errors.Add($"Не знайдено Supiy_Relief_Modifier GO:{ExpectedModifierGoId}.");
            return;
        }

        string modPath = GetHierarchyPath(modGo.transform);
        if (!string.Equals(modPath, ExpectedModifierPath, StringComparison.Ordinal))
        {
            ctx.Errors.Add($"GO:{ExpectedModifierGoId} має шлях '{modPath}', очікується '{ExpectedModifierPath}'.");
            return;
        }

        if (!ApproxVec3(modGo.transform.position, Vector3.zero, PosMatchTolerance) ||
            Quaternion.Angle(modGo.transform.rotation, Quaternion.identity) > 0.01f ||
            !ApproxVec3(modGo.transform.localScale, Vector3.one, PosMatchTolerance))
        {
            ctx.Errors.Add($"Supiy_Relief_Modifier Transform має несподівані значення: pos={FmtVec3(modGo.transform.position)}, scale={FmtVec3(modGo.transform.localScale)}.");
            return;
        }

        SupiyTerrainReliefModifier mod = modGo.GetComponent<SupiyTerrainReliefModifier>();
        if (mod == null)
        {
            ctx.Errors.Add("На Supiy_Relief_Modifier відсутній компонент SupiyTerrainReliefModifier.");
            return;
        }
        ctx.ReliefModifier = mod;

        HydrologyStateConfig cfg = AssetDatabase.LoadAssetAtPath<HydrologyStateConfig>(HydrologyConfigAssetPath);
        if (cfg == null)
        {
            ctx.Errors.Add($"Не знайдено '{HydrologyConfigAssetPath}'.");
            return;
        }

        string cfgGuid = AssetDatabase.AssetPathToGUID(HydrologyConfigAssetPath);
        if (!string.Equals(cfgGuid, HydrologyConfigAssetGuid, StringComparison.OrdinalIgnoreCase))
        {
            ctx.Errors.Add($"GUID '{HydrologyConfigAssetPath}' = '{cfgGuid}', очікується '{HydrologyConfigAssetGuid}'.");
            return;
        }

        SerializedObject modSo = new SerializedObject(mod);
        Object modCfgRef = modSo.FindProperty("hydrologyConfig")?.objectReferenceValue;
        if (modCfgRef != cfg)
        {
            ctx.Errors.Add("Supiy_Relief_Modifier.hydrologyConfig не посилається на Assets/Scripts/Hydrology/HydrologyStateConfig.asset.");
            return;
        }

        SerializedProperty anchorsProp = modSo.FindProperty("lockedCrossingAnchors");
        if (anchorsProp == null || anchorsProp.arraySize != 3)
        {
            ctx.Errors.Add($"Supiy_Relief_Modifier.lockedCrossingAnchors має розмір {(anchorsProp == null ? -1 : anchorsProp.arraySize)}, очікується 3.");
            return;
        }

        for (int i = 0; i < CrossingSpecs.Length; i++)
        {
            Transform tr = anchorsProp.GetArrayElementAtIndex(i).objectReferenceValue as Transform;
            if (tr == null)
            {
                ctx.Errors.Add($"Supiy_Relief_Modifier.lockedCrossingAnchors[{i}] == null.");
                continue;
            }
            ulong id = GlobalObjectId.GetGlobalObjectIdSlow(tr.gameObject).targetObjectId;
            if (id != CrossingSpecs[i].AnchorGoId)
            {
                ctx.Errors.Add($"lockedCrossingAnchors[{i}] вказує на GO:{id} ('{tr.name}'), очікується GO:{CrossingSpecs[i].AnchorGoId} ('{CrossingSpecs[i].AnchorPath}').");
            }
        }

        SerializedObject cfgSo = new SerializedObject(cfg);
        SerializedProperty crossingsProp = cfgSo.FindProperty("corridor.crossings");
        if (crossingsProp == null || crossingsProp.arraySize != 3)
        {
            ctx.Errors.Add("HydrologyStateConfig.corridor.crossings не має рівно 3 елементів.");
            return;
        }

        for (int i = 0; i < CrossingSpecs.Length; i++)
        {
            SerializedProperty c = crossingsProp.GetArrayElementAtIndex(i);
            string cid = c.FindPropertyRelative("crossingId").stringValue;
            string rcode = c.FindPropertyRelative("roadCode").stringValue;
            if (!string.Equals(cid, CrossingSpecs[i].CrossingId, StringComparison.Ordinal) ||
                !string.Equals(rcode, CrossingSpecs[i].RoadCode, StringComparison.Ordinal))
            {
                ctx.Errors.Add($"crossings[{i}] = ('{cid}', '{rcode}'), очікується ('{CrossingSpecs[i].CrossingId}', '{CrossingSpecs[i].RoadCode}').");
            }
        }

        AssertUnset(cfgSo, "historicalHighWater.hydraulicGeometry.mainChannelDepthFromSurfaceM", ctx.Errors);
        AssertUnset(cfgSo, "historicalHighWater.hydraulicGeometry.mainChannelWidthM", ctx.Errors);
        AssertUnset(cfgSo, "modernLowWater.hydraulicGeometry.mainChannelDepthFromSurfaceM", ctx.Errors);
        AssertUnset(cfgSo, "modernLowWater.hydraulicGeometry.mainChannelWidthM", ctx.Errors);

        ctx.ConfigAsset = cfg;
    }

    private static void LoadAndVerifyCenterlineCsv(PlanContext ctx)
    {
        if (!File.Exists(CenterlineSourceCsvPath))
        {
            ctx.Errors.Add($"Не знайдено вхідний CSV центр-лінії: '{CenterlineSourceCsvPath}'.");
            return;
        }

        ctx.CenterlineCsvSha256 = ComputeFileSha256(CenterlineSourceCsvPath);
        if (!string.Equals(ctx.CenterlineCsvSha256, ExpectedCenterlineCsvSha256, StringComparison.OrdinalIgnoreCase))
        {
            ctx.Errors.Add($"SHA-256 '{CenterlineSourceCsvPath}' = {ctx.CenterlineCsvSha256}, очікується {ExpectedCenterlineCsvSha256}.");
            return;
        }

        string[] lines = File.ReadAllLines(CenterlineSourceCsvPath, Encoding.UTF8);
        if (lines.Length < ExpectedStationCount + 1)
        {
            ctx.Errors.Add($"CSV центр-лінії містить {lines.Length} рядків, очікується мінімум {ExpectedStationCount + 1}.");
            return;
        }

        ctx.Stations.Clear();
        float prevHigh = float.PositiveInfinity;
        float prevLow = float.PositiveInfinity;

        for (int lineIdx = 1; lineIdx < lines.Length; lineIdx++)
        {
            string raw = lines[lineIdx].Trim();
            if (string.IsNullOrEmpty(raw))
            {
                continue;
            }

            List<string> cols = ParseCsvLine(raw);
            if (cols.Count < 12)
            {
                ctx.Errors.Add($"Рядок {lineIdx + 1} у CSV центр-лінії має {cols.Count} колонок, очікується 12.");
                return;
            }

            var st = new SupiyCenterlineStation
            {
                index = int.Parse(cols[0], CultureInfo.InvariantCulture),
                sU = float.Parse(cols[1], CultureInfo.InvariantCulture),
                unityX = float.Parse(cols[2], CultureInfo.InvariantCulture),
                unityZ = float.Parse(cols[3], CultureInfo.InvariantCulture),
                reach = cols[4],
                hBedDemM = float.Parse(cols[5], CultureInfo.InvariantCulture),
                yBedDem = float.Parse(cols[6], CultureInfo.InvariantCulture),
                hWaterHighM = float.Parse(cols[7], CultureInfo.InvariantCulture),
                yWaterHigh = float.Parse(cols[8], CultureInfo.InvariantCulture),
                hWaterLowM = float.Parse(cols[9], CultureInfo.InvariantCulture),
                yWaterLow = float.Parse(cols[10], CultureInfo.InvariantCulture),
                qaFlag = cols[11]
            };

            if (st.index != ctx.Stations.Count)
            {
                ctx.Errors.Add($"Порушено порядок індексів у CSV: рядок {lineIdx + 1} має Idx={st.index}, очікується {ctx.Stations.Count}.");
                return;
            }

            if (st.hWaterHighM > prevHigh + 1e-4f || st.hWaterLowM > prevLow + 1e-4f)
            {
                ctx.Errors.Add($"Порушено монотонність H_water на станції #{st.index:000}.");
                return;
            }

            prevHigh = st.hWaterHighM;
            prevLow = st.hWaterLowM;
            ctx.Stations.Add(st);
        }

        if (ctx.Stations.Count != ExpectedStationCount)
        {
            ctx.Errors.Add($"Очікується {ExpectedStationCount} станцій у CSV, прочитано {ctx.Stations.Count}.");
            return;
        }

        SupiyCenterlineStation refSt = ctx.Stations[UsivkaReferenceStationIdx];
        ctx.TargetWaterHighM = Math.Round(refSt.hWaterHighM, 2);
        ctx.TargetWaterLowM = Math.Round(refSt.hWaterLowM, 2);

        if (Math.Abs(ctx.TargetWaterHighM - ExpectedUsivkaWaterHighM) > ElevTolerance ||
            Math.Abs(ctx.TargetWaterLowM - ExpectedUsivkaWaterLowM) > ElevTolerance)
        {
            ctx.Errors.Add($"Станція #{UsivkaReferenceStationIdx:000} має H_High={ctx.TargetWaterHighM:F2}, H_Low={ctx.TargetWaterLowM:F2}, очікується {ExpectedUsivkaWaterHighM:F2}/{ExpectedUsivkaWaterLowM:F2}.");
        }
    }

    private static void LoadAndVerifyWetWidthsCsv(PlanContext ctx)
    {
        if (!File.Exists(WetWidthsSourceCsvPath))
        {
            ctx.Errors.Add($"Не знайдено CSV півширин мокрої зони: '{WetWidthsSourceCsvPath}'.");
            return;
        }

        ctx.WetWidthsCsvSha256 = ComputeFileSha256(WetWidthsSourceCsvPath);
        if (!string.Equals(ctx.WetWidthsCsvSha256, ExpectedWetWidthsCsvSha256, StringComparison.OrdinalIgnoreCase))
        {
            ctx.Errors.Add($"SHA-256 '{WetWidthsSourceCsvPath}' = {ctx.WetWidthsCsvSha256}, очікується {ExpectedWetWidthsCsvSha256}.");
            return;
        }

        string[] lines = File.ReadAllLines(WetWidthsSourceCsvPath, Encoding.UTF8);
        int parsed = 0;
        for (int lineIdx = 1; lineIdx < lines.Length; lineIdx++)
        {
            string raw = lines[lineIdx].Trim();
            if (string.IsNullOrEmpty(raw))
            {
                continue;
            }

            List<string> cols = ParseCsvLine(raw);
            if (cols.Count < 8)
            {
                ctx.Errors.Add($"Рядок {lineIdx + 1} у D06B2_WetWidths.csv має {cols.Count} колонок, очікується 8.");
                return;
            }

            int idx = int.Parse(cols[0], CultureInfo.InvariantCulture);
            float s = float.Parse(cols[1], CultureInfo.InvariantCulture);
            float x = float.Parse(cols[2], CultureInfo.InvariantCulture);
            float z = float.Parse(cols[3], CultureInfo.InvariantCulture);
            float hlHi = float.Parse(cols[4], CultureInfo.InvariantCulture);
            float hrHi = float.Parse(cols[5], CultureInfo.InvariantCulture);
            float hlLo = float.Parse(cols[6], CultureInfo.InvariantCulture);
            float hrLo = float.Parse(cols[7], CultureInfo.InvariantCulture);

            if (idx != parsed || idx >= ctx.Stations.Count)
            {
                ctx.Errors.Add($"Невідповідність індексу в D06B2_WetWidths.csv: рядок {lineIdx + 1} має Idx={idx}, очікується {parsed}.");
                return;
            }

            SupiyCenterlineStation st = ctx.Stations[idx];
            if (Mathf.Abs(st.sU - s) > 0.1f || Mathf.Abs(st.unityX - x) > 0.15f || Mathf.Abs(st.unityZ - z) > 0.15f)
            {
                ctx.Errors.Add($"Розбіжність координат станції #{idx:000} між Centerline_Proposal і WetWidths.");
                return;
            }

            if (hlHi < 0f || hrHi < 0f || hlLo < 0f || hrLo < 0f ||
                hlHi > 800.5f || hrHi > 800.5f || hlLo > 800.5f || hrLo > 800.5f)
            {
                ctx.Errors.Add($"Некоректні півширини на станції #{idx:000}: L/R High=({hlHi},{hrHi}), Low=({hlLo},{hrLo}).");
                return;
            }

            st.halfLeftHighU = hlHi;
            st.halfRightHighU = hrHi;
            st.halfLeftLowU = hlLo;
            st.halfRightLowU = hrLo;
            ctx.Stations[idx] = st;
            parsed++;
        }

        if (parsed != ExpectedStationCount)
        {
            ctx.Errors.Add($"D06B2_WetWidths.csv містить {parsed} станцій, очікується {ExpectedStationCount}.");
        }
    }

    private static Dictionary<string, (double easting, double northing)> LoadGisCoordinatesCsv(PlanContext ctx)
    {
        var result = new Dictionary<string, (double easting, double northing)>(StringComparer.Ordinal);
        string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
        string fullPath = Path.Combine(projectRoot, GisCoordinatesCsvRelPath);

        if (!File.Exists(fullPath))
        {
            ctx.Errors.Add($"Не знайдено GIS CSV '{GisCoordinatesCsvRelPath}' ({fullPath}).");
            return result;
        }

        string[] lines = File.ReadAllLines(fullPath, Encoding.UTF8);
        for (int i = 1; i < lines.Length; i++)
        {
            string raw = lines[i].Trim();
            if (string.IsNullOrEmpty(raw))
            {
                continue;
            }

            List<string> cols = ParseCsvLine(raw);
            if (cols.Count < 8)
            {
                continue;
            }

            string featureId = cols[0].Trim();
            string geomType = cols[2].Trim();
            if (!string.Equals(geomType, "Point", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (double.TryParse(cols[6], NumberStyles.Float, CultureInfo.InvariantCulture, out double easting) &&
                double.TryParse(cols[7], NumberStyles.Float, CultureInfo.InvariantCulture, out double northing))
            {
                result[featureId] = (easting, northing);
            }
        }

        for (int i = 0; i < CrossingSpecs.Length; i++)
        {
            CrossingSpec spec = CrossingSpecs[i];
            if (!result.TryGetValue(spec.GisFeatureId, out var utm))
            {
                ctx.Errors.Add($"У '{GisCoordinatesCsvRelPath}' не знайдено точку '{spec.GisFeatureId}'.");
                continue;
            }

            if (Math.Abs(utm.easting - spec.ExpectedUtmE) > UtmTolerance ||
                Math.Abs(utm.northing - spec.ExpectedUtmN) > UtmTolerance)
            {
                ctx.Errors.Add($"UTM у CSV для '{spec.GisFeatureId}' = ({utm.easting:F6}, {utm.northing:F6}) не збігається з еталоном ({spec.ExpectedUtmE:F6}, {spec.ExpectedUtmN:F6}).");
            }
        }

        return result;
    }

    private static void BuildAnchorPlans(
        Dictionary<ulong, GameObject> byGoId,
        Dictionary<string, (double easting, double northing)> gisUtm,
        PlanContext ctx)
    {
        ctx.AnchorPlans.Clear();
        for (int i = 0; i < CrossingSpecs.Length; i++)
        {
            CrossingSpec spec = CrossingSpecs[i];
            if (!byGoId.TryGetValue(spec.AnchorGoId, out GameObject go))
            {
                ctx.Errors.Add($"Не знайдено якір переправи GO:{spec.AnchorGoId} ({spec.AnchorPath}).");
                continue;
            }

            string actualPath = GetHierarchyPath(go.transform);
            if (!string.Equals(actualPath, spec.AnchorPath, StringComparison.Ordinal))
            {
                ctx.Errors.Add($"Якір GO:{spec.AnchorGoId} має шлях '{actualPath}', очікується '{spec.AnchorPath}'.");
                continue;
            }

            float sampledY = SampleTerrainWorldY(ctx.Terrain, spec.TargetUnityXZ);
            Vector3 targetPos = new Vector3(spec.TargetUnityXZ.x, sampledY, spec.TargetUnityXZ.y);
            Vector3 currentPos = go.transform.position;

            gisUtm.TryGetValue(spec.GisFeatureId, out var utm);

            var plan = new AnchorPlan
            {
                Spec = spec,
                Go = go,
                OldPos = currentPos,
                OldRot = go.transform.rotation,
                OldScale = go.transform.localScale,
                TargetPos = targetPos,
                SampledTerrainY = sampledY,
                TargetRealH = 120.0f + sampledY / 0.40f,
                AlreadyAtTarget = ApproxVec3(currentPos, targetPos, PosMatchTolerance),
                AtExpectedOld = ApproxVec3(currentPos, spec.OldAnchorPos, PosMatchTolerance),
                CsvUtmE = utm.easting,
                CsvUtmN = utm.northing
            };

            if (!plan.AlreadyAtTarget && !plan.AtExpectedOld)
            {
                ctx.Errors.Add(
                    $"Якір GO:{spec.AnchorGoId} ({spec.AnchorPath}) має несподівану позицію {FmtVec3(currentPos)} " +
                    $"(ні стара {FmtVec3(spec.OldAnchorPos)}, ні цільова {FmtVec3(targetPos)}).");
            }

            ctx.AnchorPlans.Add(plan);
        }
    }

    private static void RunInMemoryQueryCheckpoints(Dictionary<ulong, GameObject> byGoId, PlanContext ctx)
    {
        ctx.QueryChecks.Clear();
        SupiyCenterline tempCl = null;
        try
        {
            tempCl = ScriptableObject.CreateInstance<SupiyCenterline>();
            PopulateCenterlineInstance(tempCl, ctx);
            EvaluateQueryCheckpoints(tempCl, byGoId, ctx.QueryChecks, ctx.Errors);
        }
        finally
        {
            SupiyHydrologyQuery.ClearCache();
            if (tempCl != null)
            {
                Object.DestroyImmediate(tempCl);
            }
        }
    }

    private static void EvaluateQueryCheckpoints(
        SupiyCenterline centerline,
        Dictionary<ulong, GameObject> byGoId,
        List<QueryCheckResult> results,
        List<string> errors)
    {
        SupiyHydrologyQuery.SetCenterlineOverride(centerline);
        try
        {
            for (int i = 0; i < QueryCheckpoints.Length; i++)
            {
                QueryCheckpointSpec spec = QueryCheckpoints[i];
                Vector3 pos;
                if (spec.GoId != 0UL)
                {
                    if (!byGoId.TryGetValue(spec.GoId, out GameObject go))
                    {
                        errors.Add($"Контрольна точка QA GO:{spec.GoId} ('{spec.ExpectedPath}') не знайдена у сцені.");
                        continue;
                    }
                    string actualPath = GetHierarchyPath(go.transform);
                    if (!string.Equals(actualPath, spec.ExpectedPath, StringComparison.Ordinal))
                    {
                        errors.Add($"Контрольна точка QA GO:{spec.GoId} має шлях '{actualPath}', очікується '{spec.ExpectedPath}'.");
                        continue;
                    }
                    pos = go.transform.position;
                }
                else
                {
                    pos = spec.FallbackPos;
                }

                bool okHi = SupiyHydrologyQuery.TryInspectPoint(
                    pos, HydrologyMode.HistoricalHighWater,
                    out float distAxis, out int sideSign, out float hwHi, out float dwHi, out bool inHi);
                bool okLo = SupiyHydrologyQuery.TryInspectPoint(
                    pos, HydrologyMode.ModernLowWater,
                    out _, out _, out float hwLo, out float dwLo, out bool inLo);

                if (!okHi || !okLo)
                {
                    errors.Add($"SupiyHydrologyQuery.TryInspectPoint не виконався для '{spec.Label}'.");
                    continue;
                }

                bool passed;
                if (spec.IsPierCandidate)
                {
                    passed = (dwHi <= PierMaxDistToWaterU) && (dwLo <= PierMaxDistToWaterU);
                    if (!passed)
                    {
                        errors.Add(
                            $"QA причалу '{spec.Label}': DistanceToWater(H/L)=({dwHi:F1}/{dwLo:F1} u) перевищує поріг <= {PierMaxDistToWaterU:F0} u.");
                    }
                }
                else
                {
                    passed = (!inHi) && (!inLo) && (dwHi >= VillageMinDistToWaterHighU);
                    if (!passed)
                    {
                        errors.Add(
                            $"QA села '{spec.Label}': InWet(H/L)=({inHi}/{inLo}), DistanceToWater(High)={dwHi:F1} u " +
                            $"(очікується false/false та >= {VillageMinDistToWaterHighU:F0} u).");
                    }
                }

                results.Add(new QueryCheckResult
                {
                    Spec = spec,
                    WorldPos = pos,
                    DistToAxisU = distAxis,
                    SideSign = sideSign,
                    HalfWidthHighU = hwHi,
                    HalfWidthLowU = hwLo,
                    DistToWaterHighU = dwHi,
                    DistToWaterLowU = dwLo,
                    InWetHigh = inHi,
                    InWetLow = inLo,
                    Passed = passed
                });
            }
        }
        finally
        {
            SupiyHydrologyQuery.ClearCache();
        }
    }

    private static void EvaluateIdempotency(PlanContext ctx)
    {
        if (ctx.ConfigAsset == null || ctx.AnchorPlans.Count != 3)
        {
            return;
        }

        // Part 1: SupiyCenterline.asset existence
        SupiyCenterline existingCl = AssetDatabase.LoadAssetAtPath<SupiyCenterline>(CenterlineAssetPath);
        ctx.CenterlineAlreadyExists = existingCl != null;

        // Part 2: HydrologyStateConfig.asset state
        SerializedObject cfgSo = new SerializedObject(ctx.ConfigAsset);
        bool allConfigAtTarget = true;
        bool allConfigUnset = true;

        SerializedProperty crossingsProp = cfgSo.FindProperty("corridor.crossings");
        for (int i = 0; i < ctx.AnchorPlans.Count; i++)
        {
            AnchorPlan ap = ctx.AnchorPlans[i];
            SerializedProperty item = crossingsProp.GetArrayElementAtIndex(ap.Spec.ConfigIndex);
            bool eHas = item.FindPropertyRelative("lockedEasting.hasValue").boolValue;
            double eVal = item.FindPropertyRelative("lockedEasting.value").doubleValue;
            bool nHas = item.FindPropertyRelative("lockedNorthing.hasValue").boolValue;
            double nVal = item.FindPropertyRelative("lockedNorthing.value").doubleValue;

            if (eHas || nHas) allConfigUnset = false;
            if (!eHas || !nHas || Math.Abs(eVal - ap.CsvUtmE) > UtmTolerance || Math.Abs(nVal - ap.CsvUtmN) > UtmTolerance)
            {
                allConfigAtTarget = false;
            }
        }

        bool hiHas = cfgSo.FindProperty("historicalHighWater.absoluteWaterSurfaceElevationM.hasValue").boolValue;
        double hiVal = cfgSo.FindProperty("historicalHighWater.absoluteWaterSurfaceElevationM.value").doubleValue;
        bool loHas = cfgSo.FindProperty("modernLowWater.absoluteWaterSurfaceElevationM.hasValue").boolValue;
        double loVal = cfgSo.FindProperty("modernLowWater.absoluteWaterSurfaceElevationM.value").doubleValue;

        if (hiHas || loHas) allConfigUnset = false;
        if (!hiHas || !loHas ||
            Math.Abs(hiVal - ctx.TargetWaterHighM) > ElevTolerance ||
            Math.Abs(loVal - ctx.TargetWaterLowM) > ElevTolerance)
        {
            allConfigAtTarget = false;
        }

        ctx.ConfigAlreadyApplied = allConfigAtTarget;

        // Part 3: Anchors state
        int anchorsAtTarget = 0;
        int anchorsAtOld = 0;
        for (int i = 0; i < ctx.AnchorPlans.Count; i++)
        {
            if (ctx.AnchorPlans[i].AlreadyAtTarget) anchorsAtTarget++;
            if (ctx.AnchorPlans[i].AtExpectedOld) anchorsAtOld++;
        }
        ctx.AnchorsAlreadyApplied = (anchorsAtTarget == 3);

        // Full idempotency check
        if (ctx.CenterlineAlreadyExists && ctx.ConfigAlreadyApplied && ctx.AnchorsAlreadyApplied)
        {
            ctx.AlreadyApplied = true;
            return;
        }

        // Guard against partial/inconsistent pre-state
        if (ctx.CenterlineAlreadyExists)
        {
            ctx.Errors.Add($"Частковий стан: '{CenterlineAssetPath}' уже існує, але D06-B2 не застосовано повністю.");
        }

        if (!allConfigUnset)
        {
            ctx.Errors.Add($"Частковий стан: '{HydrologyConfigAssetPath}' уже містить заповнені поля переправ або рівнів води.");
        }

        if (anchorsAtTarget > 0 && anchorsAtOld > 0)
        {
            ctx.Errors.Add($"Частковий стан анкерів: {anchorsAtTarget}/3 на цільових координатах, {anchorsAtOld}/3 на старих.");
        }
    }

    // ========================================================================
    // POST-EXECUTION VERIFICATION
    // ========================================================================
    private static List<string> RunPostExecutionChecks(PlanContext ctx, float[] terrainSpotBefore)
    {
        var errs = new List<string>();

        // 1. Verify SupiyCenterline.asset (including per-station wet half-widths)
        SupiyCenterline cl = AssetDatabase.LoadAssetAtPath<SupiyCenterline>(CenterlineAssetPath);
        if (cl == null)
        {
            errs.Add($"Не вдалося завантажити створений '{CenterlineAssetPath}'.");
        }
        else
        {
            if (MonoScript.FromScriptableObject(cl) == null)
            {
                errs.Add($"MonoScript == null на створеному '{CenterlineAssetPath}'.");
            }
            if (cl.StationCount != ExpectedStationCount)
            {
                errs.Add($"SupiyCenterline.StationCount = {cl.StationCount}, очікується {ExpectedStationCount}.");
            }
            else
            {
                int[] checkIndices = { 0, 21, 59, 72, 96, 110 };
                for (int k = 0; k < checkIndices.Length; k++)
                {
                    int idx = checkIndices[k];
                    SupiyCenterlineStation got = cl.GetStation(idx);
                    SupiyCenterlineStation exp = ctx.Stations[idx];
                    if (Mathf.Abs(got.unityX - exp.unityX) > 0.001f ||
                        Mathf.Abs(got.unityZ - exp.unityZ) > 0.001f ||
                        Mathf.Abs(got.yWaterHigh - exp.yWaterHigh) > 0.001f ||
                        Mathf.Abs(got.yWaterLow - exp.yWaterLow) > 0.001f ||
                        Mathf.Abs(got.halfLeftHighU - exp.halfLeftHighU) > 0.01f ||
                        Mathf.Abs(got.halfRightHighU - exp.halfRightHighU) > 0.01f ||
                        Mathf.Abs(got.halfLeftLowU - exp.halfLeftLowU) > 0.01f ||
                        Mathf.Abs(got.halfRightLowU - exp.halfRightLowU) > 0.01f ||
                        !string.Equals(got.reach, exp.reach, StringComparison.Ordinal))
                    {
                        errs.Add($"Невідповідність станції #{idx:000} (координати/вода/півширини) у SupiyCenterline.asset.");
                    }
                }

                // Runtime query smoke test on the created asset (water levels + 6 checkpoints)
                var byGoId = BuildSceneGoIdMap(ctx.ActiveScene, errs);
                var postChecks = new List<QueryCheckResult>(6);
                EvaluateQueryCheckpoints(cl, byGoId, postChecks, errs);

                try
                {
                    SupiyHydrologyQuery.SetCenterlineOverride(cl);
                    Vector3 usivkaPt = new Vector3(1189.7f, 0f, -60.6f);
                    float yHi = SupiyHydrologyQuery.WaterLevelAt(usivkaPt, HydrologyMode.HistoricalHighWater);
                    float yLo = SupiyHydrologyQuery.WaterLevelAt(usivkaPt, HydrologyMode.ModernLowWater);
                    if (Mathf.Abs(yHi - 1.166f) > 0.0025f || Mathf.Abs(yLo - 0.886f) > 0.0025f)
                    {
                        errs.Add($"SupiyHydrologyQuery.WaterLevelAt(#059) повернув ({yHi:F3}, {yLo:F3}), очікується (1.166, 0.886).");
                    }
                }
                finally
                {
                    SupiyHydrologyQuery.ClearCache();
                }
            }
        }

        // 2. Verify HydrologyStateConfig.asset
        SerializedObject cfgSo = new SerializedObject(ctx.ConfigAsset);
        cfgSo.Update();
        SerializedProperty crossingsProp = cfgSo.FindProperty("corridor.crossings");
        for (int i = 0; i < ctx.AnchorPlans.Count; i++)
        {
            AnchorPlan ap = ctx.AnchorPlans[i];
            SerializedProperty item = crossingsProp.GetArrayElementAtIndex(ap.Spec.ConfigIndex);
            CheckNullableDouble(item.FindPropertyRelative("lockedEasting"), ap.CsvUtmE, UtmTolerance, $"crossings[{i}].lockedEasting", errs);
            CheckNullableDouble(item.FindPropertyRelative("lockedNorthing"), ap.CsvUtmN, UtmTolerance, $"crossings[{i}].lockedNorthing", errs);
        }

        CheckNullableDouble(cfgSo.FindProperty("historicalHighWater.absoluteWaterSurfaceElevationM"), ctx.TargetWaterHighM, ElevTolerance, "historicalHighWater.absoluteWaterSurfaceElevationM", errs);
        CheckNullableDouble(cfgSo.FindProperty("modernLowWater.absoluteWaterSurfaceElevationM"), ctx.TargetWaterLowM, ElevTolerance, "modernLowWater.absoluteWaterSurfaceElevationM", errs);

        AssertUnset(cfgSo, "historicalHighWater.hydraulicGeometry.mainChannelDepthFromSurfaceM", errs);
        AssertUnset(cfgSo, "historicalHighWater.hydraulicGeometry.mainChannelWidthM", errs);
        AssertUnset(cfgSo, "modernLowWater.hydraulicGeometry.mainChannelDepthFromSurfaceM", errs);
        AssertUnset(cfgSo, "modernLowWater.hydraulicGeometry.mainChannelWidthM", errs);

        if (!ctx.ConfigAsset.ValidateConfiguration(out string cfgValErr))
        {
            errs.Add($"HydrologyStateConfig.ValidateConfiguration() failed: {cfgValErr}");
        }

        // 3. Verify 3 anchors
        for (int i = 0; i < ctx.AnchorPlans.Count; i++)
        {
            AnchorPlan ap = ctx.AnchorPlans[i];
            if (!ApproxVec3(ap.Go.transform.position, ap.TargetPos, PostPosTolerance))
            {
                errs.Add($"Якір GO:{ap.Spec.AnchorGoId} після переносу = {FmtVec3(ap.Go.transform.position)}, очікується {FmtVec3(ap.TargetPos)}.");
            }
            if (Quaternion.Angle(ap.Go.transform.rotation, ap.OldRot) > 0.001f)
            {
                errs.Add($"Rotation якоря GO:{ap.Spec.AnchorGoId} змінився.");
            }
            if (!ApproxVec3(ap.Go.transform.localScale, ap.OldScale, PostPosTolerance))
            {
                errs.Add($"Scale якоря GO:{ap.Spec.AnchorGoId} змінився.");
            }
        }

        // 4. Verify Terrain_Final_4097 untouched
        if (ctx.Terrain.terrainData != ctx.TerrainDataBefore ||
            !ApproxVec3(ctx.Terrain.transform.position, ExpectedTerrainPos, PostPosTolerance) ||
            ctx.Terrain.terrainData.heightmapResolution != ExpectedTerrainHeightmapRes)
        {
            errs.Add("Виявлено несанкціоновану зміну Ground/Terrain або Terrain_Final_4097.asset!");
        }
        else
        {
            for (int i = 0; i < ctx.AnchorPlans.Count; i++)
            {
                float nowY = SampleTerrainWorldY(ctx.Terrain, ctx.AnchorPlans[i].Spec.TargetUnityXZ);
                if (Mathf.Abs(nowY - terrainSpotBefore[i]) > 1e-5f)
                {
                    errs.Add($"Висота Terrain у точці дамби {i + 1} змінилася ({terrainSpotBefore[i]:F5} -> {nowY:F5})!");
                }
            }
        }

        return errs;
    }

    // ========================================================================
    // CSV LOGGING & CONSOLE REPORT
    // ========================================================================
    private static string WriteCsvLog(string modeTag, PlanContext ctx, bool executed)
    {
        try
        {
            Directory.CreateDirectory(ExternalLogDir);
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            string filePath = Path.Combine(ExternalLogDir, $"{LogFilePrefix}{modeTag}_{stamp}.csv");

            var sb = new StringBuilder();
            sb.AppendLine("ItemType,TargetId,PathOrField,OldValue,NewValue,ExtraInfo,Executed");

            sb.AppendLine(CsvRow(
                "CenterlineAsset",
                "SupiyCenterline",
                CenterlineAssetPath,
                ctx.CenterlineAlreadyExists ? "EXISTS" : "ABSENT",
                $"111 stations + per-station Left/Right WetWidths (High={ctx.TargetWaterHighM:F2}m Low={ctx.TargetWaterLowM:F2}m)",
                $"CL_SHA256={ctx.CenterlineCsvSha256}; WW_SHA256={ctx.WetWidthsCsvSha256}",
                executed ? "YES" : "DRY_RUN"));

            sb.AppendLine(CsvRow(
                "ConfigWaterLevel",
                "HistoricalHighWater",
                "historicalHighWater.absoluteWaterSurfaceElevationM",
                "unset(hasValue=0)",
                ctx.TargetWaterHighM.ToString("F2", CultureInfo.InvariantCulture),
                "Station #059 (s=5900u); mainChannelDepth/Width=unset",
                executed ? "YES" : "DRY_RUN"));

            sb.AppendLine(CsvRow(
                "ConfigWaterLevel",
                "ModernLowWater",
                "modernLowWater.absoluteWaterSurfaceElevationM",
                "unset(hasValue=0)",
                ctx.TargetWaterLowM.ToString("F2", CultureInfo.InvariantCulture),
                "Station #059 (s=5900u); mainChannelDepth/Width=unset",
                executed ? "YES" : "DRY_RUN"));

            for (int i = 0; i < ctx.AnchorPlans.Count; i++)
            {
                AnchorPlan ap = ctx.AnchorPlans[i];
                sb.AppendLine(CsvRow(
                    "ConfigCrossingUTM",
                    ap.Spec.CrossingId,
                    $"corridor.crossings[{ap.Spec.ConfigIndex}].lockedEasting/Northing",
                    "unset(hasValue=0)",
                    $"E={ap.CsvUtmE.ToString("F6", CultureInfo.InvariantCulture)}; N={ap.CsvUtmN.ToString("F6", CultureInfo.InvariantCulture)}",
                    $"GIS={ap.Spec.GisFeatureId}; Road={ap.Spec.RoadCode}",
                    executed ? "YES" : "DRY_RUN"));

                sb.AppendLine(CsvRow(
                    "AnchorTransform",
                    $"GO:{ap.Spec.AnchorGoId}",
                    ap.Spec.AnchorPath,
                    FmtVec3(ap.OldPos),
                    FmtVec3(ap.TargetPos),
                    $"H_real={ap.TargetRealH.ToString("F2", CultureInfo.InvariantCulture)}m; Rot/Scale unchanged",
                    executed ? "YES" : "DRY_RUN"));
            }

            for (int i = 0; i < ctx.QueryChecks.Count; i++)
            {
                QueryCheckResult q = ctx.QueryChecks[i];
                sb.AppendLine(CsvRow(
                    "QueryCheckpointQA",
                    q.Spec.GoId != 0UL ? $"GO:{q.Spec.GoId}" : "REF_PIER",
                    q.Spec.Label,
                    $"distAxis={q.DistToAxisU.ToString("F1", CultureInfo.InvariantCulture)}u; side={SideLabel(q.SideSign)}",
                    $"hw(H/L)={q.HalfWidthHighU.ToString("F1", CultureInfo.InvariantCulture)}/{q.HalfWidthLowU.ToString("F1", CultureInfo.InvariantCulture)}u; DistWater(H/L)={q.DistToWaterHighU.ToString("F1", CultureInfo.InvariantCulture)}/{q.DistToWaterLowU.ToString("F1", CultureInfo.InvariantCulture)}u",
                    $"InWet(H/L)={q.InWetHigh}/{q.InWetLow}; QA={(q.Passed ? "PASS" : "FAIL")}",
                    executed ? "YES" : "DRY_RUN"));
            }

            File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            return filePath;
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"{LogPrefix} Не вдалося записати CSV-лог у '{ExternalLogDir}': {ex.Message}");
            return "(не записано)";
        }
    }

    private static void LogReport(string header, PlanContext ctx, string csvPath, bool executed)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== {LogPrefix} {header} ===");
        sb.AppendLine($"Сцена: {ctx.ActiveScene.path} | Terrain: {ExpectedTerrainAssetPath} (не змінювався)");
        sb.AppendLine($"1) SupiyCenterline.asset: {CenterlineAssetPath} ({ctx.Stations.Count} станцій)");
        sb.AppendLine($"   • Centerline CSV SHA256: {ctx.CenterlineCsvSha256}");
        sb.AppendLine($"   • WetWidths  CSV SHA256: {ctx.WetWidthsCsvSha256}");
        sb.AppendLine($"   • Номінальна ширина русла (окреме поле): {NominalChannelWidthHighM:F0} м (14.0 u) High / {NominalChannelWidthLowM:F0} м (8.8 u) Low");
        sb.AppendLine($"2) HydrologyStateConfig.asset: High={ctx.TargetWaterHighM:F2} м, Low={ctx.TargetWaterLowM:F2} м; mainChannelDepth/Width=hasValue:0");
        sb.AppendLine("3) Анкери переправ Supiy_Relief_Modifier:");
        for (int i = 0; i < ctx.AnchorPlans.Count; i++)
        {
            AnchorPlan ap = ctx.AnchorPlans[i];
            sb.AppendLine(
                $"   • [{ap.Spec.RoadCode}] GO:{ap.Spec.AnchorGoId} {ap.Spec.AnchorPath} | " +
                $"{FmtVec3(ap.OldPos)} -> {FmtVec3(ap.TargetPos)} (H={ap.TargetRealH:F2} м) | " +
                $"UTM=({ap.CsvUtmE:F3}, {ap.CsvUtmN:F3})");
        }
        sb.AppendLine("4) Перевірка SupiyHydrologyQuery (6 контрольних точок):");
        for (int i = 0; i < ctx.QueryChecks.Count; i++)
        {
            QueryCheckResult q = ctx.QueryChecks[i];
            sb.AppendLine(
                $"   • {q.Spec.Label,-30} | distAxis={q.DistToAxisU,5:F1} u | side={SideLabel(q.SideSign),-6} | " +
                $"halfW(H/L)={q.HalfWidthHighU,4:F1}/{q.HalfWidthLowU,4:F1} u | " +
                $"DistToWater(H/L)={q.DistToWaterHighU,5:F1}/{q.DistToWaterLowU,5:F1} u | " +
                $"InWet(H/L)={q.InWetHigh}/{q.InWetLow} | {(q.Passed ? "PASS" : "FAIL")}");
        }
        sb.AppendLine($"CSV-лог: {csvPath}");
        if (executed)
        {
            sb.AppendLine("УВАГА: SaveScene / SaveAssets навмисно НЕ викликалися. Перевір інспектор і збережи сцену та асети вручну (Ctrl+S).");
        }
        Debug.Log(sb.ToString());
    }

    private static void LogFailure(string header, PlanContext ctx)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== {LogPrefix} {header} ===");
        if (ctx.AlreadyApplied)
        {
            sb.AppendLine("  • Усі 3 частини D06-B2 уже застосовані (SupiyCenterline.asset, HydrologyStateConfig.asset, 3 анкери на цільових позиціях).");
        }
        for (int i = 0; i < ctx.Errors.Count; i++)
        {
            sb.AppendLine($"  [ERROR] {ctx.Errors[i]}");
        }
        for (int i = 0; i < ctx.Warnings.Count; i++)
        {
            sb.AppendLine($"  [WARN]  {ctx.Warnings[i]}");
        }
        if (ctx.AlreadyApplied && ctx.Errors.Count == 0)
        {
            Debug.LogWarning(sb.ToString());
        }
        else
        {
            Debug.LogError(sb.ToString());
        }
    }

    // ========================================================================
    // LOW-LEVEL HELPERS
    // ========================================================================
    private static string SideLabel(int sideSign)
    {
        return sideSign > 0 ? "LEFT" : (sideSign < 0 ? "RIGHT" : "CENTER");
    }

    private static Dictionary<ulong, GameObject> BuildSceneGoIdMap(Scene scene, List<string> errors)
    {
        var map = new Dictionary<ulong, GameObject>();
        GameObject[] roots = scene.GetRootGameObjects();
        var stack = new Stack<Transform>(256);
        for (int r = 0; r < roots.Length; r++)
        {
            stack.Push(roots[r].transform);
        }

        while (stack.Count > 0)
        {
            Transform t = stack.Pop();
            GameObject go = t.gameObject;
            ulong id = GlobalObjectId.GetGlobalObjectIdSlow(go).targetObjectId;
            if (id != 0UL && !map.ContainsKey(id))
            {
                map[id] = go;
            }
            for (int c = 0; c < t.childCount; c++)
            {
                stack.Push(t.GetChild(c));
            }
        }

        if (map.Count == 0)
        {
            errors.Add("Сцена порожня або не вдалося побудувати карту GO ID.");
        }
        return map;
    }

    private static float SampleTerrainWorldY(Terrain terrain, Vector2 xz)
    {
        return terrain.SampleHeight(new Vector3(xz.x, 0f, xz.y)) + terrain.transform.position.y;
    }

    private static void SetNullableDouble(SerializedProperty prop, double val)
    {
        if (prop == null)
        {
            throw new InvalidOperationException("SerializedProperty для NullableDoubleSpec == null.");
        }
        prop.FindPropertyRelative("hasValue").boolValue = true;
        prop.FindPropertyRelative("value").doubleValue = val;
    }

    private static void CheckNullableDouble(
        SerializedProperty prop,
        double expected,
        double tol,
        string label,
        List<string> errs)
    {
        if (prop == null)
        {
            errs.Add($"Відсутня властивість '{label}'.");
            return;
        }
        bool hasVal = prop.FindPropertyRelative("hasValue").boolValue;
        double val = prop.FindPropertyRelative("value").doubleValue;
        if (!hasVal || Math.Abs(val - expected) > tol)
        {
            errs.Add($"'{label}': hasValue={hasVal}, value={val:F6} (очікується true, {expected:F6}).");
        }
    }

    private static void AssertUnset(SerializedObject so, string propPath, List<string> errs)
    {
        SerializedProperty prop = so.FindProperty(propPath);
        if (prop == null)
        {
            errs.Add($"Не знайдено властивість '{propPath}' у HydrologyStateConfig.");
            return;
        }
        if (prop.FindPropertyRelative("hasValue").boolValue)
        {
            errs.Add($"Порушення D06-B2: '{propPath}.hasValue' має залишатися false (unset), фактично true.");
        }
    }

    private static bool IsAssetFolderEmpty(string assetFolderPath)
    {
        if (!AssetDatabase.IsValidFolder(assetFolderPath))
        {
            return false;
        }
        string[] guids = AssetDatabase.FindAssets(string.Empty, new[] { assetFolderPath });
        return guids == null || guids.Length == 0;
    }

    private static string GetHierarchyPath(Transform t)
    {
        var parts = new List<string>(8);
        while (t != null)
        {
            parts.Add(t.name);
            t = t.parent;
        }
        parts.Reverse();
        return string.Join("/", parts);
    }

    private static bool ApproxVec3(Vector3 a, Vector3 b, float tol)
    {
        return Mathf.Abs(a.x - b.x) <= tol &&
               Mathf.Abs(a.y - b.y) <= tol &&
               Mathf.Abs(a.z - b.z) <= tol;
    }

    private static string FmtVec3(Vector3 v)
    {
        return string.Format(CultureInfo.InvariantCulture, "({0:F3}, {1:F3}, {2:F3})", v.x, v.y, v.z);
    }

    private static string ComputeFileSha256(string path)
    {
        using (var sha = SHA256.Create())
        using (var fs = File.OpenRead(path))
        {
            byte[] hash = sha.ComputeHash(fs);
            var sb = new StringBuilder(hash.Length * 2);
            for (int i = 0; i < hash.Length; i++)
            {
                sb.Append(hash[i].ToString("X2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }
    }

    private static List<string> ParseCsvLine(string line)
    {
        var fields = new List<string>(16);
        var current = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    current.Append(c);
                }
            }
            else
            {
                if (c == '"')
                {
                    inQuotes = true;
                }
                else if (c == ',')
                {
                    fields.Add(current.ToString());
                    current.Length = 0;
                }
                else
                {
                    current.Append(c);
                }
            }
        }

        fields.Add(current.ToString());
        return fields;
    }

    private static string CsvRow(params string[] cols)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < cols.Length; i++)
        {
            if (i > 0) sb.Append(',');
            string v = cols[i] ?? string.Empty;
            if (v.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0)
            {
                sb.Append('"').Append(v.Replace("\"", "\"\"")).Append('"');
            }
            else
            {
                sb.Append(v);
            }
        }
        return sb.ToString();
    }
}
