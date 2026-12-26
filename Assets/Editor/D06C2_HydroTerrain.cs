// ============================================================================
// D06C2_HydroTerrain.cs — Non-Destructive Hydro Terrain Copy & Sparse Carve
// Unity 6.6 (6000.6.12f1) | Editor-only tool (Stage D06-C2)
// ============================================================================
// SCOPE:
//   1. Non-destructively clone master TerrainData:
//        Assets/Generated/Terrain_Final_4097.asset
//      -> Assets/Generated/Terrain_Final_4097_Hydro.asset
//      via AssetDatabase.CopyAsset (preserving all 4 TerrainLayers, 5 Detail
//      Prototypes, and 2048x2048 Alphamap).
//   2. Apply ONLY the 14,415 pre-computed sparse heightmap cells from
//        E:\Usivka3D\D06_C2\D06_C2_CarveDelta.csv
//      to Terrain_Final_4097_Hydro.asset via GetHeights/SetHeights inside the
//      exact bounding box ix=[2338..3090], iz=[1451..2679].
//      Master Terrain_Final_4097.asset is NEVER modified (SHA-256 verified
//      before and after).
//   3. Rebind Ground/Terrain (GO:1742740867) Terrain.terrainData and
//      TerrainCollider.terrainData to Terrain_Final_4097_Hydro.asset (position
//      and size unchanged).
//   4. Verify all 1,279 relocated objects (SampleHeight delta <= 0.002 u and
//      Transform unchanged) and all 3 crossing anchors (GO:40116435, 111645882,
//      1004072037) unchanged.
//
// EXPLICIT EXCLUSIONS (deferred to D06-C3 / D06-D):
//   - NO water mesh, NO shader/material edits, NO NavMeshModifier, NO Bake.
//   - NO SaveScene, NO SaveOpenScenes, NO SaveAssets, NO WorldBuilder.
//
// SAFETY GUARANTEES:
//   - Default mode is Dry Run (strictly read-only; writes CSV log outside repo).
//   - EXECUTE requires EditorUtility.DisplayDialog confirmation, uses ONE Undo
//     group with full rollback (rebind Terrain+Collider to master,
//     Undo.RevertAllDownToGroup, AssetDatabase.DeleteAsset(hydroCopy)) on any
//     exception or post-check failure.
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
using Object = UnityEngine.Object;

public static class D06C2_HydroTerrain
{
    private const string LogPrefix = "[D06C2_HydroTerrain]";

    private const string MenuDryRun = "Usivka3D/D06-C2/1 Dry Run";
    private const string MenuExecute = "Usivka3D/D06-C2/2 EXECUTE";

    // Verified scene & asset paths
    private const string ExpectedScenePath = "Assets/Scenes/Usivka3D.unity";
    private const string MasterTerrainAssetPath = "Assets/Generated/Terrain_Final_4097.asset";
    private const string MasterTerrainAssetGuid = "7ca44a898daae4c46a5f3bdb41f42702";
    private const string ExpectedMasterTerrainSha256 = "EF02D8F68FD9BD23F8AD26AE2C9BC8E770F198680DA2F89444FDF044860CFB0C";

    private const string HydroTerrainAssetPath = "Assets/Generated/Terrain_Final_4097_Hydro.asset";

    // Verified external CSV inputs
    private const string CarveDeltaCsvPath = @"E:\Usivka3D\D06_C2\D06_C2_CarveDelta.csv";
    private const string ExpectedCarveDeltaCsvSha256 = "603EF161605092DC8B25E93704B211E925E30B4EB73F3E2A6B5CE61512D5FD25";

    private const string ObjectInventoryCsvPath = @"E:\Usivka3D\D06_C1_Object_Margins_PostCarve.csv";
    private const string ExpectedObjectInventoryCsvSha256 = "35C0585B52DCC7FCC9B11FB7D24E0AB9CFE94A400B1E5161B185508F89DA5366";

    private const string ExternalLogDir = @"E:\Usivka3D\D05A_Logs";
    private const string LogFilePrefix = "D06C2_";

    // Terrain invariants
    private const ulong ExpectedTerrainGoId = 1742740867UL;
    private const string ExpectedTerrainPath = "Ground/Terrain";
    private static readonly Vector3 ExpectedTerrainPos = new Vector3(-4100.0f, -12.0f, -4100.0f);
    private static readonly Vector3 ExpectedTerrainSize = new Vector3(8200.0f, 32.0f, 8200.0f);
    private const int ExpectedHeightmapRes = 4097;
    private const int ExpectedAlphamapRes = 2048;
    private const int ExpectedTerrainLayerCount = 4;
    private const int ExpectedDetailPrototypeCount = 5;

    // Sparse delta invariants (from D06-C1 NumPy export)
    private const int ExpectedDeltaCellCount = 14415;
    private const int ExpectedIxMin = 2338;
    private const int ExpectedIxMax = 3090;
    private const int ExpectedIzMin = 1451;
    private const int ExpectedIzMax = 2679;
    private const int ExpectedObjectCount = 1279;

    // Heightmap quantization & tolerances
    // Unity stores TerrainData heights as int16 in [0..32766] -> 1 LSB = 1 / 32766 ~= 3.0519e-5
    private const float OneLsbNorm = 1.0f / 32766.0f;
    private const float LsbMatchTolerance = OneLsbNorm + 1e-6f;
    private const float HalfLsbNorm = 0.5f * OneLsbNorm;
    private const double CellRealMeters = (8200.0 / 4096.0) * 2.5; // 5.0048828125 m
    private const double CellAreaRealM2 = CellRealMeters * CellRealMeters;
    private const float SampleHeightToleranceU = 0.002f;
    private const float PosToleranceU = 0.001f;
    private const float TerrainVecTolerance = 0.01f;

