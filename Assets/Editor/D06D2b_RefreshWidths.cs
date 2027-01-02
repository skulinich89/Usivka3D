// ============================================================================
// D06D2b_RefreshWidths.cs — Refresh SupiyCenterline Wet Half-Widths (Post-Carve)
// Unity 6.6 (6000.6.12f1) | Editor-only tool (Stage D06-D2b)
// ============================================================================
// SCOPE:
//   Updates ONLY the per-station wet half-widths and provenance metadata in
//     Assets/Resources/Hydrology/SupiyCenterline.asset
//   using post-carve DEM flood-fill widths from:
//     E:\Usivka3D\D06_C1_PostCarve_WetWidths.csv
//     (SHA-256: 7D339647142A01C92032F849E98D0F64696661B70F99908CC7F23697C4FDC98F)
//
//   Updated serialized fields (via SerializedObject):
//     - stations[0..110].halfLeftHighU
//     - stations[0..110].halfRightHighU
//     - stations[0..110].halfLeftLowU
//     - stations[0..110].halfRightLowU
//     - wetWidthsCsvName   = "D06_C1_PostCarve_WetWidths.csv"
//     - wetWidthsCsvSha256 = "7D339647142A01C92032F849E98D0F64696661B70F99908CC7F23697C4FDC98F"
//
//   ALL other fields (sourceCsvName/Sha256, scale metadata, pierReferencePosition,
//   station coordinates/reaches/water elevations/qaFlag) remain strictly untouched.
//
// SAFETY GUARANTEES:
//   - Default mode is Dry Run (strictly read-only; simulates SerializedObject
//     update on an in-memory clone destroyed in finally; writes CSV log outside repo).
//   - EXECUTE requires EditorUtility.DisplayDialog confirmation, uses ONE Undo
//     group with full rollback (Undo.RevertAllDownToGroup) on any exception or
//     post-check failure.
//   - Idempotent: if wetWidthsCsvSha256 in SupiyCenterline.asset already equals
//     the post-carve CSV SHA-256, stops cleanly with zero changes.
//   - NEVER calls SaveScene, SaveOpenScenes, SaveAssets, BuildNavMesh,
//     TerrainData.SetHeights, or WorldBuilder.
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

public static class D06D2b_RefreshWidths
{
    private const string LogPrefix = "[D06D2b_RefreshWidths]";

    private const string MenuDryRun = "Usivka3D/D06-D2b/1 Dry Run";
    private const string MenuExecute = "Usivka3D/D06-D2b/2 EXECUTE";

    // Verified asset, scene, and external paths
    private const string ExpectedScenePath = "Assets/Scenes/Usivka3D.unity";
    private const string CenterlineAssetPath = "Assets/Resources/Hydrology/SupiyCenterline.asset";
    private const string PostCarveCsvPath = @"E:\Usivka3D\D06_C1_PostCarve_WetWidths.csv";
    private const string TargetWetWidthsCsvName = "D06_C1_PostCarve_WetWidths.csv";
    private const string ExpectedPostCarveCsvSha256 = "7D339647142A01C92032F849E98D0F64696661B70F99908CC7F23697C4FDC98F";
    private const string ExpectedPreCarveCsvSha256 = "70694B0D0B5343DF6385D836637D4A53E7C8CC19C239A11FE1D5F05828DBE2F4";

    private const string ExternalLogDir = @"E:\Usivka3D\D05A_Logs";
    private const string LogFilePrefix = "D06D2b_";

    // Station and QA invariants
    private const int ExpectedStationCount = 111;
    private const int Phase1StartIdx = 43;
    private const int Phase1EndIdx = 74;
    private const int ExpectedPhase1ZeroHighAfter = 0;
    private const int ExpectedPhase1ZeroLowAfter = 2; // #072 and #074

    private const float CoordMatchToleranceU = 0.05f;
    private const float WidthChangeEpsilonU = 1e-4f;
    private const float PostFloatTolerance = 1e-4f;
    private const float VillageMinDistToWaterHighU = 150.0f;

    private static readonly Vector3 PierCandidateRefPos = new Vector3(1179.2f, 1.334f, -66.5f);

    private readonly struct CsvWidthRow
    {
        public readonly int Idx;
        public readonly float S;
        public readonly float X;
        public readonly float Z;
        public readonly float HalfLeftHighU;
        public readonly float HalfRightHighU;
        public readonly float HalfLeftLowU;
        public readonly float HalfRightLowU;

        public CsvWidthRow(int idx, float s, float x, float z, float hlHi, float hrHi, float hlLo, float hrLo)
        {
            Idx = idx;
            S = s;
            X = x;
            Z = z;
            HalfLeftHighU = hlHi;
            HalfRightHighU = hrHi;
            HalfLeftLowU = hlLo;
            HalfRightLowU = hrLo;
        }
    }

    private readonly struct StationDiff
    {
        public readonly int Idx;
        public readonly string Reach;
        public readonly float UnityX;
        public readonly float UnityZ;
        public readonly float OldHalfLeftHighU;
        public readonly float OldHalfRightHighU;
        public readonly float OldHalfLeftLowU;
        public readonly float OldHalfRightLowU;
        public readonly float NewHalfLeftHighU;
        public readonly float NewHalfRightHighU;
        public readonly float NewHalfLeftLowU;
        public readonly float NewHalfRightLowU;
        public readonly bool Changed;

        public StationDiff(
            int idx,
            string reach,
            float unityX,
            float unityZ,
            float oldHlHi,
            float oldHrHi,
            float oldHlLo,
            float oldHrLo,
            float newHlHi,
            float newHrHi,
            float newHlLo,
            float newHrLo,
            bool changed)
        {
            Idx = idx;
            Reach = reach;
            UnityX = unityX;
            UnityZ = unityZ;
            OldHalfLeftHighU = oldHlHi;
            OldHalfRightHighU = oldHrHi;
            OldHalfLeftLowU = oldHlLo;
            OldHalfRightLowU = oldHrLo;
            NewHalfLeftHighU = newHlHi;
            NewHalfRightHighU = newHrHi;
            NewHalfLeftLowU = newHlLo;
            NewHalfRightLowU = newHrLo;
            Changed = changed;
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

    // 6 required query verification points (5 relocated Usivka scene objects + Pier_Cand_B_Closest)
    private static readonly QueryCheckpointSpec[] QueryCheckpoints =
    {
        new QueryCheckpointSpec("Village/Church", 1126039104UL, "Village/Church", Vector3.zero, false),
        new QueryCheckpointSpec("Village/Hata Фермерка Ярина", 533911501UL, "Village/Hata Фермерка Ярина", Vector3.zero, false),
        new QueryCheckpointSpec("Farm/Paddock", 100809266UL, "Farm/Paddock", Vector3.zero, false),
        new QueryCheckpointSpec("People/Villager5", 1005292299UL, "People/Villager5", Vector3.zero, false),
        new QueryCheckpointSpec("Player", 1026542058UL, "Player", Vector3.zero, false),
        new QueryCheckpointSpec("Pier_Cand_B_Closest", 0UL, "(reference)", PierCandidateRefPos, true),
    };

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

    private readonly struct AxisCheckResult
    {
        public readonly int Idx;
        public readonly float UnityX;
        public readonly float UnityZ;
        public readonly bool InWetHigh;
        public readonly bool InWetLow;
        public readonly bool ExpectedHigh;
        public readonly bool ExpectedLow;
        public readonly bool Passed;

        public AxisCheckResult(int idx, float x, float z, bool inHi, bool inLo, bool expHi, bool expLo, bool passed)
        {
            Idx = idx;
            UnityX = x;
            UnityZ = z;
            InWetHigh = inHi;
            InWetLow = inLo;
            ExpectedHigh = expHi;
            ExpectedLow = expLo;
            Passed = passed;
        }
    }

    private sealed class UntouchedSnapshot
    {
        public string SourceCsvName;
        public string SourceCsvSha256;
        public float HorizontalScaleK;
        public float VerticalScaleKy;
        public float ReferenceElevationM;
        public string YFormula;
        public float NominalChannelWidthHighM;
        public float NominalChannelWidthLowM;
        public Vector3 PierReferencePosition;
        public readonly List<SupiyCenterlineStation> Stations = new List<SupiyCenterlineStation>(ExpectedStationCount);
    }

    private sealed class PlanContext
    {
        public Scene ActiveScene;
        public SupiyCenterline CenterlineAsset;
        public string AssetCsvNameBefore;
        public string AssetCsvSha256Before;
        public string PostCarveCsvSha256;

        public readonly List<CsvWidthRow> CsvRows = new List<CsvWidthRow>(ExpectedStationCount);
        public readonly List<StationDiff> StationDiffs = new List<StationDiff>(ExpectedStationCount);
        public float MaxCoordDeltaX;
        public float MaxCoordDeltaZ;

        public int ChangedTotal;
        public int ChangedPhase1;
        public int ChangedOutsidePhase1;

        public readonly List<int> Phase1ZeroHighBefore = new List<int>();
        public readonly List<int> Phase1ZeroHighAfter = new List<int>();
        public readonly List<int> Phase1ZeroLowBefore = new List<int>();
        public readonly List<int> Phase1ZeroLowAfter = new List<int>();

        public readonly List<QueryCheckResult> QueryChecks = new List<QueryCheckResult>(6);
        public readonly List<AxisCheckResult> AxisChecks = new List<AxisCheckResult>(32);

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
        if (ctx.AlreadyApplied)
        {
            string idempCsv = WriteCsvLog("DryRun", ctx, executed: false, statusTag: "ALREADY_APPLIED");
            LogAlreadyApplied("DRY RUN", ctx, idempCsv);
            return;
        }

        if (!ctx.Passed)
        {
            string failCsv = WriteCsvLog("DryRun", ctx, executed: false, statusTag: "DRY_RUN_FAIL");
            LogFailure("DRY RUN ЗУПИНЕНО (ПОМИЛКИ ПЕРЕДПЕРЕВІРКИ / QA)", ctx, failCsv);
            return;
        }

        string csvPath = WriteCsvLog("DryRun", ctx, executed: false, statusTag: "DRY_RUN_PASS");
        LogReport("DRY RUN PASS (ЗМІН У SupiyCenterline.asset НЕ ВИКОНУВАЛОСЬ)", ctx, csvPath, executed: false);
    }

    // ========================================================================
    // MENU 2: EXECUTE (CONFIRMED, ONE UNDO GROUP WITH ROLLBACK, NO SAVE)
    // ========================================================================
    [MenuItem(MenuExecute, false, 2)]
    public static void RunExecute()
    {
        PlanContext ctx = BuildAndValidatePlan();
        if (ctx.AlreadyApplied)
        {
            string idempCsv = WriteCsvLog("Execute", ctx, executed: false, statusTag: "ALREADY_APPLIED");
            LogAlreadyApplied("EXECUTE", ctx, idempCsv);
            return;
        }

        if (!ctx.Passed)
        {
            string failCsv = WriteCsvLog("Execute", ctx, executed: false, statusTag: "PRECHECK_FAIL");
            LogFailure("EXECUTE ЗУПИНЕНО (ПОМИЛКИ ПЕРЕДПЕРЕВІРКИ / QA)", ctx, failCsv);
            return;
        }

        string confirmMsg =
            "Оновити півширини мокрої зони у SupiyCenterline.asset пост-карвінговими даними (D06-D2b)?\n\n" +
            $"Асет: {CenterlineAssetPath}\n" +
            $"CSV: {TargetWetWidthsCsvName}\n" +
            $"SHA-256: {ctx.PostCarveCsvSha256}\n\n" +
            $"Зміниться станцій: {ctx.ChangedTotal} із {ExpectedStationCount} (у Фазі 1 #043-#074: {ctx.ChangedPhase1})\n" +
            $"Нульові ширини Фази 1 (High): {ctx.Phase1ZeroHighBefore.Count} -> {ctx.Phase1ZeroHighAfter.Count}\n" +
            $"Нульові ширини Фази 1 (Low):  {ctx.Phase1ZeroLowBefore.Count} -> {ctx.Phase1ZeroLowAfter.Count} ({FormatIdxList(ctx.Phase1ZeroLowAfter)})\n\n" +
            "Оновлюються ЛИШЕ halfLeftHighU, halfRightHighU, halfLeftLowU, halfRightLowU, wetWidthsCsvName, wetWidthsCsvSha256.\n" +
            "Усі зміни в одній групі Undo (повний відкат при помилці).\n" +
            "SaveScene / SaveAssets / Bake / SetHeights НЕ викликаються (збережіть проєкт вручну після перевірки).";

        if (!EditorUtility.DisplayDialog("Usivka3D D06-D2b — EXECUTE", confirmMsg, "Виконати", "Скасувати"))
        {
            Debug.Log($"{LogPrefix} EXECUTE скасовано користувачем. Змін не внесено.");
            return;
        }

        UntouchedSnapshot beforeSnapshot = CaptureUntouchedSnapshot(ctx.CenterlineAsset);

        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName("D06-D2b Refresh SupiyCenterline Wet Half-Widths");
        int undoGroup = Undo.GetCurrentGroup();
        bool ok = false;

        try
        {
            Undo.RecordObject(ctx.CenterlineAsset, "D06-D2b Refresh SupiyCenterline Wet Half-Widths");
            ApplyWidthsViaSerializedObject(ctx.CenterlineAsset, ctx.CsvRows, ctx.PostCarveCsvSha256, withUndo: true);
            EditorUtility.SetDirty(ctx.CenterlineAsset);
            SupiyHydrologyQuery.ClearCache();

            List<string> postErrors = RunPostExecutionChecks(ctx, beforeSnapshot);
            if (postErrors.Count > 0)
            {
                Undo.RevertAllDownToGroup(undoGroup);
                SupiyHydrologyQuery.ClearCache();

                ctx.Errors.AddRange(postErrors);
                string rbCsv = WriteCsvLog("Execute", ctx, executed: false, statusTag: "POST_CHECK_FAIL_ROLLED_BACK");
                LogFailure("EXECUTE ПЕРЕРВАНО: ПОСТПЕРЕВІРКА НЕ ПРОЙДЕНА, УСІ ЗМІНИ ВІДКОЧЕНО", ctx, rbCsv);
                return;
            }

            ok = true;
        }
        catch (Exception ex)
        {
            Undo.RevertAllDownToGroup(undoGroup);
            SupiyHydrologyQuery.ClearCache();
            Debug.LogError($"{LogPrefix} EXECUTE ПЕРЕРВАНО ВИНЯТКОМ, УСІ ЗМІНИ ВІДКОЧЕНО:\n{ex}");
            return;
        }
        finally
        {
            if (ok)
            {
                Undo.CollapseUndoOperations(undoGroup);
            }
        }

        string okCsv = WriteCsvLog("Execute", ctx, executed: true, statusTag: "EXECUTE_PASS");
        LogReport("EXECUTE PASS (ЗМІНИ ВНЕСЕНО В ОДНІЙ ГРУПІ UNDO, БЕЗ SAVEASSETS/SAVESCENE)", ctx, okCsv, executed: true);
    }

    // ========================================================================
    // PLAN BUILD & VALIDATION (STRICTLY READ-ONLY)
    // ========================================================================
    private static PlanContext BuildAndValidatePlan()
    {
        var ctx = new PlanContext();

        if (Application.isPlaying)
        {
            ctx.Errors.Add("Unity перебуває у Play Mode. Вийдіть із Play Mode перед запуском D06-D2b.");
            return ctx;
        }

        ctx.ActiveScene = SceneManager.GetActiveScene();
        if (!ctx.ActiveScene.IsValid() || !string.Equals(ctx.ActiveScene.path, ExpectedScenePath, StringComparison.OrdinalIgnoreCase))
        {
            ctx.Errors.Add($"Активна сцена '{ctx.ActiveScene.path}', очікується '{ExpectedScenePath}'.");
            return ctx;
        }

        // 1. Load SupiyCenterline.asset
        ctx.CenterlineAsset = AssetDatabase.LoadAssetAtPath<SupiyCenterline>(CenterlineAssetPath);
        if (ctx.CenterlineAsset == null)
        {
            ctx.Errors.Add($"Не знайдено '{CenterlineAssetPath}'.");
            return ctx;
        }

        if (MonoScript.FromScriptableObject(ctx.CenterlineAsset) == null)
        {
            ctx.Errors.Add($"MonoScript == null на '{CenterlineAssetPath}'.");
            return ctx;
        }

        if (ctx.CenterlineAsset.StationCount != ExpectedStationCount)
        {
            ctx.Errors.Add($"SupiyCenterline.StationCount = {ctx.CenterlineAsset.StationCount}, очікується {ExpectedStationCount}.");
            return ctx;
        }

        SerializedObject readSo = new SerializedObject(ctx.CenterlineAsset);
        SerializedProperty nameProp = readSo.FindProperty("wetWidthsCsvName");
        SerializedProperty shaProp = readSo.FindProperty("wetWidthsCsvSha256");
        SerializedProperty stationsProp = readSo.FindProperty("stations");

        if (nameProp == null || shaProp == null || stationsProp == null || !stationsProp.isArray || stationsProp.arraySize != ExpectedStationCount)
        {
            ctx.Errors.Add("Серіалізована структура SupiyCenterline.asset не містить очікуваних полів (wetWidthsCsvName, wetWidthsCsvSha256, stations[111]).");
            return ctx;
        }

        ctx.AssetCsvNameBefore = nameProp.stringValue ?? string.Empty;
        ctx.AssetCsvSha256Before = shaProp.stringValue ?? string.Empty;

        // 2. Read and validate Post-Carve CSV (including SHA-256)
        LoadAndVerifyPostCarveCsv(ctx);
        if (ctx.Errors.Count > 0)
        {
            return ctx;
        }

        // 3. Idempotency check: if asset hash already matches post-carve CSV hash -> clean stop
        if (string.Equals(ctx.AssetCsvSha256Before, ctx.PostCarveCsvSha256, StringComparison.OrdinalIgnoreCase))
        {
            ctx.AlreadyApplied = true;
            return ctx;
        }

        if (!string.Equals(ctx.AssetCsvSha256Before, ExpectedPreCarveCsvSha256, StringComparison.OrdinalIgnoreCase))
        {
            ctx.Warnings.Add(
                $"Поточний wetWidthsCsvSha256 у SupiyCenterline.asset ('{ctx.AssetCsvSha256Before}') " +
                $"відрізняється від очікуваного до-карвінгового D06B2 ('{ExpectedPreCarveCsvSha256}'). " +
                "Перевірте походження поточних даних перед EXECUTE.");
        }

        // 4. Match 111 stations by Idx and X/Z (tolerance <= 0.05 u) & compute diff + zero-width stats
        CompareStationsAndComputeStats(ctx);
        if (ctx.Errors.Count > 0)
        {
            return ctx;
        }

        // 5. Simulate update on an in-memory clone via SerializedObject & run SupiyHydrologyQuery QA
        Dictionary<ulong, GameObject> byGoId = BuildSceneGoIdMap(ctx.ActiveScene, ctx.Errors);
        if (ctx.Errors.Count > 0)
        {
            return ctx;
        }

        RunInMemoryQaSimulation(byGoId, ctx);

        ctx.Passed = (ctx.Errors.Count == 0);
        return ctx;
    }

    private static void LoadAndVerifyPostCarveCsv(PlanContext ctx)
    {
        if (!File.Exists(PostCarveCsvPath))
        {
            ctx.Errors.Add($"Не знайдено CSV-файл пост-карвінгових ширин: '{PostCarveCsvPath}'.");
            return;
        }

        byte[] rawBytes = File.ReadAllBytes(PostCarveCsvPath);
        ctx.PostCarveCsvSha256 = ComputeSha256(rawBytes);

        if (!string.Equals(ctx.PostCarveCsvSha256, ExpectedPostCarveCsvSha256, StringComparison.OrdinalIgnoreCase))
        {
            ctx.Errors.Add(
                $"SHA-256 файлу '{PostCarveCsvPath}' не збігається! " +
                $"Фактично: {ctx.PostCarveCsvSha256}, очікується: {ExpectedPostCarveCsvSha256}.");
            return;
        }

        string text = Encoding.UTF8.GetString(rawBytes);
        if (text.Length > 0 && text[0] == '\uFEFF')
        {
            text = text.Substring(1);
        }

        string[] lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length != ExpectedStationCount + 1)
        {
            ctx.Errors.Add($"CSV '{TargetWetWidthsCsvName}' містить {lines.Length - 1} рядків даних, очікується рівно {ExpectedStationCount}.");
            return;
        }

        string header = lines[0].Trim();
        const string expectedHeader = "Idx,s,X,Z,HalfLeft_High_u,HalfRight_High_u,HalfLeft_Low_u,HalfRight_Low_u";
        if (!string.Equals(header, expectedHeader, StringComparison.Ordinal))
        {
            ctx.Errors.Add($"Неочікуваний заголовок CSV: '{header}' (очікується '{expectedHeader}').");
            return;
        }

        ctx.CsvRows.Clear();
        for (int i = 1; i < lines.Length; i++)
        {
            string[] cols = lines[i].Split(',');
            if (cols.Length != 8)
            {
                ctx.Errors.Add($"Рядок {i + 1} CSV має {cols.Length} колонок замість 8.");
                return;
            }

            if (!int.TryParse(cols[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) ||
                !TryParseFiniteFloat(cols[1], out float s) ||
                !TryParseFiniteFloat(cols[2], out float x) ||
                !TryParseFiniteFloat(cols[3], out float z) ||
                !TryParseFiniteFloat(cols[4], out float hlHi) ||
                !TryParseFiniteFloat(cols[5], out float hrHi) ||
                !TryParseFiniteFloat(cols[6], out float hlLo) ||
                !TryParseFiniteFloat(cols[7], out float hrLo))
            {
                ctx.Errors.Add($"Помилка парсингу чисел у рядку {i + 1} CSV: '{lines[i]}'.");
                return;
            }

            int expectedIdx = i - 1;
            if (idx != expectedIdx)
            {
                ctx.Errors.Add($"Порушено порядок індексів CSV у рядку {i + 1}: Idx={idx}, очікується {expectedIdx}.");
                return;
            }

            if (hlHi < 0f || hrHi < 0f || hlLo < 0f || hrLo < 0f)
            {
                ctx.Errors.Add($"Від'ємна півширина у станції #{idx:000} CSV: ({hlHi}, {hrHi}, {hlLo}, {hrLo}).");
                return;
            }

            ctx.CsvRows.Add(new CsvWidthRow(idx, s, x, z, hlHi, hrHi, hlLo, hrLo));
        }
    }

    private static void CompareStationsAndComputeStats(PlanContext ctx)
    {
        ctx.StationDiffs.Clear();
        ctx.Phase1ZeroHighBefore.Clear();
        ctx.Phase1ZeroHighAfter.Clear();
        ctx.Phase1ZeroLowBefore.Clear();
        ctx.Phase1ZeroLowAfter.Clear();

        ctx.MaxCoordDeltaX = 0f;
        ctx.MaxCoordDeltaZ = 0f;
        ctx.ChangedTotal = 0;
        ctx.ChangedPhase1 = 0;
        ctx.ChangedOutsidePhase1 = 0;

        for (int i = 0; i < ExpectedStationCount; i++)
        {
            SupiyCenterlineStation st = ctx.CenterlineAsset.GetStation(i);
            CsvWidthRow row = ctx.CsvRows[i];

            if (st.index != row.Idx)
            {
                ctx.Errors.Add($"Невідповідність індексу станції [{i}]: у асеті {st.index}, у CSV {row.Idx}.");
                continue;
            }

            float dx = Mathf.Abs(st.unityX - row.X);
            float dz = Mathf.Abs(st.unityZ - row.Z);
            if (dx > ctx.MaxCoordDeltaX) ctx.MaxCoordDeltaX = dx;
            if (dz > ctx.MaxCoordDeltaZ) ctx.MaxCoordDeltaZ = dz;

            if (dx > CoordMatchToleranceU || dz > CoordMatchToleranceU)
            {
                ctx.Errors.Add(
                    $"Розбіжність X/Z на станції #{i:000}: асет=({st.unityX:F2}, {st.unityZ:F2}), " +
                    $"CSV=({row.X:F2}, {row.Z:F2}), |ΔX|={dx:F4}, |ΔZ|={dz:F4} > допуску {CoordMatchToleranceU:F2} u.");
            }

            bool changed =
                Mathf.Abs(st.halfLeftHighU - row.HalfLeftHighU) > WidthChangeEpsilonU ||
                Mathf.Abs(st.halfRightHighU - row.HalfRightHighU) > WidthChangeEpsilonU ||
                Mathf.Abs(st.halfLeftLowU - row.HalfLeftLowU) > WidthChangeEpsilonU ||
                Mathf.Abs(st.halfRightLowU - row.HalfRightLowU) > WidthChangeEpsilonU;

            bool inPhase1 = (i >= Phase1StartIdx && i <= Phase1EndIdx);
            if (changed)
            {
                ctx.ChangedTotal++;
                if (inPhase1) ctx.ChangedPhase1++;
                else ctx.ChangedOutsidePhase1++;
            }

            if (inPhase1)
            {
                if (IsZeroWidth(st.halfLeftHighU, st.halfRightHighU)) ctx.Phase1ZeroHighBefore.Add(i);
                if (IsZeroWidth(row.HalfLeftHighU, row.HalfRightHighU)) ctx.Phase1ZeroHighAfter.Add(i);
                if (IsZeroWidth(st.halfLeftLowU, st.halfRightLowU)) ctx.Phase1ZeroLowBefore.Add(i);
                if (IsZeroWidth(row.HalfLeftLowU, row.HalfRightLowU)) ctx.Phase1ZeroLowAfter.Add(i);
            }

            ctx.StationDiffs.Add(new StationDiff(
                i,
                st.reach ?? string.Empty,
                st.unityX,
                st.unityZ,
                st.halfLeftHighU,
                st.halfRightHighU,
                st.halfLeftLowU,
                st.halfRightLowU,
                row.HalfLeftHighU,
                row.HalfRightHighU,
                row.HalfLeftLowU,
                row.HalfRightLowU,
                changed));
        }

        // Strict verification of expected post-carve Phase 1 zero-width profile
        if (ctx.Phase1ZeroHighAfter.Count != ExpectedPhase1ZeroHighAfter)
        {
            ctx.Errors.Add(
                $"Фаза 1 High після оновлення має {ctx.Phase1ZeroHighAfter.Count} нульових станцій ({FormatIdxList(ctx.Phase1ZeroHighAfter)}), " +
                $"очікується {ExpectedPhase1ZeroHighAfter}.");
        }

        if (ctx.Phase1ZeroLowAfter.Count != ExpectedPhase1ZeroLowAfter ||
            !ctx.Phase1ZeroLowAfter.Contains(72) ||
            !ctx.Phase1ZeroLowAfter.Contains(74))
        {
            ctx.Errors.Add(
                $"Фаза 1 Low після оновлення має {ctx.Phase1ZeroLowAfter.Count} нульових станцій ({FormatIdxList(ctx.Phase1ZeroLowAfter)}), " +
                $"очікується рівно {ExpectedPhase1ZeroLowAfter}: #072, #074.");
        }
    }

    // ========================================================================
    // SERIALIZEDOBJECT UPDATE (ONLY 4 WIDTH FIELDS + 2 PROVENANCE STRINGS)
    // ========================================================================
    private static void ApplyWidthsViaSerializedObject(
        SupiyCenterline target,
        List<CsvWidthRow> csvRows,
        string csvSha256,
        bool withUndo)
    {
        SerializedObject so = new SerializedObject(target);
        so.Update();

        SerializedProperty csvNameProp = so.FindProperty("wetWidthsCsvName");
        SerializedProperty csvShaProp = so.FindProperty("wetWidthsCsvSha256");
        SerializedProperty stationsProp = so.FindProperty("stations");

        if (csvNameProp == null || csvShaProp == null || stationsProp == null || !stationsProp.isArray || stationsProp.arraySize != ExpectedStationCount)
        {
            throw new InvalidOperationException("Не вдалося знайти серіалізовані поля wetWidthsCsvName / wetWidthsCsvSha256 / stations[111].");
        }

        csvNameProp.stringValue = TargetWetWidthsCsvName;
        csvShaProp.stringValue = csvSha256;

        for (int i = 0; i < ExpectedStationCount; i++)
        {
            CsvWidthRow row = csvRows[i];
            SerializedProperty stProp = stationsProp.GetArrayElementAtIndex(i);

            SerializedProperty hlHiProp = stProp.FindPropertyRelative("halfLeftHighU");
            SerializedProperty hrHiProp = stProp.FindPropertyRelative("halfRightHighU");
            SerializedProperty hlLoProp = stProp.FindPropertyRelative("halfLeftLowU");
            SerializedProperty hrLoProp = stProp.FindPropertyRelative("halfRightLowU");

            if (hlHiProp == null || hrHiProp == null || hlLoProp == null || hrLoProp == null)
            {
                throw new InvalidOperationException($"Не знайдено одне з полів півширин у stations[{i}].");
            }

            hlHiProp.floatValue = row.HalfLeftHighU;
            hrHiProp.floatValue = row.HalfRightHighU;
            hlLoProp.floatValue = row.HalfLeftLowU;
            hrLoProp.floatValue = row.HalfRightLowU;
        }

        if (withUndo)
        {
            so.ApplyModifiedProperties();
        }
        else
        {
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }

    // ========================================================================
    // IN-MEMORY DRY RUN QA & SHARED QUERY EVALUATORS
    // ========================================================================
    private static void RunInMemoryQaSimulation(Dictionary<ulong, GameObject> byGoId, PlanContext ctx)
    {
        ctx.QueryChecks.Clear();
        ctx.AxisChecks.Clear();

        SupiyCenterline tempClone = null;
        try
        {
            tempClone = Object.Instantiate(ctx.CenterlineAsset);
            tempClone.hideFlags = HideFlags.HideAndDontSave;

            ApplyWidthsViaSerializedObject(tempClone, ctx.CsvRows, ctx.PostCarveCsvSha256, withUndo: false);

            EvaluateQueryCheckpoints(tempClone, byGoId, ctx.QueryChecks, ctx.Errors);
            EvaluatePhase1CenterlineAxis(tempClone, ctx.AxisChecks, ctx.Errors);
        }
        finally
        {
            SupiyHydrologyQuery.ClearCache();
            if (tempClone != null)
            {
                Object.DestroyImmediate(tempClone);
            }
        }
    }

    private static void EvaluateQueryCheckpoints(
        SupiyCenterline centerline,
        Dictionary<ulong, GameObject> byGoId,
        List<QueryCheckResult> results,
        List<string> errors)
    {
        results.Clear();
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
                    passed = inHi;
                    if (!passed)
                    {
                        errors.Add(
                            $"QA причалу '{spec.Label}': IsInWetCorridor(High)={inHi}, DistanceToWater(High)={dwHi:F2} u " +
                            "(очікується IsInWetCorridor=true у High).");
                    }
                }
                else
                {
                    passed = (!inHi) && (dwHi >= VillageMinDistToWaterHighU);
                    if (!passed)
                    {
                        errors.Add(
                            $"QA села '{spec.Label}': IsInWetCorridor(High)={inHi}, DistanceToWater(High)={dwHi:F2} u " +
                            $"(очікується false та >= {VillageMinDistToWaterHighU:F0} u).");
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

    private static void EvaluatePhase1CenterlineAxis(
        SupiyCenterline centerline,
        List<AxisCheckResult> results,
        List<string> errors)
    {
        results.Clear();
        SupiyHydrologyQuery.SetCenterlineOverride(centerline);
        try
        {
            for (int idx = Phase1StartIdx; idx <= Phase1EndIdx; idx++)
            {
                SupiyCenterlineStation st = centerline.GetStation(idx);
                Vector3 pt = new Vector3(st.unityX, 0f, st.unityZ);

                bool inHi = SupiyHydrologyQuery.IsInWetCorridor(pt, HydrologyMode.HistoricalHighWater);
                bool inLo = SupiyHydrologyQuery.IsInWetCorridor(pt, HydrologyMode.ModernLowWater);

                bool expHi = true;
                bool expLo = (idx != 72 && idx != 74);
                bool passed = (inHi == expHi) && (inLo == expLo);

                if (!passed)
                {
                    errors.Add(
                        $"QA осі Фази 1 #{idx:000} ({st.unityX:F1}, {st.unityZ:F1}): " +
                        $"IsInWetCorridor(H/L)=({inHi}/{inLo}), очікується ({expHi}/{expLo}).");
                }

                results.Add(new AxisCheckResult(idx, st.unityX, st.unityZ, inHi, inLo, expHi, expLo, passed));
            }
        }
        finally
        {
            SupiyHydrologyQuery.ClearCache();
        }
    }

    // ========================================================================
    // POST-EXECUTION VERIFICATION
    // ========================================================================
    private static UntouchedSnapshot CaptureUntouchedSnapshot(SupiyCenterline asset)
    {
        var snap = new UntouchedSnapshot
        {
            SourceCsvName = asset.SourceCsvName ?? string.Empty,
            SourceCsvSha256 = asset.SourceCsvSha256 ?? string.Empty,
            HorizontalScaleK = asset.HorizontalScaleK,
            VerticalScaleKy = asset.VerticalScaleKy,
            ReferenceElevationM = asset.ReferenceElevationM,
            YFormula = asset.YFormula ?? string.Empty,
            NominalChannelWidthHighM = asset.NominalChannelWidthHighM,
            NominalChannelWidthLowM = asset.NominalChannelWidthLowM,
            PierReferencePosition = asset.PierReferencePosition
        };

        for (int i = 0; i < asset.StationCount; i++)
        {
            snap.Stations.Add(asset.GetStation(i));
        }

        return snap;
    }

    private static List<string> RunPostExecutionChecks(PlanContext ctx, UntouchedSnapshot before)
    {
        var errs = new List<string>();
        SupiyCenterline cl = ctx.CenterlineAsset;

        if (cl == null)
        {
            errs.Add("SupiyCenterline.asset == null після оновлення.");
            return errs;
        }

        if (MonoScript.FromScriptableObject(cl) == null)
        {
            errs.Add("MonoScript == null на SupiyCenterline.asset після оновлення.");
        }

        if (cl.StationCount != ExpectedStationCount)
        {
            errs.Add($"StationCount змінився: {cl.StationCount} (очікується {ExpectedStationCount}).");
            return errs;
        }

        // 1. Verify updated provenance metadata
        if (!string.Equals(cl.WetWidthsCsvName, TargetWetWidthsCsvName, StringComparison.Ordinal))
        {
            errs.Add($"wetWidthsCsvName = '{cl.WetWidthsCsvName}', очікується '{TargetWetWidthsCsvName}'.");
        }

        if (!string.Equals(cl.WetWidthsCsvSha256, ctx.PostCarveCsvSha256, StringComparison.OrdinalIgnoreCase))
        {
            errs.Add($"wetWidthsCsvSha256 = '{cl.WetWidthsCsvSha256}', очікується '{ctx.PostCarveCsvSha256}'.");
        }

        // 2. Verify all untouched asset-level metadata remained identical
        if (!string.Equals(cl.SourceCsvName ?? string.Empty, before.SourceCsvName, StringComparison.Ordinal) ||
            !string.Equals(cl.SourceCsvSha256 ?? string.Empty, before.SourceCsvSha256, StringComparison.Ordinal) ||
            Mathf.Abs(cl.HorizontalScaleK - before.HorizontalScaleK) > PostFloatTolerance ||
            Mathf.Abs(cl.VerticalScaleKy - before.VerticalScaleKy) > PostFloatTolerance ||
            Mathf.Abs(cl.ReferenceElevationM - before.ReferenceElevationM) > PostFloatTolerance ||
            !string.Equals(cl.YFormula ?? string.Empty, before.YFormula, StringComparison.Ordinal) ||
            Mathf.Abs(cl.NominalChannelWidthHighM - before.NominalChannelWidthHighM) > PostFloatTolerance ||
            Mathf.Abs(cl.NominalChannelWidthLowM - before.NominalChannelWidthLowM) > PostFloatTolerance ||
            Vector3.Distance(cl.PierReferencePosition, before.PierReferencePosition) > PostFloatTolerance)
        {
            errs.Add("Виявлено несанкціоновану зміну незмінних метаданих SupiyCenterline.asset!");
        }

        // 3. Verify ALL 111 stations: 4 updated width fields match CSV AND all other fields untouched
        int postZeroHi = 0;
        int postZeroLo = 0;
        var postZeroLoList = new List<int>();

        for (int i = 0; i < ExpectedStationCount; i++)
        {
            SupiyCenterlineStation got = cl.GetStation(i);
            SupiyCenterlineStation prev = before.Stations[i];
            CsvWidthRow exp = ctx.CsvRows[i];

            if (Mathf.Abs(got.halfLeftHighU - exp.HalfLeftHighU) > PostFloatTolerance ||
                Mathf.Abs(got.halfRightHighU - exp.HalfRightHighU) > PostFloatTolerance ||
                Mathf.Abs(got.halfLeftLowU - exp.HalfLeftLowU) > PostFloatTolerance ||
                Mathf.Abs(got.halfRightLowU - exp.HalfRightLowU) > PostFloatTolerance)
            {
                errs.Add($"Постперевірка ширин не збіглася на станції #{i:000}.");
            }

            if (got.index != prev.index ||
                Mathf.Abs(got.sU - prev.sU) > PostFloatTolerance ||
                Mathf.Abs(got.unityX - prev.unityX) > PostFloatTolerance ||
                Mathf.Abs(got.unityZ - prev.unityZ) > PostFloatTolerance ||
                !string.Equals(got.reach ?? string.Empty, prev.reach ?? string.Empty, StringComparison.Ordinal) ||
                Mathf.Abs(got.hBedDemM - prev.hBedDemM) > PostFloatTolerance ||
                Mathf.Abs(got.yBedDem - prev.yBedDem) > PostFloatTolerance ||
                Mathf.Abs(got.hWaterHighM - prev.hWaterHighM) > PostFloatTolerance ||
                Mathf.Abs(got.yWaterHigh - prev.yWaterHigh) > PostFloatTolerance ||
                Mathf.Abs(got.hWaterLowM - prev.hWaterLowM) > PostFloatTolerance ||
                Mathf.Abs(got.yWaterLow - prev.yWaterLow) > PostFloatTolerance ||
                !string.Equals(got.qaFlag ?? string.Empty, prev.qaFlag ?? string.Empty, StringComparison.Ordinal))
            {
                errs.Add($"Виявлено несанкціоновану зміну незмінних полів станції #{i:000}!");
            }

            if (i >= Phase1StartIdx && i <= Phase1EndIdx)
            {
                if (IsZeroWidth(got.halfLeftHighU, got.halfRightHighU)) postZeroHi++;
                if (IsZeroWidth(got.halfLeftLowU, got.halfRightLowU))
                {
                    postZeroLo++;
                    postZeroLoList.Add(i);
                }
            }
        }

        if (postZeroHi != ExpectedPhase1ZeroHighAfter)
        {
            errs.Add($"Постперевірка: у Фазі 1 High нульових станцій = {postZeroHi}, очікується {ExpectedPhase1ZeroHighAfter}.");
        }

        if (postZeroLo != ExpectedPhase1ZeroLowAfter || !postZeroLoList.Contains(72) || !postZeroLoList.Contains(74))
        {
            errs.Add($"Постперевірка: у Фазі 1 Low нульових станцій = {postZeroLo} ({FormatIdxList(postZeroLoList)}), очікується 2 (#072, #074).");
        }

        // 4. Re-run SupiyHydrologyQuery QA directly on the updated real asset
        Dictionary<ulong, GameObject> byGoId = BuildSceneGoIdMap(ctx.ActiveScene, errs);
        if (errs.Count == 0)
        {
            EvaluateQueryCheckpoints(cl, byGoId, ctx.QueryChecks, errs);
            EvaluatePhase1CenterlineAxis(cl, ctx.AxisChecks, errs);
        }

        return errs;
    }

    // ========================================================================
    // SCENE & UTILITY HELPERS
    // ========================================================================
    private static Dictionary<ulong, GameObject> BuildSceneGoIdMap(Scene scene, List<string> errors)
    {
        var map = new Dictionary<ulong, GameObject>(4096);
        GameObject[] roots = scene.GetRootGameObjects();
        var stack = new Stack<Transform>(256);

        for (int r = 0; r < roots.Length; r++)
        {
            stack.Push(roots[r].transform);
            while (stack.Count > 0)
            {
                Transform t = stack.Pop();
                GameObject go = t.gameObject;
                GlobalObjectId gid = GlobalObjectId.GetGlobalObjectIdSlow(go);
                ulong targetId = gid.targetObjectId;
                if (targetId != 0UL && !map.ContainsKey(targetId))
                {
                    map[targetId] = go;
                }

                for (int c = 0; c < t.childCount; c++)
                {
                    stack.Push(t.GetChild(c));
                }
            }
        }

        if (map.Count == 0)
        {
            errors.Add("Не вдалося зібрати жодного GlobalObjectId зі сцени.");
        }

        return map;
    }

    private static string GetHierarchyPath(Transform t)
    {
        var parts = new List<string>(8);
        Transform cur = t;
        while (cur != null)
        {
            parts.Add(cur.name);
            cur = cur.parent;
        }
        parts.Reverse();
        return string.Join("/", parts);
    }

    private static bool IsZeroWidth(float halfLeft, float halfRight)
    {
        return halfLeft <= 0f && halfRight <= 0f;
    }

    private static bool TryParseFiniteFloat(string raw, out float value)
    {
        if (float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
        value = 0f;
        return false;
    }

    private static string ComputeSha256(byte[] data)
    {
        using (SHA256 sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(data);
            return BitConverter.ToString(hash).Replace("-", string.Empty).ToUpperInvariant();
        }
    }

    private static string FormatIdxList(List<int> list)
    {
        if (list == null || list.Count == 0) return "немає";
        var sb = new StringBuilder();
        for (int i = 0; i < list.Count; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append('#').Append(list[i].ToString("000", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    // ========================================================================
    // CSV LOGGING (OUTSIDE REPOSITORY: E:\Usivka3D\D05A_Logs\D06D2b_*.csv)
    // ========================================================================
    private static string WriteCsvLog(string mode, PlanContext ctx, bool executed, string statusTag)
    {
        try
        {
            Directory.CreateDirectory(ExternalLogDir);
            string ts = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            string path = Path.Combine(ExternalLogDir, $"{LogFilePrefix}{mode}_{ts}.csv");

            var sb = new StringBuilder(16384);
            sb.AppendLine("RecordType,Key,Col1,Col2,Col3,Col4,Col5,Col6,Col7,Col8,Col9,Col10,Status");

            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "SUMMARY,RunInfo,{0},{1},{2},{3},{4},{5},{6:F4},{7:F4},{8},{9},{10}",
                mode,
                executed ? "EXECUTED" : "NO_CHANGES",
                EscapeCsv(ctx.AssetCsvNameBefore),
                EscapeCsv(ctx.AssetCsvSha256Before),
                TargetWetWidthsCsvName,
                EscapeCsv(ctx.PostCarveCsvSha256),
                ctx.MaxCoordDeltaX,
                ctx.MaxCoordDeltaZ,
                ctx.ChangedTotal,
                ctx.ChangedPhase1,
                statusTag));

            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "ZERO_WIDTHS,Phase1_#043_#074,HighBefore={0},HighAfter={1},LowBefore={2},LowAfter={3},HighBeforeList={4},HighAfterList={5},LowAfterList={6},ChangedOutsideP1={7},,,{8}",
                ctx.Phase1ZeroHighBefore.Count,
                ctx.Phase1ZeroHighAfter.Count,
                ctx.Phase1ZeroLowBefore.Count,
                ctx.Phase1ZeroLowAfter.Count,
                EscapeCsv(FormatIdxList(ctx.Phase1ZeroHighBefore)),
                EscapeCsv(FormatIdxList(ctx.Phase1ZeroHighAfter)),
                EscapeCsv(FormatIdxList(ctx.Phase1ZeroLowAfter)),
                ctx.ChangedOutsidePhase1,
                statusTag));

            for (int i = 0; i < ctx.QueryChecks.Count; i++)
            {
                QueryCheckResult q = ctx.QueryChecks[i];
                sb.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "CHECKPOINT_QA,{0},{1:F2},{2:F2},{3:F2},{4},{5:F2},{6:F2},{7:F2},{8:F2},{9},{10},{11}",
                    EscapeCsv(q.Spec.Label),
                    q.WorldPos.x,
                    q.WorldPos.z,
                    q.DistToAxisU,
                    q.SideSign,
                    q.HalfWidthHighU,
                    q.HalfWidthLowU,
                    q.DistToWaterHighU,
                    q.DistToWaterLowU,
                    q.InWetHigh,
                    q.InWetLow,
                    q.Passed ? "PASS" : "FAIL"));
            }

            for (int i = 0; i < ctx.AxisChecks.Count; i++)
            {
                AxisCheckResult a = ctx.AxisChecks[i];
                sb.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "PHASE1_AXIS_QA,#{0:000},{1:F2},{2:F2},High={3},ExpHigh={4},Low={5},ExpLow={6},,,,,{7}",
                    a.Idx,
                    a.UnityX,
                    a.UnityZ,
                    a.InWetHigh,
                    a.ExpectedHigh,
                    a.InWetLow,
                    a.ExpectedLow,
                    a.Passed ? "PASS" : "FAIL"));
            }

            for (int i = 0; i < ctx.StationDiffs.Count; i++)
            {
                StationDiff d = ctx.StationDiffs[i];
                sb.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "STATION,#{0:000},{1},{2:F1},{3:F1},{4:F1}->{5:F1},{6:F1}->{7:F1},{8:F1}->{9:F1},{10:F1}->{11:F1},,,{12}",
                    d.Idx,
                    EscapeCsv(d.Reach),
                    d.UnityX,
                    d.UnityZ,
                    d.OldHalfLeftHighU, d.NewHalfLeftHighU,
                    d.OldHalfRightHighU, d.NewHalfRightHighU,
                    d.OldHalfLeftLowU, d.NewHalfLeftLowU,
                    d.OldHalfRightLowU, d.NewHalfRightLowU,
                    d.Changed ? "CHANGED" : "UNCHANGED"));
            }

            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            return path;
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"{LogPrefix} Не вдалося записати CSV-лог у '{ExternalLogDir}': {ex.Message}");
            return "(не записано)";
        }
    }

    private static string EscapeCsv(string s)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        if (s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0)
        {
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
        return s;
    }

    // ========================================================================
    // CONSOLE REPORTING
    // ========================================================================
    private static void LogAlreadyApplied(string mode, PlanContext ctx, string csvPath)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== {LogPrefix} {mode}: ЧИСТА ЗУПИНКА (ІДЕМПОТЕНТНІСТЬ) ===");
        sb.AppendLine($"Асет '{CenterlineAssetPath}' уже містить пост-карвінговий SHA-256: {ctx.AssetCsvSha256Before}");
        sb.AppendLine($"Поточна назва CSV у асеті: '{ctx.AssetCsvNameBefore}'. Змін не виконувалось.");
        sb.AppendLine($"CSV-лог: {csvPath}");
        Debug.Log(sb.ToString());
    }

    private static void LogFailure(string header, PlanContext ctx, string csvPath)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== {LogPrefix} {header} ===");
        sb.AppendLine($"Помилок: {ctx.Errors.Count} | Попереджень: {ctx.Warnings.Count}");
        for (int i = 0; i < ctx.Errors.Count; i++)
        {
            sb.AppendLine($"  [ERR {i + 1}] {ctx.Errors[i]}");
        }
        for (int i = 0; i < ctx.Warnings.Count; i++)
        {
            sb.AppendLine($"  [WARN {i + 1}] {ctx.Warnings[i]}");
        }
        sb.AppendLine($"CSV-лог: {csvPath}");
        Debug.LogError(sb.ToString());
    }

    private static void LogReport(string header, PlanContext ctx, string csvPath, bool executed)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== {LogPrefix} {header} ===");
        sb.AppendLine($"Асет: {CenterlineAssetPath}");
        sb.AppendLine($"Попередні дані: {ctx.AssetCsvNameBefore} (SHA-256: {ctx.AssetCsvSha256Before})");
        sb.AppendLine($"Нові дані:      {TargetWetWidthsCsvName} (SHA-256: {ctx.PostCarveCsvSha256})");
        sb.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "Збіг координат X/Z (111 станцій): max|ΔX|={0:F4} u, max|ΔZ|={1:F4} u (допуск <= {2:F2} u)",
            ctx.MaxCoordDeltaX, ctx.MaxCoordDeltaZ, CoordMatchToleranceU));
        sb.AppendLine($"Змінилось станцій: {ctx.ChangedTotal} із {ExpectedStationCount} (Фаза 1 #043-#074: {ctx.ChangedPhase1}, поза Фазою 1: {ctx.ChangedOutsidePhase1})");
        sb.AppendLine($"Нульові ширини Фази 1 (#043-#074):");
        sb.AppendLine($"  • High: {ctx.Phase1ZeroHighBefore.Count} ({FormatIdxList(ctx.Phase1ZeroHighBefore)}) -> {ctx.Phase1ZeroHighAfter.Count} ({FormatIdxList(ctx.Phase1ZeroHighAfter)})");
        sb.AppendLine($"  • Low:  {ctx.Phase1ZeroLowBefore.Count} -> {ctx.Phase1ZeroLowAfter.Count} ({FormatIdxList(ctx.Phase1ZeroLowAfter)})");

        sb.AppendLine("--- QA SupiyHydrologyQuery (6 контрольних точок) ---");
        for (int i = 0; i < ctx.QueryChecks.Count; i++)
        {
            QueryCheckResult q = ctx.QueryChecks[i];
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "  [{0}] {1,-30} | axis={2,6:F1}u side={3,2} | hw(H/L)=({4,5:F1}/{5,4:F1})u | distWater(H/L)=({6,6:F1}/{7,6:F1})u | inWet(H/L)=({8}/{9})",
                q.Passed ? "PASS" : "FAIL",
                q.Spec.Label,
                q.DistToAxisU,
                q.SideSign,
                q.HalfWidthHighU,
                q.HalfWidthLowU,
                q.DistToWaterHighU,
                q.DistToWaterLowU,
                q.InWetHigh,
                q.InWetLow));
        }

        int axisHiTrue = 0;
        int axisLoTrue = 0;
        var axisLoFalse = new List<int>();
        for (int i = 0; i < ctx.AxisChecks.Count; i++)
        {
            if (ctx.AxisChecks[i].InWetHigh) axisHiTrue++;
            if (ctx.AxisChecks[i].InWetLow) axisLoTrue++;
            else axisLoFalse.Add(ctx.AxisChecks[i].Idx);
        }

        sb.AppendLine("--- QA осі центр-лінії Фази 1 (#043-#074, 32 станції) ---");
        sb.AppendLine($"  • High IsInWetCorridor=true: {axisHiTrue}/32 (очікується 32/32)");
        sb.AppendLine($"  • Low  IsInWetCorridor=true: {axisLoTrue}/32; false на: {FormatIdxList(axisLoFalse)} (очікується #072, #074)");

        if (ctx.Warnings.Count > 0)
        {
            sb.AppendLine("--- Попередження ---");
            for (int i = 0; i < ctx.Warnings.Count; i++)
            {
                sb.AppendLine($"  [WARN] {ctx.Warnings[i]}");
            }
        }

        sb.AppendLine($"CSV-лог: {csvPath}");
        if (executed)
        {
            sb.AppendLine("НАГАДУВАННЯ: SaveAssets / SaveScene навмисно НЕ викликалися. Перевірте результат і збережіть проєкт вручну (File > Save Project / Ctrl+S).");
        }
        sb.AppendLine("=========================================================================");
        Debug.Log(sb.ToString());
    }
}