    // 3 GIS crossing anchors (verified in D06-B2)
    private readonly struct AnchorRef
    {
        public readonly ulong GoId;
        public readonly string Path;
        public readonly string Label;

        public AnchorRef(ulong goId, string path, string label)
        {
            GoId = goId;
            Path = path;
            Label = label;
        }
    }

    private static readonly AnchorRef[] CrossingAnchors =
    {
        new AnchorRef(40116435UL,   "Supiy_Relief_Modifier/Anchor_T1024_Usivka_Zghurivka",       "Dam1_T1024"),
        new AnchorRef(111645882UL,  "Supiy_Relief_Modifier/Anchor_O101004_Cherevky_Zghurivka",   "Dam2_O101004"),
        new AnchorRef(1004072037UL, "Supiy_Relief_Modifier/Anchor_H07_NovyiBykiv_StaryiBykiv",   "Dam3_H07"),
    };

    private readonly struct DeltaCell
    {
        public readonly int Ix;
        public readonly int Iz;
        public readonly float HBeforeNorm;
        public readonly float HAfterNorm;
        public readonly float DeltaM;

        public DeltaCell(int ix, int iz, float hBeforeNorm, float hAfterNorm, float deltaM)
        {
            Ix = ix;
            Iz = iz;
            HBeforeNorm = hBeforeNorm;
            HAfterNorm = hAfterNorm;
            DeltaM = deltaM;
        }
    }

    private readonly struct ObjectSnapshot
    {
        public readonly ulong GoId;
        public readonly string Group;
        public readonly string Path;
        public readonly GameObject Go;
        public readonly Vector3 PositionBefore;
        public readonly float SampledYBefore;

        public ObjectSnapshot(ulong goId, string group, string path, GameObject go, Vector3 posBefore, float sampledYBefore)
        {
            GoId = goId;
            Group = group;
            Path = path;
            Go = go;
            PositionBefore = posBefore;
            SampledYBefore = sampledYBefore;
        }
    }

    private readonly struct AnchorSnapshot
    {
        public readonly AnchorRef Spec;
        public readonly GameObject Go;
        public readonly Vector3 PositionBefore;
        public readonly float SampledYBefore;

        public AnchorSnapshot(AnchorRef spec, GameObject go, Vector3 posBefore, float sampledYBefore)
        {
            Spec = spec;
            Go = go;
            PositionBefore = posBefore;
            SampledYBefore = sampledYBefore;
        }
    }

    private sealed class PlanContext
    {
        public Scene ActiveScene;
        public Terrain Terrain;
        public TerrainCollider TerrainCollider;
        public TerrainData MasterData;
        public string MasterDiskPath;
        public string MasterSha256Before;
        public string DeltaCsvSha256;
        public string ObjectCsvSha256;

        public readonly List<DeltaCell> Cells = new List<DeltaCell>(ExpectedDeltaCellCount);
        public int IxMin = int.MaxValue;
        public int IxMax = int.MinValue;
        public int IzMin = int.MaxValue;
        public int IzMax = int.MinValue;
        public int BboxW;
        public int BboxH;

        public double MinDeltaM;
        public double MaxDeltaM;
        public double MeanDeltaM;
        public double SumDeltaM;
        public double VolumeM3;
        public float MaxBeforeMismatchNorm;

        public readonly List<AnchorSnapshot> Anchors = new List<AnchorSnapshot>(3);
        public readonly List<ObjectSnapshot> Objects = new List<ObjectSnapshot>(ExpectedObjectCount);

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
                ? "DRY RUN ЗУПИНЕНО (ІДЕМПОТЕНТНІСТЬ — СЦЕНА ВЖЕ ПІДКЛЮЧЕНА ДО Terrain_Final_4097_Hydro)"
                : "DRY RUN ЗУПИНЕНО (ПОМИЛКИ ПЕРЕДПЕРЕВІРКИ)";
            LogFailure(header, ctx);
            return;
        }

        string csvPath = WriteCsvLog("DryRun", ctx, executed: false, postSummary: "DRY_RUN_ONLY");
        LogReport("DRY RUN PASS (ЗМІН У СЦЕНІ ТА TERRAIN НЕ ВИКОНУВАЛОСЬ)", ctx, csvPath, executed: false);
    }

    // ========================================================================
    // MENU 2: EXECUTE (CONFIRMED, NON-DESTRUCTIVE COPY + ROLLBACK, NO SAVE)
    // ========================================================================
    [MenuItem(MenuExecute, false, 2)]
    public static void RunExecute()
    {
        PlanContext ctx = BuildAndValidatePlan();
        if (!ctx.Passed)
        {
            string header = ctx.AlreadyApplied
                ? "EXECUTE ЗУПИНЕНО (ІДЕМПОТЕНТНІСТЬ — СЦЕНА ВЖЕ ПІДКЛЮЧЕНА ДО Terrain_Final_4097_Hydro)"
                : "EXECUTE ЗУПИНЕНО (ПОМИЛКИ ПЕРЕДПЕРЕВІРКИ)";
            LogFailure(header, ctx);
            return;
        }

        string confirmMsg =
            "Виконати D06-C2 (створення копії Terrain і врізання русла Супою)?\n\n" +
            $"1) Клонувати майстер:\n   {MasterTerrainAssetPath}\n   -> {HydroTerrainAssetPath}\n" +
            $"2) Застосувати дельту ЛИШЕ на копії ({ctx.Cells.Count:N0} клітинок у bbox ix=[{ctx.IxMin}..{ctx.IxMax}], iz=[{ctx.IzMin}..{ctx.IzMax}]):\n" +
            $"   - мін./макс. Δh: {ctx.MinDeltaM:F3} м .. {ctx.MaxDeltaM:F5} м\n" +
            $"   - сумарний об'єм виїмки: {ctx.VolumeM3:N1} м³\n" +
            $"3) Переприв'язати Terrain і TerrainCollider на {ExpectedTerrainPath} до копії.\n" +
            $"4) Постперевірка: SHA-256 майстра незмінний, рівно {ctx.Cells.Count:N0} клітинок змінено,\n" +
            $"   SampleHeight і Transform для {ctx.Objects.Count:N0} об'єктів + 3 анкерів без змін.\n\n" +
            "Майстер Terrain_Final_4097.asset НЕ модифікується.\n" +
            "SaveScene, SaveAssets, Bake NavMesh, вода та шейдери НЕ виконуються.";

        if (!EditorUtility.DisplayDialog("D06-C2 EXECUTE — Підтвердження", confirmMsg, "Виконати EXECUTE", "Скасувати"))
        {
            Debug.Log($"{LogPrefix} EXECUTE скасовано користувачем.");
            return;
        }

        // Cache master heights in bbox BEFORE any operation for exact diff post-check
        float[,] masterBboxHeights = ctx.MasterData.GetHeights(ctx.IxMin, ctx.IzMin, ctx.BboxW, ctx.BboxH);

        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName("D06-C2 Hydro Terrain Copy & Carve");
        int undoGroup = Undo.GetCurrentGroup();

        bool createdHydroAsset = false;
        bool ok = false;
        TerrainData hydroData = null;

        try
        {
            // Step 1: Non-destructive copy of master TerrainData
            if (!AssetDatabase.CopyAsset(MasterTerrainAssetPath, HydroTerrainAssetPath))
            {
                throw new InvalidOperationException($"AssetDatabase.CopyAsset не зміг створити '{HydroTerrainAssetPath}'.");
            }
            createdHydroAsset = true;

            hydroData = AssetDatabase.LoadAssetAtPath<TerrainData>(HydroTerrainAssetPath);
            if (hydroData == null)
            {
                throw new InvalidOperationException($"Не вдалося завантажити копію '{HydroTerrainAssetPath}' після CopyAsset.");
            }

            string hydroGuid = AssetDatabase.AssetPathToGUID(HydroTerrainAssetPath);
            if (hydroData == ctx.MasterData ||
                string.Equals(hydroGuid, MasterTerrainAssetGuid, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Критична помилка ізоляції: копія збігається з майстром Terrain_Final_4097.asset!");
            }

            // Step 2: Apply sparse 14,415-cell delta ONLY to hydroData inside bbox
            float[,] patch = hydroData.GetHeights(ctx.IxMin, ctx.IzMin, ctx.BboxW, ctx.BboxH);
            for (int i = 0; i < ctx.Cells.Count; i++)
            {
                DeltaCell c = ctx.Cells[i];
                patch[c.Iz - ctx.IzMin, c.Ix - ctx.IxMin] = c.HAfterNorm;
            }
            hydroData.SetHeights(ctx.IxMin, ctx.IzMin, patch);
            EditorUtility.SetDirty(hydroData);

            // Step 3: Rebind Terrain & TerrainCollider in scene to hydroData
            Undo.RecordObject(ctx.Terrain, "D06-C2 Rebind Terrain.terrainData");
            Undo.RecordObject(ctx.TerrainCollider, "D06-C2 Rebind TerrainCollider.terrainData");
            ctx.Terrain.terrainData = hydroData;
            ctx.TerrainCollider.terrainData = hydroData;
            ctx.Terrain.Flush();

            // Step 4: Full Post-Execution Verification BEFORE committing Undo group
            List<string> postErrors = RunPostExecutionChecks(ctx, hydroData, masterBboxHeights, out string postSummary);
            if (postErrors.Count > 0)
            {
                RollbackExecute(ctx, undoGroup, createdHydroAsset);
                string rbCsv = WriteCsvLog("Rollback", ctx, executed: false, postSummary: $"POST_CHECK_FAILED({postErrors.Count})");
                var sb = new StringBuilder();
                sb.AppendLine($"{LogPrefix} EXECUTE ВІДКОТЕНО (ПРОВАЛ ПОСТПЕРЕВІРКИ, {postErrors.Count} помилок):");
                for (int i = 0; i < postErrors.Count; i++)
                {
                    sb.AppendLine($"  [POST-ERR] {postErrors[i]}");
                }
                sb.AppendLine($"Rollback CSV-лог: {rbCsv}");
                Debug.LogError(sb.ToString());
                return;
            }

            ok = true;
            string csvPath = WriteCsvLog("Execute", ctx, executed: true, postSummary: postSummary);
            LogReport(
                "EXECUTE PASS (СЦЕНУ І КОПІЮ НЕ ЗБЕРЕЖЕНО АВТОМАТИЧНО — ПЕРЕВІР ВІЗУАЛЬНО І ЗБЕРЕЖИ ВРУЧНУ)",
                ctx,
                csvPath,
                executed: true);
        }
        catch (Exception ex)
        {
            RollbackExecute(ctx, undoGroup, createdHydroAsset);
            string rbCsv = WriteCsvLog("Rollback", ctx, executed: false, postSummary: $"EXCEPTION:{ex.GetType().Name}");
            Debug.LogError($"{LogPrefix} EXECUTE ПЕРЕРВАНО ВИНЯТКОМ, УСІ ЗМІНИ ВІДКОТЕНО (лог: {rbCsv}): {ex}");
            return;
        }
        finally
        {
            if (ok)
            {
                Undo.CollapseUndoOperations(undoGroup);
            }
        }
    }

    private static void RollbackExecute(PlanContext ctx, int undoGroup, bool createdHydroAsset)
    {
        try
        {
            if (ctx.Terrain != null && ctx.MasterData != null)
            {
                ctx.Terrain.terrainData = ctx.MasterData;
                ctx.Terrain.Flush();
            }
            if (ctx.TerrainCollider != null && ctx.MasterData != null)
            {
                ctx.TerrainCollider.terrainData = ctx.MasterData;
            }
        }
        catch (Exception rebindEx)
        {
            Debug.LogError($"{LogPrefix} Помилка при переприв'язці до майстра під час відкату: {rebindEx}");
        }

        Undo.RevertAllDownToGroup(undoGroup);

        if (createdHydroAsset && AssetDatabase.LoadMainAssetAtPath(HydroTerrainAssetPath) != null)
        {
            AssetDatabase.DeleteAsset(HydroTerrainAssetPath);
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

        // 3. Build scene GO ID map
        Dictionary<ulong, GameObject> byGoId = BuildSceneGoIdMap(ctx.ActiveScene, ctx.Errors);
        if (ctx.Errors.Count > 0)
        {
            return ctx;
        }

        // 4. Verify master Terrain_Final_4097.asset SHA-256 & scene Terrain / idempotency
        ValidateTerrainAndIdempotency(byGoId, ctx);
        if (ctx.AlreadyApplied || ctx.Errors.Count > 0)
        {
            return ctx;
        }

        // 5. Verify & parse D06_C2_CarveDelta.csv (SHA-256 + 14,415 cells + bbox)
        LoadAndVerifyCarveDeltaCsv(ctx);
        if (ctx.Errors.Count > 0)
        {
            return ctx;
        }

        // 6. Verify master heightmap matches h_before_norm in ALL 14,415 cells (<= 1 LSB)
        VerifyMasterHeightsMatchDelta(ctx);

        // 7. Resolve & snapshot 3 crossing anchors + all 1,279 relocated objects
        SnapshotAnchorsAndObjects(byGoId, ctx);

        ctx.Passed = ctx.Errors.Count == 0 && !ctx.AlreadyApplied;
        return ctx;
    }

    private static void ValidateTerrainAndIdempotency(Dictionary<ulong, GameObject> byGoId, PlanContext ctx)
    {
        // Resolve master asset on disk and verify SHA-256
        string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
        ctx.MasterDiskPath = Path.Combine(projectRoot, MasterTerrainAssetPath);
        if (!File.Exists(ctx.MasterDiskPath))
        {
            ctx.Errors.Add($"Не знайдено майстер-файл '{MasterTerrainAssetPath}' на диску.");
            return;
        }

        ctx.MasterSha256Before = ComputeFileSha256(ctx.MasterDiskPath);
        if (!string.Equals(ctx.MasterSha256Before, ExpectedMasterTerrainSha256, StringComparison.OrdinalIgnoreCase))
        {
            ctx.Errors.Add($"SHA-256 майстра '{MasterTerrainAssetPath}' = {ctx.MasterSha256Before}, очікується {ExpectedMasterTerrainSha256}.");
            return;
        }

        string masterGuid = AssetDatabase.AssetPathToGUID(MasterTerrainAssetPath);
        if (!string.Equals(masterGuid, MasterTerrainAssetGuid, StringComparison.OrdinalIgnoreCase))
        {
            ctx.Errors.Add($"GUID майстра '{MasterTerrainAssetPath}' = '{masterGuid}', очікується '{MasterTerrainAssetGuid}'.");
            return;
        }

        ctx.MasterData = AssetDatabase.LoadAssetAtPath<TerrainData>(MasterTerrainAssetPath);
        if (ctx.MasterData == null)
        {
            ctx.Errors.Add($"Не вдалося завантажити майстер '{MasterTerrainAssetPath}' через AssetDatabase.");
            return;
        }

        // Resolve Ground/Terrain GO
        if (!byGoId.TryGetValue(ExpectedTerrainGoId, out GameObject terrainGo))
        {
            ctx.Errors.Add($"Не знайдено Terrain GO:{ExpectedTerrainGoId} ({ExpectedTerrainPath}).");
            return;
        }

        string path = GetHierarchyPath(terrainGo.transform);
        if (!string.Equals(path, ExpectedTerrainPath, StringComparison.Ordinal))
        {
            ctx.Errors.Add($"GO:{ExpectedTerrainGoId} має шлях '{path}', очікується '{ExpectedTerrainPath}'.");
            return;
        }

        Terrain terrain = terrainGo.GetComponent<Terrain>();
        TerrainCollider collider = terrainGo.GetComponent<TerrainCollider>();
        if (terrain == null || collider == null || terrain.terrainData == null || collider.terrainData == null)
        {
            ctx.Errors.Add("Ground/Terrain не має Terrain, TerrainCollider або TerrainData.");
            return;
        }

        if (terrain.terrainData != collider.terrainData)
        {
            ctx.Errors.Add("Розбіжність: Terrain.terrainData != TerrainCollider.terrainData.");
            return;
        }

        string activeTdPath = AssetDatabase.GetAssetPath(terrain.terrainData);

        // Idempotency guard: already switched to Hydro copy
        if (string.Equals(activeTdPath, HydroTerrainAssetPath, StringComparison.OrdinalIgnoreCase))
        {
            ctx.AlreadyApplied = true;
            return;
        }

        if (!string.Equals(activeTdPath, MasterTerrainAssetPath, StringComparison.OrdinalIgnoreCase))
        {
            ctx.Errors.Add($"Ground/Terrain посилається на '{activeTdPath}', очікується майстер '{MasterTerrainAssetPath}' або копія '{HydroTerrainAssetPath}'.");
            return;
        }

        // Block partial/orphan state if Hydro copy already exists on disk while scene still points to master
        if (AssetDatabase.LoadMainAssetAtPath(HydroTerrainAssetPath) != null)
        {
            ctx.Errors.Add($"Частковий стан: '{HydroTerrainAssetPath}' уже існує, але сцена досі посилається на майстер. Видали або перевір копію перед запуском.");
            return;
        }

        // Verify terrain geometry & metadata invariants
        if (!ApproxVec3(terrain.transform.position, ExpectedTerrainPos, TerrainVecTolerance))
        {
            ctx.Errors.Add($"Terrain position = {FmtVec3(terrain.transform.position)}, очікується {FmtVec3(ExpectedTerrainPos)}.");
            return;
        }

        if (!ApproxVec3(ctx.MasterData.size, ExpectedTerrainSize, TerrainVecTolerance))
        {
            ctx.Errors.Add($"Terrain size = {FmtVec3(ctx.MasterData.size)}, очікується {FmtVec3(ExpectedTerrainSize)}.");
            return;
        }

        if (ctx.MasterData.heightmapResolution != ExpectedHeightmapRes)
        {
            ctx.Errors.Add($"HeightmapResolution = {ctx.MasterData.heightmapResolution}, очікується {ExpectedHeightmapRes}.");
            return;
        }

        if (ctx.MasterData.alphamapResolution != ExpectedAlphamapRes ||
            ctx.MasterData.terrainLayers.Length != ExpectedTerrainLayerCount ||
            ctx.MasterData.detailPrototypes.Length != ExpectedDetailPrototypeCount)
        {
            ctx.Errors.Add(
                $"Невідповідність структури майстра: alphamap={ctx.MasterData.alphamapResolution} (очік. {ExpectedAlphamapRes}), " +
                $"layers={ctx.MasterData.terrainLayers.Length} (очік. {ExpectedTerrainLayerCount}), " +
                $"details={ctx.MasterData.detailPrototypes.Length} (очік. {ExpectedDetailPrototypeCount}).");
            return;
        }

        ctx.Terrain = terrain;
        ctx.TerrainCollider = collider;
    }

    private static void LoadAndVerifyCarveDeltaCsv(PlanContext ctx)
    {
        if (!File.Exists(CarveDeltaCsvPath))
        {
            ctx.Errors.Add($"Не знайдено CSV дельти врізання: '{CarveDeltaCsvPath}'.");
            return;
        }

        ctx.DeltaCsvSha256 = ComputeFileSha256(CarveDeltaCsvPath);
        if (!string.Equals(ctx.DeltaCsvSha256, ExpectedCarveDeltaCsvSha256, StringComparison.OrdinalIgnoreCase))
        {
            ctx.Errors.Add($"SHA-256 '{CarveDeltaCsvPath}' = {ctx.DeltaCsvSha256}, очікується {ExpectedCarveDeltaCsvSha256}.");
            return;
        }

        string[] lines = File.ReadAllLines(CarveDeltaCsvPath, Encoding.UTF8);
        ctx.Cells.Clear();
        var seen = new HashSet<long>();
        double minD = double.PositiveInfinity;
        double maxD = double.NegativeInfinity;
        double sumD = 0.0;

        for (int i = 1; i < lines.Length; i++)
        {
            string raw = lines[i].Trim();
            if (string.IsNullOrEmpty(raw))
            {
                continue;
            }

            string[] cols = raw.Split(',');
            if (cols.Length < 5)
            {
                ctx.Errors.Add($"Рядок {i + 1} у D06_C2_CarveDelta.csv має {cols.Length} колонок, очікується 5.");
                return;
            }

            int ix = int.Parse(cols[0], CultureInfo.InvariantCulture);
            int iz = int.Parse(cols[1], CultureInfo.InvariantCulture);
            float hb = float.Parse(cols[2], CultureInfo.InvariantCulture);
            float ha = float.Parse(cols[3], CultureInfo.InvariantCulture);
            float dm = float.Parse(cols[4], CultureInfo.InvariantCulture);

            if (ix < 0 || ix >= ExpectedHeightmapRes || iz < 0 || iz >= ExpectedHeightmapRes)
            {
                ctx.Errors.Add($"Індекс поза межами 4097 у рядку {i + 1}: ({ix}, {iz}).");
                return;
            }

            long key = ((long)iz << 16) | (uint)ix;
            if (!seen.Add(key))
            {
                ctx.Errors.Add($"Дублікат клітинки ({ix}, {iz}) у рядку {i + 1}.");
                return;
            }

            if (ha >= hb || dm >= 0f || ha < 0f || hb > 1f)
            {
                ctx.Errors.Add($"Некоректна дельта (очікується лише виїмка ha < hb) у рядку {i + 1}: hb={hb}, ha={ha}, dm={dm}.");
                return;
            }

            if (ix < ctx.IxMin) ctx.IxMin = ix;
            if (ix > ctx.IxMax) ctx.IxMax = ix;
            if (iz < ctx.IzMin) ctx.IzMin = iz;
            if (iz > ctx.IzMax) ctx.IzMax = iz;

            if (dm < minD) minD = dm;
            if (dm > maxD) maxD = dm;
            sumD += dm;

            ctx.Cells.Add(new DeltaCell(ix, iz, hb, ha, dm));
        }

        if (ctx.Cells.Count != ExpectedDeltaCellCount)
        {
            ctx.Errors.Add($"Очікується {ExpectedDeltaCellCount} клітинок у дельті, прочитано {ctx.Cells.Count}.");
            return;
        }

        if (ctx.IxMin != ExpectedIxMin || ctx.IxMax != ExpectedIxMax ||
            ctx.IzMin != ExpectedIzMin || ctx.IzMax != ExpectedIzMax)
        {
            ctx.Errors.Add(
                $"Bbox дельти ix=[{ctx.IxMin}..{ctx.IxMax}], iz=[{ctx.IzMin}..{ctx.IzMax}] не збігається з еталоном " +
                $"ix=[{ExpectedIxMin}..{ExpectedIxMax}], iz=[{ExpectedIzMin}..{ExpectedIzMax}].");
            return;
        }

        ctx.BboxW = ctx.IxMax - ctx.IxMin + 1;
        ctx.BboxH = ctx.IzMax - ctx.IzMin + 1;
        ctx.MinDeltaM = minD;
        ctx.MaxDeltaM = maxD;
        ctx.SumDeltaM = sumD;
        ctx.MeanDeltaM = sumD / ctx.Cells.Count;
        ctx.VolumeM3 = -sumD * CellAreaRealM2;
    }

    private static void VerifyMasterHeightsMatchDelta(PlanContext ctx)
    {
        float[,] heights = ctx.MasterData.GetHeights(ctx.IxMin, ctx.IzMin, ctx.BboxW, ctx.BboxH);
        int mismatchCount = 0;
        float maxErr = 0f;
        string firstMismatch = null;

        for (int i = 0; i < ctx.Cells.Count; i++)
        {
            DeltaCell c = ctx.Cells[i];
            float actual = heights[c.Iz - ctx.IzMin, c.Ix - ctx.IxMin];
            float err = Mathf.Abs(actual - c.HBeforeNorm);
            if (err > maxErr)
            {
                maxErr = err;
            }
            if (err > LsbMatchTolerance)
            {
                mismatchCount++;
                if (firstMismatch == null)
                {
                    firstMismatch = $"({c.Ix},{c.Iz}): actual={actual:F8}, csv={c.HBeforeNorm:F8}, err={err:E3} (> 1 LSB {OneLsbNorm:E3})";
                }
            }
        }

        ctx.MaxBeforeMismatchNorm = maxErr;
        if (mismatchCount > 0)
        {
            ctx.Errors.Add($"Heightmap майстра не збігається з h_before_norm у {mismatchCount} з {ctx.Cells.Count} клітинок. Перша: {firstMismatch}");
        }
    }

    private static void SnapshotAnchorsAndObjects(Dictionary<ulong, GameObject> byGoId, PlanContext ctx)
    {
        // 1. 3 crossing anchors
        ctx.Anchors.Clear();
        for (int i = 0; i < CrossingAnchors.Length; i++)
        {
            AnchorRef a = CrossingAnchors[i];
            if (!byGoId.TryGetValue(a.GoId, out GameObject go))
            {
                ctx.Errors.Add($"Не знайдено якір греблі GO:{a.GoId} ('{a.Path}').");
                continue;
            }
            string actualPath = GetHierarchyPath(go.transform);
            if (!string.Equals(actualPath, a.Path, StringComparison.Ordinal))
            {
                ctx.Errors.Add($"Якір GO:{a.GoId} має шлях '{actualPath}', очікується '{a.Path}'.");
                continue;
            }
            Vector3 pos = go.transform.position;
            float sy = SampleTerrainWorldY(ctx.Terrain, pos);
            ctx.Anchors.Add(new AnchorSnapshot(a, go, pos, sy));
        }

        // 2. All 1,279 relocated objects from verified D06-C1 inventory CSV
        ctx.Objects.Clear();
        if (!File.Exists(ObjectInventoryCsvPath))
        {
            ctx.Errors.Add($"Не знайдено реєстр 1,279 об'єктів: '{ObjectInventoryCsvPath}'.");
            return;
        }

        ctx.ObjectCsvSha256 = ComputeFileSha256(ObjectInventoryCsvPath);
        if (!string.Equals(ctx.ObjectCsvSha256, ExpectedObjectInventoryCsvSha256, StringComparison.OrdinalIgnoreCase))
        {
            ctx.Errors.Add($"SHA-256 '{ObjectInventoryCsvPath}' = {ctx.ObjectCsvSha256}, очікується {ExpectedObjectInventoryCsvSha256}.");
            return;
        }

        string[] lines = File.ReadAllLines(ObjectInventoryCsvPath, Encoding.UTF8);
        int missing = 0;
        string firstMissing = null;

        for (int i = 1; i < lines.Length; i++)
        {
            string raw = lines[i].Trim();
            if (string.IsNullOrEmpty(raw))
            {
                continue;
            }

            List<string> cols = ParseCsvLine(raw);
            if (cols.Count < 4)
            {
                ctx.Errors.Add($"Рядок {i + 1} у реєстрі об'єктів має {cols.Count} колонок.");
                return;
            }

            ulong goId = ulong.Parse(cols[0], CultureInfo.InvariantCulture);
            string group = cols[1];
            string expectedPath = cols[3];

            if (!byGoId.TryGetValue(goId, out GameObject go))
            {
                missing++;
                if (firstMissing == null) firstMissing = $"GO:{goId} ('{expectedPath}')";
                continue;
            }

            string actualPath = GetHierarchyPath(go.transform);
            if (!string.Equals(actualPath, expectedPath, StringComparison.Ordinal))
            {
                missing++;
                if (firstMissing == null) firstMissing = $"GO:{goId} path='{actualPath}' != '{expectedPath}'";
                continue;
            }

            Vector3 pos = go.transform.position;
            float sy = SampleTerrainWorldY(ctx.Terrain, pos);
            ctx.Objects.Add(new ObjectSnapshot(goId, group, expectedPath, go, pos, sy));
        }

        if (missing > 0)
        {
            ctx.Errors.Add($"Не знайдено або не збігся шлях для {missing} із {ExpectedObjectCount} об'єктів сцени (перший: {firstMissing}).");
        }
        else if (ctx.Objects.Count != ExpectedObjectCount)
        {
            ctx.Errors.Add($"Очікується {ExpectedObjectCount} об'єктів у реєстрі, знайдено {ctx.Objects.Count}.");
        }
    }

    // ========================================================================
    // POST-EXECUTION VERIFICATION (STRICT)
    // ========================================================================
    private static List<string> RunPostExecutionChecks(
        PlanContext ctx,
        TerrainData hydroData,
        float[,] masterBboxHeights,
        out string summary)
    {
        var errs = new List<string>();

        // 1. Master Terrain_Final_4097.asset SHA-256 unchanged on disk
        string masterShaAfter = ComputeFileSha256(ctx.MasterDiskPath);
        if (!string.Equals(masterShaAfter, ctx.MasterSha256Before, StringComparison.OrdinalIgnoreCase))
        {
            errs.Add($"КРИТИЧНО: SHA-256 майстра змінився! Було {ctx.MasterSha256Before}, стало {masterShaAfter}.");
        }

        // 2. Ground/Terrain bindings, pos, size, and Hydro copy metadata intact
        if (ctx.Terrain.terrainData != hydroData || ctx.TerrainCollider.terrainData != hydroData)
        {
            errs.Add("Ground/Terrain або TerrainCollider не прив'язані до Terrain_Final_4097_Hydro.asset.");
        }
        if (!ApproxVec3(ctx.Terrain.transform.position, ExpectedTerrainPos, PosToleranceU))
        {
            errs.Add($"Terrain position змінилася: {FmtVec3(ctx.Terrain.transform.position)}.");
        }
        if (!ApproxVec3(hydroData.size, ExpectedTerrainSize, PosToleranceU) ||
            hydroData.heightmapResolution != ExpectedHeightmapRes ||
            hydroData.alphamapResolution != ExpectedAlphamapRes ||
            hydroData.terrainLayers.Length != ExpectedTerrainLayerCount ||
            hydroData.detailPrototypes.Length != ExpectedDetailPrototypeCount)
        {
            errs.Add("Метадані копії Terrain_Final_4097_Hydro.asset (size/res/alphamap/layers/details) не відповідають майстру.");
        }

        // 3. Exact 14,415-cell heightmap diff check inside bbox
        float[,] hydroBboxHeights = hydroData.GetHeights(ctx.IxMin, ctx.IzMin, ctx.BboxW, ctx.BboxH);
        bool[,] expectedMask = new bool[ctx.BboxH, ctx.BboxW];
        int targetValueMismatch = 0;

        for (int i = 0; i < ctx.Cells.Count; i++)
        {
            DeltaCell c = ctx.Cells[i];
            int rz = c.Iz - ctx.IzMin;
            int cx = c.Ix - ctx.IxMin;
            expectedMask[rz, cx] = true;
            if (Mathf.Abs(hydroBboxHeights[rz, cx] - c.HAfterNorm) > LsbMatchTolerance)
            {
                targetValueMismatch++;
            }
        }

        int totalChangedInBbox = 0;
        int unexpectedChanged = 0;
        for (int rz = 0; rz < ctx.BboxH; rz++)
        {
            for (int cx = 0; cx < ctx.BboxW; cx++)
            {
                bool diff = Mathf.Abs(hydroBboxHeights[rz, cx] - masterBboxHeights[rz, cx]) > HalfLsbNorm;
                if (diff)
                {
                    totalChangedInBbox++;
                    if (!expectedMask[rz, cx])
                    {
                        unexpectedChanged++;
                    }
                }
            }
        }

        if (totalChangedInBbox != ExpectedDeltaCellCount || unexpectedChanged > 0 || targetValueMismatch > 0)
        {
            errs.Add(
                $"Невідповідність змінених клітинок у копії: changed={totalChangedInBbox} (очік. {ExpectedDeltaCellCount}), " +
                $"unexpected={unexpectedChanged}, valueMismatch={targetValueMismatch}.");
        }

        // 4. All 3 crossing anchors: Transform & SampleHeight unchanged
        for (int i = 0; i < ctx.Anchors.Count; i++)
        {
            AnchorSnapshot a = ctx.Anchors[i];
            if (!ApproxVec3(a.Go.transform.position, a.PositionBefore, PosToleranceU))
            {
                errs.Add($"Якір {a.Spec.Label} (GO:{a.Spec.GoId}) змінив позицію!");
            }
            float syAfter = SampleTerrainWorldY(ctx.Terrain, a.PositionBefore);
            if (Mathf.Abs(syAfter - a.SampledYBefore) > SampleHeightToleranceU)
            {
                errs.Add($"SampleHeight під якорем {a.Spec.Label} (GO:{a.Spec.GoId}) змінився: {a.SampledYBefore:F4} -> {syAfter:F4} u.");
            }
        }

        // 5. All 1,279 objects: SampleHeight delta <= 0.002 u and Transform unchanged
        int objHeightMismatch = 0;
        int objPosMoved = 0;
        float maxObjHeightDelta = 0f;
        string firstObjIssue = null;

        for (int i = 0; i < ctx.Objects.Count; i++)
        {
            ObjectSnapshot o = ctx.Objects[i];
            if (!ApproxVec3(o.Go.transform.position, o.PositionBefore, PosToleranceU))
            {
                objPosMoved++;
                if (firstObjIssue == null) firstObjIssue = $"Moved GO:{o.GoId} '{o.Path}'";
            }

            float syAfter = SampleTerrainWorldY(ctx.Terrain, o.PositionBefore);
            float dY = Mathf.Abs(syAfter - o.SampledYBefore);
            if (dY > maxObjHeightDelta)
            {
                maxObjHeightDelta = dY;
            }
            if (dY > SampleHeightToleranceU)
            {
                objHeightMismatch++;
                if (firstObjIssue == null)
                {
                    firstObjIssue = $"SampleHeight GO:{o.GoId} '{o.Path}': {o.SampledYBefore:F4} -> {syAfter:F4} (Δ={dY:F4} u)";
                }
            }
        }

        if (objPosMoved > 0 || objHeightMismatch > 0)
        {
            errs.Add($"Порушення інваріантів 1,279 об'єктів: moved={objPosMoved}, heightDelta>0.002u={objHeightMismatch}, maxΔY={maxObjHeightDelta:F4} u. Перший: {firstObjIssue}");
        }

        summary =
            $"MasterSHA=UNCHANGED; ChangedCells={totalChangedInBbox}/{ExpectedDeltaCellCount}; " +
            $"Anchors=3/3 OK; Objects={ctx.Objects.Count}/{ExpectedObjectCount} OK (maxSampleΔY={maxObjHeightDelta:F5}u)";
        return errs;
    }

    // ========================================================================
    // CSV LOGGING & CONSOLE REPORT
    // ========================================================================
    private static string WriteCsvLog(string modeTag, PlanContext ctx, bool executed, string postSummary)
    {
        try
        {
            Directory.CreateDirectory(ExternalLogDir);
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            string filePath = Path.Combine(ExternalLogDir, $"{LogFilePrefix}{modeTag}_{stamp}.csv");

            var sb = new StringBuilder();
            sb.AppendLine("Section,Key,Value,Extra");

            sb.AppendLine(CsvRow("Meta", "Mode", modeTag, executed ? "EXECUTED" : "NO_MUTATION"));
            sb.AppendLine(CsvRow("Meta", "Scene", ctx.ActiveScene.path, ExpectedTerrainPath));
            sb.AppendLine(CsvRow("Hashes", "MasterTerrain_Before", ctx.MasterSha256Before, MasterTerrainAssetPath));
            sb.AppendLine(CsvRow("Hashes", "CarveDeltaCSV", ctx.DeltaCsvSha256, CarveDeltaCsvPath));
            sb.AppendLine(CsvRow("Hashes", "ObjectInventoryCSV", ctx.ObjectCsvSha256, ObjectInventoryCsvPath));
            sb.AppendLine(CsvRow("Carve", "TargetAsset", HydroTerrainAssetPath, "AssetDatabase.CopyAsset"));
            sb.AppendLine(CsvRow("Carve", "CellCount", ctx.Cells.Count.ToString(CultureInfo.InvariantCulture), $"ix=[{ctx.IxMin}..{ctx.IxMax}] iz=[{ctx.IzMin}..{ctx.IzMax}] ({ctx.BboxW}x{ctx.BboxH})"));
            sb.AppendLine(CsvRow("Carve", "DeltaM_Min_Max_Mean",
                $"{ctx.MinDeltaM.ToString("F5", CultureInfo.InvariantCulture)} / {ctx.MaxDeltaM.ToString("F5", CultureInfo.InvariantCulture)} / {ctx.MeanDeltaM.ToString("F5", CultureInfo.InvariantCulture)}",
                $"SumDeltaM={ctx.SumDeltaM.ToString("F3", CultureInfo.InvariantCulture)}"));
            sb.AppendLine(CsvRow("Carve", "ExcavationVolumeM3", ctx.VolumeM3.ToString("F1", CultureInfo.InvariantCulture), $"MaxBeforeMismatchNorm={ctx.MaxBeforeMismatchNorm.ToString("E3", CultureInfo.InvariantCulture)}"));
            sb.AppendLine(CsvRow("Check", "AnchorsAndObjects", $"Anchors={ctx.Anchors.Count}/3; Objects={ctx.Objects.Count}/{ExpectedObjectCount}", postSummary));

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
        sb.AppendLine($"Сцена: {ctx.ActiveScene.path} | Майстер: {MasterTerrainAssetPath} (SHA256={ctx.MasterSha256Before})");
        sb.AppendLine($"Дельта CSV: {CarveDeltaCsvPath} (SHA256={ctx.DeltaCsvSha256})");
        sb.AppendLine($"  • Клітинок: {ctx.Cells.Count:N0} | Bbox: ix=[{ctx.IxMin}..{ctx.IxMax}] ({ctx.BboxW}), iz=[{ctx.IzMin}..{ctx.IzMax}] ({ctx.BboxH})");
        sb.AppendLine($"  • Збіг h_before_norm із майстром: PASS (max err = {ctx.MaxBeforeMismatchNorm:E3}, ліміт 1 LSB = {OneLsbNorm:E3})");
        sb.AppendLine($"  • Δh (м): min={ctx.MinDeltaM:F5}, max={ctx.MaxDeltaM:F5}, mean={ctx.MeanDeltaM:F5}, sum={ctx.SumDeltaM:F3}");
        sb.AppendLine($"  • Сумарний об'єм виїмки: {ctx.VolumeM3:N1} м³");
        sb.AppendLine($"  • Зафіксовано до перевірки: 3 анкери гребель + {ctx.Objects.Count:N0} об'єктів сцени.");
        sb.AppendLine($"CSV-лог: {csvPath}");
        if (executed)
        {
            sb.AppendLine($"Створено копію: {HydroTerrainAssetPath} (прив'язано до Ground/Terrain та TerrainCollider).");
            sb.AppendLine("УВАГА: SaveScene / SaveAssets навмисно НЕ викликалися. Перевір рельєф у Scene View і збережи вручну (Ctrl+S).");
        }
        Debug.Log(sb.ToString());
    }

    private static void LogFailure(string header, PlanContext ctx)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== {LogPrefix} {header} ===");
        if (ctx.AlreadyApplied)
        {
            sb.AppendLine($"  • Ground/Terrain уже прив'язаний до '{HydroTerrainAssetPath}'. Повторний запуск заблоковано.");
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

    private static float SampleTerrainWorldY(Terrain terrain, Vector3 worldPos)
    {
        return terrain.SampleHeight(new Vector3(worldPos.x, 0f, worldPos.z)) + terrain.transform.position.y;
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
        var fields = new List<string>(20);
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

    [MenuItem("Usivka3D/D06-C2/3 Frame Carved Reach (Scene View only)")]
    private static void FrameCarvedReach()
    {
        SceneView sv = SceneView.lastActiveSceneView;
        if (sv == null)
        {
            Debug.LogWarning("[D06C2_HydroTerrain] Немає активного Scene View.");
            return;
        }
        sv.LookAt(new Vector3(1179.2f, 3.0f, -66.5f), Quaternion.Euler(30f, 60f, 0f), 220f);
        sv.Repaint();
    }
}
