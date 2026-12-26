// ============================================================================
// D06C3_WaterMesh.cs — Supiy Water Mesh (Phase 1) & NavMesh Modifiers Tool
// Unity 6.6 (6000.6.12f1) | Editor-only tool (Stage D06-C3)
// ============================================================================
// SCOPE (Phase 1: stations #043..#074, s = 4300..7400 u):
//   1. Compute 8-connected HighWater wet zone on Terrain_Final_4097_Hydro
//      (level = SupiyHydrologyQuery.WaterLevelAt(High)) restricted to #043..#074
//      plus a 2-cell (8 u) bank tuck margin hidden under terrain via depth buffer.
//   2. Build chunked water meshes (256x256 u tiles, 4 u grid step, 32-bit
//      indices, separated cleanly across the Dam 1 T-1024 reach step #072->#073
//      so no vertical wall spans the dam), with soft end fade in UV.y / Color32.a
//      and gentle end dip into bed for SlobodaWater depth fade.
//   3. Save all chunk meshes as sub-assets inside ONE file:
//        Assets/Generated/Water/SupiyWater_Phase1.asset
//      Using existing Assets/Generated/Materials/Water.mat (Sloboda/Water
//      shader untouched). Create Supiy_Water root (0,0,0) with
//      SupiyWaterModeSwitch and chunk children (ZERO colliders).
//   4. Create Supiy_Water/NavMesh_NotWalkable with oriented
//      NavMeshModifierVolume (Not Walkable) along the carved channel where
//      water depth > 0.8 m (0.32 u), skipping +-18 u around Dam 1 T-1024
//      (1910.4, -982.9). Shallow floodplain (<= 0.8 m) stays walkable (ford).
//   5. Optional (separate dialog confirmation): expand Ground/NavMesh
//      (GO:1908145494) to center (900, 0, -375), size (800, 120, 850) — NO Bake.
//   6. Verify URP asset Depth Texture / Opaque Texture (read-only) and verify
//      all 1,279 objects (Church, Hata, Paddock, etc.) remain strictly outside
//      the water mesh.
//
// SAFETY GUARANTEES:
//   - Default mode is Dry Run (strictly read-only; writes CSV log outside repo).
//   - EXECUTE requires confirmation dialog, uses ONE Undo group with full
//     rollback (Undo.RevertAllDownToGroup + AssetDatabase.DeleteAsset) on error.
//   - NEVER calls SaveScene, SaveOpenScenes, SaveAssets, BuildNavMesh,
//     TerrainData.SetHeights, WorldBuilder, or modifies URP / Water.shader /
//     Terrain_Final_4097_Hydro.asset.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Usivka3D.Hydrology;
using Object = UnityEngine.Object;

public static class D06C3_WaterMesh
{
    private const string LogPrefix = "[D06C3_WaterMesh]";

    private const string MenuDryRun = "Usivka3D/D06-C3/1 Dry Run";
    private const string MenuExecute = "Usivka3D/D06-C3/2 EXECUTE";

    // Verified scene & asset paths
    private const string ExpectedScenePath = "Assets/Scenes/Usivka3D.unity";
    private const string HydroTerrainAssetPath = "Assets/Generated/Terrain_Final_4097_Hydro.asset";
    private const string HydroTerrainAssetGuid = "137ffea967fa3804e9e97645f5343d9b";
    private const string CenterlineAssetPath = "Assets/Resources/Hydrology/SupiyCenterline.asset";
    private const string WaterMaterialAssetPath = "Assets/Generated/Materials/Water.mat";
    private const string WaterMaterialAssetGuid = "64cd761845b8aab4eae7d5e34072e768";
    private const string WaterFolderPath = "Assets/Generated/Water";
    private const string WaterMeshAssetPath = "Assets/Generated/Water/SupiyWater_Phase1.asset";
    private const string WaterRootName = "Supiy_Water";
    private const string NavNotWalkableName = "NavMesh_NotWalkable";

    private const string ObjectInventoryCsvPath = @"E:\Usivka3D\D06_C1_Object_Margins_PostCarve.csv";
    private const string ExpectedObjectInventoryCsvSha256 = "35C0585B52DCC7FCC9B11FB7D24E0AB9CFE94A400B1E5161B185508F89DA5366";
    private const string ExternalLogDir = @"E:\Usivka3D\D05A_Logs";
    private const string LogFilePrefix = "D06C3_";

    // Scene GO invariants
    private const ulong ExpectedTerrainGoId = 1742740867UL;
    private const string ExpectedTerrainPath = "Ground/Terrain";
    private static readonly Vector3 ExpectedTerrainPos = new Vector3(-4100.0f, -12.0f, -4100.0f);
    private static readonly Vector3 ExpectedTerrainSize = new Vector3(8200.0f, 32.0f, 8200.0f);
    private const int ExpectedHeightmapRes = 4097;

    private const ulong ExpectedNavMeshGoId = 1908145494UL;
    private const string ExpectedNavMeshPath = "Ground/NavMesh";
    private static readonly Vector3 NavMeshExpandedCenter = new Vector3(900.0f, 0.0f, -375.0f);
    private static readonly Vector3 NavMeshExpandedSize = new Vector3(800.0f, 120.0f, 850.0f);

    // Phase 1 water parameters (#043..#074)
    private const int Phase1StartStation = 43;
    private const int Phase1EndStation = 74;
    private const float Phase1StartS = 4300.0f;
    private const float Phase1EndS = 7400.0f;
    private const float FloodCorridorRadiusU = 800.0f;
    private const float GridStepU = 4.0f;
    private const float ChunkSizeU = 256.0f;
    private const int BankDilateCells = 2; // +8 u tucked cleanly under bank via depth buffer
    private const float EndFadeLengthU = 120.0f;
    private const float EndDipLengthU = 32.0f;
    private const float ExpectedLowOffsetU = -0.28f; // -0.70 m exact across #043..#074

    // NavMeshModifierVolume parameters (carved deep channel only)
    private const float DeepWaterThresholdM = 0.80f;
    private const float DeepWaterThresholdU = DeepWaterThresholdM * 0.40f; // 0.32 u
    private const float Dam1X = 1910.4f;
    private const float Dam1Z = -982.9f;
    private const float Dam1SkipRadiusU = 18.0f;
    private const float NavBoxTargetStepU = 25.0f;
    private const float NavBoxHeightU = 6.0f;

    private const int ExpectedObjectCount = 1279;
    private const float VecTol = 0.01f;

    private sealed class ChunkBuildData
    {
        public string Name;
        public int ChunkX;
        public int ChunkZ;
        public int ReachGroup; // 0 = R2 (upstream of Dam 1), 1 = R3 (downstream of Dam 1)
        public readonly List<Vector3> Vertices = new List<Vector3>();
        public readonly List<Vector3> Normals = new List<Vector3>();
        public readonly List<Vector2> Uvs = new List<Vector2>();
        public readonly List<Color32> Colors = new List<Color32>();
        public readonly List<int> Triangles = new List<int>();
    }

    private readonly struct NavVolumeSpec
    {
        public readonly string Name;
        public readonly Vector3 WorldCenter;
        public readonly float YawDeg;
        public readonly Vector3 Size;
        public readonly float MaxDepthM;

        public NavVolumeSpec(string name, Vector3 worldCenter, float yawDeg, Vector3 size, float maxDepthM)
        {
            Name = name;
            WorldCenter = worldCenter;
            YawDeg = yawDeg;
            Size = size;
            MaxDepthM = maxDepthM;
        }
    }

    private sealed class PlanContext
    {
        public Scene ActiveScene;
        public Terrain Terrain;
        public TerrainCollider TerrainCollider;
        public TerrainData HydroData;
        public SupiyCenterline Centerline;
        public Material WaterMaterial;
        public NavMeshSurface NavMeshSurface;

        // URP read-only audit
        public string UrpAssetName;
        public bool UrpDepthTextureOn;
        public bool UrpOpaqueTextureOn;

        // Grid & masks
        public float XMin;
        public float ZMin;
        public int Nx;
        public int Nz;
        public int WetCellCount;
        public int DilatedCellCount;
        public bool[,] WetMask;
        public bool[,] DilatedMask;

        // Built geometry plans (in-memory during Dry Run)
        public readonly List<ChunkBuildData> Chunks = new List<ChunkBuildData>();
        public int TotalVertices;
        public int TotalTriangles;
        public float MinWaterY = float.PositiveInfinity;
        public float MaxWaterY = float.NegativeInfinity;
        public double EstBinaryBytes;
        public double EstYamlBytes;
        public double MeasuredLowDeltaMeanU;

        // NavMeshModifierVolume plans
        public readonly List<NavVolumeSpec> NavVolumes = new List<NavVolumeSpec>();

        // Dry-land verification (1,279 objects + key village buildings)
        public int CheckedObjectCount;
        public int ObjectsInWetCount;
        public int ObjectsInDilatedCount;
        public int KeyBuildingsChecked;
        public int KeyBuildingsInWater;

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
                ? "DRY RUN ЗУПИНЕНО (ІДЕМПОТЕНТНІСТЬ — Supiy_Water І SupiyWater_Phase1.asset УЖЕ ІСНУЮТЬ)"
                : "DRY RUN ЗУПИНЕНО (ПОМИЛКИ ПЕРЕДПЕРЕВІРКИ)";
            LogFailure(header, ctx);
            return;
        }

        string csvPath = WriteCsvLog("DryRun", ctx, executed: false, expandedNavMesh: false);
        LogReport("DRY RUN PASS (ЗМІН У СЦЕНІ ТА ASSETS НЕ ВИКОНУВАЛОСЬ)", ctx, csvPath, executed: false, expandedNavMesh: false);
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
                ? "EXECUTE ЗУПИНЕНО (ІДЕМПОТЕНТНІСТЬ — Supiy_Water І SupiyWater_Phase1.asset УЖЕ ІСНУЮТЬ)"
                : "EXECUTE ЗУПИНЕНО (ПОМИЛКИ ПЕРЕДПЕРЕВІРКИ)";
            LogFailure(header, ctx);
            return;
        }

        double estYamlMb = ctx.EstYamlBytes / (1024.0 * 1024.0);
        string lfsNote = estYamlMb > 10.0
            ? "\nУВАГА: оцінений розмір > 10 МБ — рекомендується додати LFS-правило в .gitattributes ДО виконання!"
            : "\nОцінений розмір < 10 МБ (LFS не обов'язковий, але допустимий).";

        string confirmMsg =
            "Виконати D06-C3 (меш води Супою Фаза 1 + NavMeshModifierVolume)?\n\n" +
            $"1) Асет мешів: {WaterMeshAssetPath}\n" +
            $"   - Чанків (256x256 u, крок 4 u): {ctx.Chunks.Count}\n" +
            $"   - Вершин: {ctx.TotalVertices:N0} | Трикутників: {ctx.TotalTriangles:N0}\n" +
            $"   - Діапазон Y (HighWater): [{ctx.MinWaterY:F3} .. {ctx.MaxWaterY:F3}] u (Low offset = {ExpectedLowOffsetU:F2} u)\n" +
            $"   - Оцінка розміру .asset (Force Text YAML): ~{estYamlMb:F2} МБ{lfsNote}\n" +
            $"2) Об'єкт сцени: {WaterRootName} (0,0,0) + SupiyWaterModeSwitch + чанки без колайдерів\n" +
            $"   - Матеріал: {WaterMaterialAssetPath} (шейдер Sloboda/Water без змін)\n" +
            $"3) {WaterRootName}/{NavNotWalkableName}: {ctx.NavVolumes.Count} NavMeshModifierVolume (глибина > 0.8 м, T-1024 ±18 u прохідна)\n" +
            $"4) Перевірка суші: {ctx.ObjectsInWetCount}/{ctx.CheckedObjectCount} об'єктів у воді (Church, хати, Paddock сухі).\n\n" +
            "SaveScene, SaveAssets, NavMesh Bake та зміни URP/Terrain НЕ виконуються.";

        if (!EditorUtility.DisplayDialog("D06-C3 EXECUTE — Підтвердження", confirmMsg, "Виконати EXECUTE", "Скасувати"))
        {
            Debug.Log($"{LogPrefix} EXECUTE скасовано користувачем.");
            return;
        }

        // Separate confirmation for optional Ground/NavMesh bounding-box expansion (NO Bake!)
        bool expandNavMesh = false;
        if (ctx.NavMeshSurface != null)
        {
            string navMsg =
                "Додатково розширити Ground/NavMesh (GO:1908145494) для маршруту NPC до причалу?\n\n" +
                $"Поточні: center={FmtVec3(ctx.NavMeshSurface.center)}, size={FmtVec3(ctx.NavMeshSurface.size)}\n" +
                $"Нові   : center={FmtVec3(NavMeshExpandedCenter)}, size={FmtVec3(NavMeshExpandedSize)}\n\n" +
                "Bake NavMesh НЕ запускатиметься (тільки оновлення bounding box).";
            expandNavMesh = EditorUtility.DisplayDialog(
                "D06-C3 — Додаткове розширення Ground/NavMesh",
                navMsg,
                "Так, розширити NavMesh",
                "Ні, залишити без змін");
        }

        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName("D06-C3 Supiy Water Mesh & NavMesh Modifiers");
        int undoGroup = Undo.GetCurrentGroup();

        bool createdWaterFolder = false;
        bool createdWaterAsset = false;
        bool ok = false;

        try
        {
            // Step 1: Ensure Assets/Generated/Water folder & save single multi-subasset Mesh file
            if (!AssetDatabase.IsValidFolder(WaterFolderPath))
            {
                string guid = AssetDatabase.CreateFolder("Assets/Generated", "Water");
                if (string.IsNullOrEmpty(guid))
                {
                    throw new InvalidOperationException($"Не вдалося створити папку '{WaterFolderPath}'.");
                }
                createdWaterFolder = true;
            }

            var createdMeshes = new List<Mesh>(ctx.Chunks.Count);
            for (int i = 0; i < ctx.Chunks.Count; i++)
            {
                Mesh m = BuildUnityMesh(ctx.Chunks[i]);
                createdMeshes.Add(m);
                if (i == 0)
                {
                    AssetDatabase.CreateAsset(m, WaterMeshAssetPath);
                    createdWaterAsset = true;
                }
                else
                {
                    AssetDatabase.AddObjectToAsset(m, WaterMeshAssetPath);
                }
            }

            // Step 2: Create Supiy_Water root (0,0,0) with SupiyWaterModeSwitch
            GameObject waterRoot = new GameObject(WaterRootName);
            Undo.RegisterCreatedObjectUndo(waterRoot, "D06-C3 Create Supiy_Water");
            waterRoot.transform.position = Vector3.zero;
            waterRoot.transform.rotation = Quaternion.identity;
            waterRoot.transform.localScale = Vector3.one;
            waterRoot.AddComponent<SupiyWaterModeSwitch>();

            // Step 3: Create chunk children (MeshFilter + MeshRenderer, ZERO colliders)
            for (int i = 0; i < ctx.Chunks.Count; i++)
            {
                GameObject chunkGo = new GameObject(ctx.Chunks[i].Name);
                chunkGo.transform.SetParent(waterRoot.transform, false);
                chunkGo.transform.localPosition = Vector3.zero;
                chunkGo.transform.localRotation = Quaternion.identity;
                chunkGo.transform.localScale = Vector3.one;

                MeshFilter mf = chunkGo.AddComponent<MeshFilter>();
                mf.sharedMesh = createdMeshes[i];

                MeshRenderer mr = chunkGo.AddComponent<MeshRenderer>();
                mr.sharedMaterial = ctx.WaterMaterial;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = true;
            }

            // Step 4: Create Supiy_Water/NavMesh_NotWalkable with oriented NavMeshModifierVolumes
            int notWalkableArea = NavMesh.GetAreaFromName("Not Walkable");
            if (notWalkableArea < 0) notWalkableArea = 1;

            GameObject navRoot = new GameObject(NavNotWalkableName);
            navRoot.transform.SetParent(waterRoot.transform, false);
            navRoot.transform.localPosition = Vector3.zero;
            navRoot.transform.localRotation = Quaternion.identity;
            navRoot.transform.localScale = Vector3.one;

            for (int i = 0; i < ctx.NavVolumes.Count; i++)
            {
                NavVolumeSpec v = ctx.NavVolumes[i];
                GameObject vGo = new GameObject(v.Name);
                vGo.transform.SetParent(navRoot.transform, false);
                vGo.transform.position = v.WorldCenter;
                vGo.transform.rotation = Quaternion.Euler(0f, v.YawDeg, 0f);
                vGo.transform.localScale = Vector3.one;

                NavMeshModifierVolume vol = vGo.AddComponent<NavMeshModifierVolume>();
                vol.center = Vector3.zero;
                vol.size = v.Size;
                vol.area = notWalkableArea;
            }

            // Step 5: Optional Ground/NavMesh bounding-box expansion (NO Bake!)
            if (expandNavMesh && ctx.NavMeshSurface != null)
            {
                SerializedObject navSo = new SerializedObject(ctx.NavMeshSurface);
                navSo.Update();
                navSo.FindProperty("m_Center").vector3Value = NavMeshExpandedCenter;
                navSo.FindProperty("m_Size").vector3Value = NavMeshExpandedSize;
                navSo.ApplyModifiedProperties();
            }

            // Step 6: Post-execution verification BEFORE collapsing Undo
            List<string> postErrors = RunPostExecutionChecks(ctx, waterRoot, createdMeshes.Count, expandNavMesh);
            if (postErrors.Count > 0)
            {
                RollbackExecute(undoGroup, createdWaterAsset, createdWaterFolder);
                string rbCsv = WriteCsvLog("Rollback", ctx, executed: false, expandedNavMesh: false);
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
            string csvPath = WriteCsvLog("Execute", ctx, executed: true, expandedNavMesh: expandNavMesh);
            LogReport(
                "EXECUTE PASS (СЦЕНУ І АСЕТИ НЕ ЗБЕРЕЖЕНО АВТОМАТИЧНО — ПЕРЕВІР У SCENE VIEW І ЗБЕРЕЖИ ВРУЧНУ)",
                ctx,
                csvPath,
                executed: true,
                expandedNavMesh: expandNavMesh);
        }
        catch (Exception ex)
        {
            RollbackExecute(undoGroup, createdWaterAsset, createdWaterFolder);
            string rbCsv = WriteCsvLog("Rollback", ctx, executed: false, expandedNavMesh: false);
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

    private static void RollbackExecute(int undoGroup, bool createdWaterAsset, bool createdWaterFolder)
    {
        Undo.RevertAllDownToGroup(undoGroup);

        if (createdWaterAsset && AssetDatabase.LoadMainAssetAtPath(WaterMeshAssetPath) != null)
        {
            AssetDatabase.DeleteAsset(WaterMeshAssetPath);
        }

        if (createdWaterFolder && IsAssetFolderEmpty(WaterFolderPath))
        {
            AssetDatabase.DeleteAsset(WaterFolderPath);
        }
    }

    // ========================================================================
    // PRE-CHECK & IN-MEMORY BUILD (STRICTLY READ-ONLY)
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

        // 3. Idempotency check (Supiy_Water GO & SupiyWater_Phase1.asset)
        bool rootExists = FindRootGameObject(ctx.ActiveScene, WaterRootName) != null;
        bool assetExists = AssetDatabase.LoadMainAssetAtPath(WaterMeshAssetPath) != null;
        if (rootExists && assetExists)
        {
            ctx.AlreadyApplied = true;
            return ctx;
        }
        if (rootExists || assetExists)
        {
            ctx.Errors.Add($"Частковий стан D06-C3: Supiy_Water існує={rootExists}, '{WaterMeshAssetPath}' існує={assetExists}. Прибери частковий стан перед запуском.");
            return ctx;
        }

        // 4. Build scene GO ID map
        Dictionary<ulong, GameObject> byGoId = BuildSceneGoIdMap(ctx.ActiveScene, ctx.Errors);
        if (ctx.Errors.Count > 0)
        {
            return ctx;
        }

        // 5. Verify Terrain == Terrain_Final_4097_Hydro.asset
        ValidateHydroTerrain(byGoId, ctx);

        // 6. Verify SupiyCenterline.asset, Water.mat, Ground/NavMesh, and URP asset
        ValidateAssetsAndUrp(byGoId, ctx);

        if (ctx.Errors.Count > 0)
        {
            return ctx;
        }

        // 7. Compute 8-connected wet zone, 256x256u chunks, NavMeshModifierVolumes, and 1,279-object check
        try
        {
            SupiyHydrologyQuery.SetCenterlineOverride(ctx.Centerline);
            BuildWaterChunksInMemory(ctx);
            BuildNavVolumesInMemory(ctx);
            VerifyDryLandForAllObjects(byGoId, ctx);
        }
        finally
        {
            SupiyHydrologyQuery.ClearCache();
        }

        ctx.Passed = ctx.Errors.Count == 0 && !ctx.AlreadyApplied;
        return ctx;
    }

    private static void ValidateHydroTerrain(Dictionary<ulong, GameObject> byGoId, PlanContext ctx)
    {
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

        Terrain t = terrainGo.GetComponent<Terrain>();
        TerrainCollider tc = terrainGo.GetComponent<TerrainCollider>();
        if (t == null || tc == null || t.terrainData == null || tc.terrainData == null)
        {
            ctx.Errors.Add("Ground/Terrain не має Terrain, TerrainCollider або TerrainData.");
            return;
        }

        if (t.terrainData != tc.terrainData)
        {
            ctx.Errors.Add("Terrain.terrainData != TerrainCollider.terrainData.");
            return;
        }

        string tdPath = AssetDatabase.GetAssetPath(t.terrainData);
        string tdGuid = AssetDatabase.AssetPathToGUID(tdPath);
        if (!string.Equals(tdPath, HydroTerrainAssetPath, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(tdGuid, HydroTerrainAssetGuid, StringComparison.OrdinalIgnoreCase))
        {
            ctx.Errors.Add($"Terrain у сцені = '{tdPath}' (GUID {tdGuid}), очікується Hydro-копія '{HydroTerrainAssetPath}' (GUID {HydroTerrainAssetGuid}).");
            return;
        }

        if (!ApproxVec3(t.transform.position, ExpectedTerrainPos, VecTol) ||
            !ApproxVec3(t.terrainData.size, ExpectedTerrainSize, VecTol) ||
            t.terrainData.heightmapResolution != ExpectedHeightmapRes)
        {
            ctx.Errors.Add("Параметри Terrain_Final_4097_Hydro (position/size/resolution) не відповідають еталону.");
            return;
        }

        ctx.Terrain = t;
        ctx.TerrainCollider = tc;
        ctx.HydroData = t.terrainData;
    }

    private static void ValidateAssetsAndUrp(Dictionary<ulong, GameObject> byGoId, PlanContext ctx)
    {
        // SupiyCenterline.asset
        SupiyCenterline cl = AssetDatabase.LoadAssetAtPath<SupiyCenterline>(CenterlineAssetPath);
        if (cl == null || cl.StationCount != 111)
        {
            ctx.Errors.Add($"Не знайдено валідний '{CenterlineAssetPath}' (очікується 111 станцій).");
            return;
        }

        double sumDelta = 0.0;
        int cnt = 0;
        for (int i = Phase1StartStation; i <= Phase1EndStation; i++)
        {
            SupiyCenterlineStation st = cl.GetStation(i);
            sumDelta += (st.yWaterLow - st.yWaterHigh);
            cnt++;
        }
        ctx.MeasuredLowDeltaMeanU = sumDelta / cnt;
        ctx.Centerline = cl;

        // Water.mat (read-only)
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(WaterMaterialAssetPath);
        string matGuid = AssetDatabase.AssetPathToGUID(WaterMaterialAssetPath);
        if (mat == null || !string.Equals(matGuid, WaterMaterialAssetGuid, StringComparison.OrdinalIgnoreCase))
        {
            ctx.Errors.Add($"Не знайдено '{WaterMaterialAssetPath}' (GUID {WaterMaterialAssetGuid}).");
            return;
        }
        if (mat.shader == null || !string.Equals(mat.shader.name, "Sloboda/Water", StringComparison.Ordinal))
        {
            ctx.Errors.Add($"Water.mat має шейдер '{(mat.shader != null ? mat.shader.name : "null")}', очікується 'Sloboda/Water'.");
            return;
        }
        ctx.WaterMaterial = mat;

        // Ground/NavMesh (optional expansion)
        if (byGoId.TryGetValue(ExpectedNavMeshGoId, out GameObject navGo) &&
            string.Equals(GetHierarchyPath(navGo.transform), ExpectedNavMeshPath, StringComparison.Ordinal))
        {
            ctx.NavMeshSurface = navGo.GetComponent<NavMeshSurface>();
        }
        else
        {
            ctx.Warnings.Add($"Не знайдено {ExpectedNavMeshPath} (GO:{ExpectedNavMeshGoId}); додаткове розширення NavMesh недоступне.");
        }

        // URP read-only audit (Depth Texture & Opaque Texture)
        UniversalRenderPipelineAsset urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset
            ?? QualitySettings.renderPipeline as UniversalRenderPipelineAsset;
        if (urp == null)
        {
            ctx.Errors.Add(
                "Активний URP Asset (UniversalRenderPipelineAsset) не знайдено в GraphicsSettings/QualitySettings. " +
                "Інструкція: Edit -> Project Settings -> Graphics -> Scriptable Render Pipeline Settings -> признач PC_RPAsset.");
            return;
        }

        ctx.UrpAssetName = urp.name;
        ctx.UrpDepthTextureOn = urp.supportsCameraDepthTexture;
        ctx.UrpOpaqueTextureOn = urp.supportsCameraOpaqueTexture;

        if (!ctx.UrpDepthTextureOn)
        {
            ctx.Errors.Add(
                $"URP '{urp.name}': Depth Texture ВИМКНЕНО! Шейдер Sloboda/Water потребує _CameraDepthTexture (SampleSceneDepth). " +
                $"Інструкція: відкрий '{AssetDatabase.GetAssetPath(urp)}' в Inspector -> General -> увімкни 'Depth Texture'.");
        }
        if (!ctx.UrpOpaqueTextureOn)
        {
            ctx.Errors.Add(
                $"URP '{urp.name}': Opaque Texture ВИМКНЕНО! " +
                $"Інструкція: відкрий '{AssetDatabase.GetAssetPath(urp)}' в Inspector -> General -> увімкни 'Opaque Texture'.");
        }
    }

    private static void BuildWaterChunksInMemory(PlanContext ctx)
    {
        SupiyCenterline cl = ctx.Centerline;
        float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
        float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
        for (int i = Phase1StartStation; i <= Phase1EndStation; i++)
        {
            SupiyCenterlineStation st = cl.GetStation(i);
            if (st.unityX < minX) minX = st.unityX;
            if (st.unityX > maxX) maxX = st.unityX;
            if (st.unityZ < minZ) minZ = st.unityZ;
            if (st.unityZ > maxZ) maxZ = st.unityZ;
        }

        ctx.XMin = Mathf.Floor((minX - 450.0f) / GridStepU) * GridStepU;
        float xMax = Mathf.Ceil((maxX + 450.0f) / GridStepU) * GridStepU;
        ctx.ZMin = Mathf.Floor((minZ - 450.0f) / GridStepU) * GridStepU;
        float zMax = Mathf.Ceil((maxZ + 450.0f) / GridStepU) * GridStepU;

        ctx.Nx = Mathf.RoundToInt((xMax - ctx.XMin) / GridStepU) + 1;
        ctx.Nz = Mathf.RoundToInt((zMax - ctx.ZMin) / GridStepU) + 1;

        float[,] waterYGrid = new float[ctx.Nz, ctx.Nx];
        float[,] sGrid = new float[ctx.Nz, ctx.Nx];
        float[,] terYGrid = new float[ctx.Nz, ctx.Nx];
        byte[,] reachGrid = new byte[ctx.Nz, ctx.Nx]; // 0 = R2, 1 = R3
        bool[,] cand = new bool[ctx.Nz, ctx.Nx];

        // Project 4u grid onto #040..#077 (margin around #043..#074 so s is exact at endpoints)
        int segA = Mathf.Max(0, Phase1StartStation - 3);
        int segB = Mathf.Min(cl.StationCount - 2, Phase1EndStation + 3);
        float maxDistSq = FloodCorridorRadiusU * FloodCorridorRadiusU;

        for (int rz = 0; rz < ctx.Nz; rz++)
        {
            float wz = ctx.ZMin + rz * GridStepU;
            for (int rx = 0; rx < ctx.Nx; rx++)
            {
                float wx = ctx.XMin + rx * GridStepU;
                float bestD2 = float.PositiveInfinity;
                float bestS = 0f;
                float bestY = 0f;
                byte bestReach = 0;

                for (int i = segA; i <= segB; i++)
                {
                    SupiyCenterlineStation a = cl.GetStation(i);
                    SupiyCenterlineStation b = cl.GetStation(i + 1);
                    float abx = b.unityX - a.unityX;
                    float abz = b.unityZ - a.unityZ;
                    float l2 = abx * abx + abz * abz;
                    float t = l2 > 1e-8f ? Mathf.Clamp01(((wx - a.unityX) * abx + (wz - a.unityZ) * abz) / l2) : 0f;
                    float cx = a.unityX + abx * t;
                    float cz = a.unityZ + abz * t;
                    float dx = wx - cx;
                    float dz = wz - cz;
                    float d2 = dx * dx + dz * dz;
                    if (d2 < bestD2)
                    {
                        bestD2 = d2;
                        bestS = a.sU + (b.sU - a.sU) * t;
                        bool diffReach = !string.Equals(a.reach, b.reach, StringComparison.Ordinal);
                        if (diffReach)
                        {
                            bestY = t < 0.5f ? a.yWaterHigh : b.yWaterHigh;
                            bestReach = (t < 0.5f ? a.reach : b.reach).StartsWith("R3", StringComparison.Ordinal) ? (byte)1 : (byte)0;
                        }
                        else
                        {
                            bestY = Mathf.Lerp(a.yWaterHigh, b.yWaterHigh, t);
                            bestReach = a.reach.StartsWith("R3", StringComparison.Ordinal) ? (byte)1 : (byte)0;
                        }
                    }
                }

                sGrid[rz, rx] = bestS;
                waterYGrid[rz, rx] = bestY;
                reachGrid[rz, rx] = bestReach;

                if (bestD2 <= maxDistSq && bestS >= Phase1StartS && bestS <= Phase1EndS)
                {
                    float ty = SampleTerrainWorldY(ctx.Terrain, wx, wz);
                    terYGrid[rz, rx] = ty;
                    // Cross-check with SupiyHydrologyQuery.WaterLevelAt(High)
                    float qY = SupiyHydrologyQuery.WaterLevelAt(new Vector3(wx, 0f, wz), HydrologyMode.HistoricalHighWater);
                    if (!float.IsNaN(qY))
                    {
                        waterYGrid[rz, rx] = qY;
                    }
                    if (ty <= waterYGrid[rz, rx])
                    {
                        cand[rz, rx] = true;
                    }
                }
            }
        }

        // 8-connected flood-fill seeded along centerline #043..#074
        bool[,] wet = new bool[ctx.Nz, ctx.Nx];
        var q = new Queue<int>(32768);

        for (int i = Phase1StartStation; i < Phase1EndStation; i++)
        {
            SupiyCenterlineStation a = cl.GetStation(i);
            SupiyCenterlineStation b = cl.GetStation(i + 1);
            for (int k = 0; k < 5; k++)
            {
                float t = k / 5.0f;
                float sx = Mathf.Lerp(a.unityX, b.unityX, t);
                float sz = Mathf.Lerp(a.unityZ, b.unityZ, t);
                int cx = Mathf.RoundToInt((sx - ctx.XMin) / GridStepU);
                int cz = Mathf.RoundToInt((sz - ctx.ZMin) / GridStepU);
                for (int dz = -3; dz <= 3; dz++)
                {
                    for (int dx = -3; dx <= 3; dx++)
                    {
                        int rz = cz + dz;
                        int rx = cx + dx;
                        if (rz >= 0 && rz < ctx.Nz && rx >= 0 && rx < ctx.Nx && cand[rz, rx] && !wet[rz, rx])
                        {
                            wet[rz, rx] = true;
                            q.Enqueue((rz << 16) | rx);
                        }
                    }
                }
            }
        }

        int[] dr8 = { -1, -1, -1, 0, 0, 1, 1, 1 };
        int[] dc8 = { -1, 0, 1, -1, 1, -1, 0, 1 };
        while (q.Count > 0)
        {
            int packed = q.Dequeue();
            int r = packed >> 16;
            int c = packed & 0xFFFF;
            for (int d = 0; d < 8; d++)
            {
                int nr = r + dr8[d];
                int nc = c + dc8[d];
                if (nr >= 0 && nr < ctx.Nz && nc >= 0 && nc < ctx.Nx && cand[nr, nc] && !wet[nr, nc])
                {
                    wet[nr, nc] = true;
                    q.Enqueue((nr << 16) | nc);
                }
            }
        }

        int wetCount = 0;
        for (int r = 0; r < ctx.Nz; r++)
            for (int c = 0; c < ctx.Nx; c++)
                if (wet[r, c]) wetCount++;
        ctx.WetMask = wet;
        ctx.WetCellCount = wetCount;

        // Dilate wet mask by BankDilateCells (2 cells = 8 u tucked under terrain banks)
        bool[,] dil = (bool[,])wet.Clone();
        for (int pass = 0; pass < BankDilateCells; pass++)
        {
            bool[,] next = (bool[,])dil.Clone();
            for (int r = 0; r < ctx.Nz; r++)
            {
                for (int c = 0; c < ctx.Nx; c++)
                {
                    if (!dil[r, c]) continue;
                    for (int d = 0; d < 8; d++)
                    {
                        int nr = r + dr8[d];
                        int nc = c + dc8[d];
                        if (nr >= 0 && nr < ctx.Nz && nc >= 0 && nc < ctx.Nx)
                        {
                            next[nr, nc] = true;
                        }
                    }
                }
            }
            dil = next;
        }

        int dilCount = 0;
        for (int r = 0; r < ctx.Nz; r++)
            for (int c = 0; c < ctx.Nx; c++)
                if (dil[r, c]) dilCount++;
        ctx.DilatedMask = dil;
        ctx.DilatedCellCount = dilCount;

        // Sample terrainY for newly dilated edge cells so soft-end dip works cleanly
        for (int r = 0; r < ctx.Nz; r++)
        {
            float wz = ctx.ZMin + r * GridStepU;
            for (int c = 0; c < ctx.Nx; c++)
            {
                if (dil[r, c] && !cand[r, c])
                {
                    float wx = ctx.XMin + c * GridStepU;
                    terYGrid[r, c] = SampleTerrainWorldY(ctx.Terrain, wx, wz);
                    float qY = SupiyHydrologyQuery.WaterLevelAt(new Vector3(wx, 0f, wz), HydrologyMode.HistoricalHighWater);
                    if (!float.IsNaN(qY))
                    {
                        waterYGrid[r, c] = qY;
                    }
                }
            }
        }

        // Partition into 256x256 u chunks split cleanly by reach (R2 vs R3) so no quad bridges Dam 1 step
        var chunkMap = new Dictionary<long, ChunkBuildData>();
        var chunkVertIndex = new Dictionary<long, Dictionary<int, int>>();

        for (int r = 0; r < ctx.Nz - 1; r++)
        {
            for (int c = 0; c < ctx.Nx - 1; c++)
            {
                if (!(dil[r, c] || dil[r, c + 1] || dil[r + 1, c] || dil[r + 1, c + 1]))
                {
                    continue;
                }

                // Skip quads that straddle the Dam 1 vertical reach step (R2 <-> R3)
                byte rg0 = reachGrid[r, c];
                if (reachGrid[r, c + 1] != rg0 || reachGrid[r + 1, c] != rg0 || reachGrid[r + 1, c + 1] != rg0)
                {
                    continue;
                }

                float midX = ctx.XMin + (c + 0.5f) * GridStepU;
                float midZ = ctx.ZMin + (r + 0.5f) * GridStepU;
                int cxId = Mathf.FloorToInt(midX / ChunkSizeU);
                int czId = Mathf.FloorToInt(midZ / ChunkSizeU);

                long key = (((long)rg0) << 40) | (((long)(cxId + 1024)) << 20) | (uint)(czId + 1024);
                if (!chunkMap.TryGetValue(key, out ChunkBuildData chunk))
                {
                    string reachTag = rg0 == 0 ? "R2" : "R3";
                    chunk = new ChunkBuildData
                    {
                        Name = $"SupiyWater_{reachTag}_C{cxId}_{czId}",
                        ChunkX = cxId,
                        ChunkZ = czId,
                        ReachGroup = rg0
                    };
                    chunkMap[key] = chunk;
                    chunkVertIndex[key] = new Dictionary<int, int>();
                }

                Dictionary<int, int> vmap = chunkVertIndex[key];
                int v00 = GetOrAddVertex(chunk, vmap, r, c, ctx, waterYGrid, terYGrid, sGrid);
                int v10 = GetOrAddVertex(chunk, vmap, r, c + 1, ctx, waterYGrid, terYGrid, sGrid);
                int v01 = GetOrAddVertex(chunk, vmap, r + 1, c, ctx, waterYGrid, terYGrid, sGrid);
                int v11 = GetOrAddVertex(chunk, vmap, r + 1, c + 1, ctx, waterYGrid, terYGrid, sGrid);

                // CCW winding facing +Y (upward)
                chunk.Triangles.Add(v00);
                chunk.Triangles.Add(v01);
                chunk.Triangles.Add(v11);

                chunk.Triangles.Add(v00);
                chunk.Triangles.Add(v11);
                chunk.Triangles.Add(v10);
            }
        }

        ctx.Chunks.Clear();
        ctx.Chunks.AddRange(chunkMap.Values);
        ctx.Chunks.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));

        ctx.TotalVertices = 0;
        ctx.TotalTriangles = 0;
        for (int i = 0; i < ctx.Chunks.Count; i++)
        {
            ctx.TotalVertices += ctx.Chunks[i].Vertices.Count;
            ctx.TotalTriangles += ctx.Chunks[i].Triangles.Count / 3;
        }

        // Pos(12) + Norm(12) + UV(8) + Color32(4) = 36 B/vert; UInt32 tri = 12 B/tri
        ctx.EstBinaryBytes = ctx.TotalVertices * 36.0 + ctx.TotalTriangles * 12.0;
        // Force Text YAML encodes binary buffers in hex (~2x) plus YAML overhead
        ctx.EstYamlBytes = ctx.EstBinaryBytes * 2.05 + ctx.Chunks.Count * 1024.0;

        if (ctx.Chunks.Count == 0 || ctx.TotalTriangles == 0)
        {
            ctx.Errors.Add("Не згенеровано жодного водного чанка на ділянці #043..#074.");
        }
    }

    private static int GetOrAddVertex(
        ChunkBuildData chunk,
        Dictionary<int, int> vmap,
        int r,
        int c,
        PlanContext ctx,
        float[,] waterYGrid,
        float[,] terYGrid,
        float[,] sGrid)
    {
        int key = (r << 16) | c;
        if (vmap.TryGetValue(key, out int existing))
        {
            return existing;
        }

        float wx = ctx.XMin + c * GridStepU;
        float wz = ctx.ZMin + r * GridStepU;
        float wy = waterYGrid[r, c];
        float s = sGrid[r, c];

        // Soft end fade factor in UV.y and Color32.a (ramps 0 -> 1 over 120 u at Phase 1 ends)
        float fadeStart = Mathf.Clamp01((s - Phase1StartS) / EndFadeLengthU);
        float fadeEnd = Mathf.Clamp01((Phase1EndS - s) / EndFadeLengthU);
        float endFade = Mathf.Min(fadeStart, fadeEnd);

        // Gentle vertical tuck at outer 32 u of Phase 1 endpoints so SlobodaWater depth fade
        // (saturate(depth * 12)) seamlessly hides ends into terrain without modifying shader
        float dipStart = Mathf.Clamp01((s - Phase1StartS) / EndDipLengthU);
        float dipEnd = Mathf.Clamp01((Phase1EndS - s) / EndDipLengthU);
        float endKeep = Mathf.Min(dipStart, dipEnd);
        if (endKeep < 1.0f)
        {
            float tuckedY = Mathf.Min(wy, terYGrid[r, c] - 0.05f);
            wy = Mathf.Lerp(tuckedY, wy, endKeep);
        }

        if (wy < ctx.MinWaterY) ctx.MinWaterY = wy;
        if (wy > ctx.MaxWaterY) ctx.MaxWaterY = wy;

        int idx = chunk.Vertices.Count;
        chunk.Vertices.Add(new Vector3(wx, wy, wz));
        chunk.Normals.Add(Vector3.up);
        chunk.Uvs.Add(new Vector2(wx * 0.03125f, endFade));
        byte alphaByte = (byte)Mathf.RoundToInt(endFade * 255.0f);
        chunk.Colors.Add(new Color32(255, 255, 255, alphaByte));

        vmap[key] = idx;
        return idx;
    }

    private static void BuildNavVolumesInMemory(PlanContext ctx)
    {
        ctx.NavVolumes.Clear();
        SupiyCenterline cl = ctx.Centerline;
        int volIdx = 0;

        for (int i = Phase1StartStation; i < Phase1EndStation; i++)
        {
            SupiyCenterlineStation a = cl.GetStation(i);
            SupiyCenterlineStation b = cl.GetStation(i + 1);
            float dx = b.unityX - a.unityX;
            float dz = b.unityZ - a.unityZ;
            float segLen = Mathf.Sqrt(dx * dx + dz * dz);
            if (segLen < 1e-3f) continue;

            float tx = dx / segLen;
            float tz = dz / segLen;
            float rightX = tz;
            float rightZ = -tx;
            float yawDeg = Mathf.Atan2(tx, tz) * Mathf.Rad2Deg;

            int subCount = Mathf.Max(1, Mathf.RoundToInt(segLen / NavBoxTargetStepU));
            float subLen = segLen / subCount;

            for (int k = 0; k < subCount; k++)
            {
                float t = (k + 0.5f) / subCount;
                float mx = a.unityX + dx * t;
                float mz = a.unityZ + dz * t;

                // Keep Dam 1 T-1024 embankment strictly walkable (+-18 u clearance)
                float distDam1 = Mathf.Sqrt((mx - Dam1X) * (mx - Dam1X) + (mz - Dam1Z) * (mz - Dam1Z));
                if (distDam1 <= Dam1SkipRadiusU + subLen * 0.5f)
                {
                    continue;
                }

                float waterY = SupiyHydrologyQuery.WaterLevelAt(new Vector3(mx, 0f, mz), HydrologyMode.HistoricalHighWater);
                if (float.IsNaN(waterY)) continue;

                // Scan perpendicular cross-section (-40..+40 u, step 2 u) for contiguous deep channel (> 0.8 m)
                float minOff = float.PositiveInfinity;
                float maxOff = float.NegativeInfinity;
                float maxDepthM = 0f;

                for (float off = -40.0f; off <= 40.0f; off += 2.0f)
                {
                    float px = mx + rightX * off;
                    float pz = mz + rightZ * off;
                    float ty = SampleTerrainWorldY(ctx.Terrain, px, pz);
                    float depthU = waterY - ty;
                    if (depthU > DeepWaterThresholdU)
                    {
                        if (off < minOff) minOff = off;
                        if (off > maxOff) maxOff = off;
                        float dm = depthU / 0.40f;
                        if (dm > maxDepthM) maxDepthM = dm;
                    }
                }

                if (minOff <= maxOff)
                {
                    float spanWidth = Mathf.Max(4.0f, (maxOff - minOff) + 2.0f);
                    float centerOff = 0.5f * (minOff + maxOff);
                    Vector3 worldCenter = new Vector3(
                        mx + rightX * centerOff,
                        waterY - 0.5f,
                        mz + rightZ * centerOff);
                    Vector3 boxSize = new Vector3(spanWidth, NavBoxHeightU, subLen + 2.0f);

                    volIdx++;
                    ctx.NavVolumes.Add(new NavVolumeSpec(
                        $"DeepChannel_Vol_{volIdx:000}_S{i:000}",
                        worldCenter,
                        yawDeg,
                        boxSize,
                        maxDepthM));
                }
            }
        }
    }

    private static void VerifyDryLandForAllObjects(Dictionary<ulong, GameObject> byGoId, PlanContext ctx)
    {
        if (!File.Exists(ObjectInventoryCsvPath))
        {
            ctx.Errors.Add($"Не знайдено реєстр 1,279 об'єктів: '{ObjectInventoryCsvPath}'.");
            return;
        }

        string sha = ComputeFileSha256(ObjectInventoryCsvPath);
        if (!string.Equals(sha, ExpectedObjectInventoryCsvSha256, StringComparison.OrdinalIgnoreCase))
        {
            ctx.Errors.Add($"SHA-256 '{ObjectInventoryCsvPath}' = {sha}, очікується {ExpectedObjectInventoryCsvSha256}.");
            return;
        }

        string[] lines = File.ReadAllLines(ObjectInventoryCsvPath, Encoding.UTF8);
        ctx.CheckedObjectCount = 0;
        ctx.ObjectsInWetCount = 0;
        ctx.ObjectsInDilatedCount = 0;
        ctx.KeyBuildingsChecked = 0;
        ctx.KeyBuildingsInWater = 0;

        for (int i = 1; i < lines.Length; i++)
        {
            string raw = lines[i].Trim();
            if (string.IsNullOrEmpty(raw)) continue;

            List<string> cols = ParseCsvLine(raw);
            if (cols.Count < 4) continue;

            ulong goId = ulong.Parse(cols[0], CultureInfo.InvariantCulture);
            string path = cols[3];
            if (!byGoId.TryGetValue(goId, out GameObject go))
            {
                ctx.Errors.Add($"Об'єкт GO:{goId} ('{path}') не знайдений у сцені.");
                continue;
            }

            Vector3 pos = go.transform.position;
            int rx = Mathf.RoundToInt((pos.x - ctx.XMin) / GridStepU);
            int rz = Mathf.RoundToInt((pos.z - ctx.ZMin) / GridStepU);

            bool inWet = rx >= 0 && rx < ctx.Nx && rz >= 0 && rz < ctx.Nz && ctx.WetMask[rz, rx];
            bool inDil = rx >= 0 && rx < ctx.Nx && rz >= 0 && rz < ctx.Nz && ctx.DilatedMask[rz, rx];

            ctx.CheckedObjectCount++;
            if (inWet) ctx.ObjectsInWetCount++;
            if (inDil) ctx.ObjectsInDilatedCount++;

            bool isKeyBuilding = path.Contains("Church") || path.Contains("Hata") ||
                                 path.Contains("PlayerHouse") || path.Contains("Paddock");
            if (isKeyBuilding)
            {
                ctx.KeyBuildingsChecked++;
                if (inWet || inDil)
                {
                    ctx.KeyBuildingsInWater++;
                    ctx.Errors.Add($"КРИТИЧНО: ключова споруда '{path}' (GO:{goId}) потрапляє в зону водного меша!");
                }
            }
        }

        if (ctx.CheckedObjectCount != ExpectedObjectCount)
        {
            ctx.Errors.Add($"Перевірено {ctx.CheckedObjectCount} об'єктів, очікується {ExpectedObjectCount}.");
        }
        if (ctx.ObjectsInWetCount > 0 || ctx.ObjectsInDilatedCount > 0)
        {
            ctx.Errors.Add($"Виявлено об'єкти в зоні водного меша: inWet={ctx.ObjectsInWetCount}, inDilated={ctx.ObjectsInDilatedCount}.");
        }
    }

    private static Mesh BuildUnityMesh(ChunkBuildData data)
    {
        Mesh mesh = new Mesh
        {
            name = data.Name,
            indexFormat = IndexFormat.UInt32
        };
        mesh.SetVertices(data.Vertices);
        mesh.SetNormals(data.Normals);
        mesh.SetUVs(0, data.Uvs);
        mesh.SetColors(data.Colors);
        mesh.SetTriangles(data.Triangles, 0, true);
        mesh.RecalculateBounds();
        return mesh;
    }

    // ========================================================================
    // POST-EXECUTION VERIFICATION
    // ========================================================================
    private static List<string> RunPostExecutionChecks(
        PlanContext ctx,
        GameObject waterRoot,
        int expectedChunkCount,
        bool expandedNavMesh)
    {
        var errs = new List<string>();

        Object[] allAssets = AssetDatabase.LoadAllAssetsAtPath(WaterMeshAssetPath);
        int meshSubAssets = 0;
        if (allAssets != null)
        {
            for (int i = 0; i < allAssets.Length; i++)
            {
                if (allAssets[i] is Mesh) meshSubAssets++;
            }
        }
        if (meshSubAssets != expectedChunkCount)
        {
            errs.Add($"У '{WaterMeshAssetPath}' знайдено {meshSubAssets} Mesh sub-assets, очікується {expectedChunkCount}.");
        }

        if (waterRoot == null || !ApproxVec3(waterRoot.transform.position, Vector3.zero, 0.001f))
        {
            errs.Add("Кореневий об'єкт Supiy_Water відсутній або не в (0,0,0).");
        }
        else
        {
            if (waterRoot.GetComponent<SupiyWaterModeSwitch>() == null)
            {
                errs.Add("На Supiy_Water відсутній SupiyWaterModeSwitch.");
            }
            if (waterRoot.GetComponentsInChildren<Collider>(true).Length > 0)
            {
                errs.Add("Під Supiy_Water знайдено небажані Collider компоненти (має бути 0).");
            }
            int volCount = waterRoot.GetComponentsInChildren<NavMeshModifierVolume>(true).Length;
            if (volCount != ctx.NavVolumes.Count)
            {
                errs.Add($"Кількість NavMeshModifierVolume = {volCount}, очікується {ctx.NavVolumes.Count}.");
            }
        }

        if (ctx.Terrain.terrainData != ctx.HydroData || ctx.TerrainCollider.terrainData != ctx.HydroData)
        {
            errs.Add("Ground/Terrain втратив прив'язку до Terrain_Final_4097_Hydro.asset.");
        }

        if (expandedNavMesh && ctx.NavMeshSurface != null)
        {
            if (!ApproxVec3(ctx.NavMeshSurface.center, NavMeshExpandedCenter, 0.01f) ||
                !ApproxVec3(ctx.NavMeshSurface.size, NavMeshExpandedSize, 0.01f))
            {
                errs.Add("Ground/NavMesh не оновив center/size до (900,0,-375) / (800,120,850).");
            }
        }

        return errs;
    }

    // ========================================================================
    // CSV LOGGING & CONSOLE REPORT
    // ========================================================================
    private static string WriteCsvLog(string modeTag, PlanContext ctx, bool executed, bool expandedNavMesh)
    {
        try
        {
            Directory.CreateDirectory(ExternalLogDir);
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            string filePath = Path.Combine(ExternalLogDir, $"{LogFilePrefix}{modeTag}_{stamp}.csv");

            var sb = new StringBuilder();
            sb.AppendLine("Section,Key,Value,Extra");
            sb.AppendLine(CsvRow("Meta", "Mode", modeTag, executed ? "EXECUTED" : "NO_MUTATION"));
            sb.AppendLine(CsvRow("Meta", "Terrain", HydroTerrainAssetPath, $"GUID={HydroTerrainAssetGuid}"));
            sb.AppendLine(CsvRow("URP", "PipelineAsset", ctx.UrpAssetName ?? "null", $"DepthTexture={ctx.UrpDepthTextureOn}; OpaqueTexture={ctx.UrpOpaqueTextureOn}"));
            sb.AppendLine(CsvRow("WaterMesh", "AssetPath", WaterMeshAssetPath, $"Chunks={ctx.Chunks.Count}; Verts={ctx.TotalVertices}; Tris={ctx.TotalTriangles}"));
            sb.AppendLine(CsvRow("WaterMesh", "EstSizeMB", (ctx.EstYamlBytes / (1024.0 * 1024.0)).ToString("F2", CultureInfo.InvariantCulture), $"BinaryMB={(ctx.EstBinaryBytes / (1024.0 * 1024.0)).ToString("F2", CultureInfo.InvariantCulture)}"));
            sb.AppendLine(CsvRow("WaterMesh", "YRangeHighU", $"{ctx.MinWaterY.ToString("F3", CultureInfo.InvariantCulture)}..{ctx.MaxWaterY.ToString("F3", CultureInfo.InvariantCulture)}", $"LowOffset={ExpectedLowOffsetU.ToString("F2", CultureInfo.InvariantCulture)}u (measured={ctx.MeasuredLowDeltaMeanU.ToString("F4", CultureInfo.InvariantCulture)}u)"));
            sb.AppendLine(CsvRow("NavMesh", "NotWalkableVolumes", ctx.NavVolumes.Count.ToString(CultureInfo.InvariantCulture), $"Depth>{DeepWaterThresholdM:F1}m; Dam1Skip=+-{Dam1SkipRadiusU:F0}u; ExpandedNavMesh={expandedNavMesh}"));
            sb.AppendLine(CsvRow("DryLandCheck", "Objects1279", $"InWet={ctx.ObjectsInWetCount}/{ctx.CheckedObjectCount}; InDilated={ctx.ObjectsInDilatedCount}", $"KeyBuildingsInWater={ctx.KeyBuildingsInWater}/{ctx.KeyBuildingsChecked}"));

            File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            return filePath;
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"{LogPrefix} Не вдалося записати CSV-лог у '{ExternalLogDir}': {ex.Message}");
            return "(не записано)";
        }
    }

    private static void LogReport(string header, PlanContext ctx, string csvPath, bool executed, bool expandedNavMesh)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== {LogPrefix} {header} ===");
        sb.AppendLine($"Сцена: {ctx.ActiveScene.path} | Terrain: {HydroTerrainAssetPath}");
        sb.AppendLine($"URP ({ctx.UrpAssetName}): DepthTexture={ctx.UrpDepthTextureOn}, OpaqueTexture={ctx.UrpOpaqueTextureOn} -> PASS");
        sb.AppendLine($"1) Меш води (#043..#074, 256x256 u, крок 4 u, UInt32, +2 клітинки запасу):");
        sb.AppendLine($"   • Чанків: {ctx.Chunks.Count} | Вершин: {ctx.TotalVertices:N0} | Трикутників: {ctx.TotalTriangles:N0}");
        sb.AppendLine($"   • Діапазон Y (HighWater): [{ctx.MinWaterY:F3} .. {ctx.MaxWaterY:F3}] u | Зсув Low: {ExpectedLowOffsetU:F2} u (профіль: {ctx.MeasuredLowDeltaMeanU:F4} u)");
        sb.AppendLine($"   • Оцінка розміру '{WaterMeshAssetPath}': ~{ctx.EstYamlBytes / (1024.0 * 1024.0):F2} МБ (YAML) / ~{ctx.EstBinaryBytes / (1024.0 * 1024.0):F2} МБ (бінарний)");
        sb.AppendLine($"2) NavMesh_NotWalkable: {ctx.NavVolumes.Count} NavMeshModifierVolume (глибина > {DeepWaterThresholdM:F1} м, пропуск T-1024 ±{Dam1SkipRadiusU:F0} u)");
        sb.AppendLine($"   • Ground/NavMesh розширено: {(expandedNavMesh ? "YES -> center(900,0,-375), size(800,120,850) [NO Bake]" : "NO")}");
        sb.AppendLine($"3) Перевірка суші: Church/хати/Paddock у воді = {ctx.KeyBuildingsInWater}/{ctx.KeyBuildingsChecked}; усі {ctx.CheckedObjectCount} об'єктів: InWet={ctx.ObjectsInWetCount}, InDilated={ctx.ObjectsInDilatedCount} -> PASS");
        sb.AppendLine($"CSV-лог: {csvPath}");
        if (executed)
        {
            sb.AppendLine("УВАГА: SaveScene / SaveAssets / NavMesh Bake навмисно НЕ викликалися. Перевір воду у Scene View і збережи вручну (Ctrl+S).");
        }
        Debug.Log(sb.ToString());
    }

    private static void LogFailure(string header, PlanContext ctx)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== {LogPrefix} {header} ===");
        if (ctx.AlreadyApplied)
        {
            sb.AppendLine($"  • {WaterRootName} та '{WaterMeshAssetPath}' уже існують. Повторний запуск заблоковано.");
        }
        for (int i = 0; i < ctx.Errors.Count; i++) sb.AppendLine($"  [ERROR] {ctx.Errors[i]}");
        for (int i = 0; i < ctx.Warnings.Count; i++) sb.AppendLine($"  [WARN]  {ctx.Warnings[i]}");
        if (ctx.AlreadyApplied && ctx.Errors.Count == 0) Debug.LogWarning(sb.ToString());
        else Debug.LogError(sb.ToString());
    }

    // ========================================================================
    // LOW-LEVEL HELPERS
    // ========================================================================
    private static GameObject FindRootGameObject(Scene scene, string name)
    {
        GameObject[] roots = scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            if (string.Equals(roots[i].name, name, StringComparison.Ordinal))
            {
                return roots[i];
            }
        }
        return null;
    }

    private static Dictionary<ulong, GameObject> BuildSceneGoIdMap(Scene scene, List<string> errors)
    {
        var map = new Dictionary<ulong, GameObject>();
        GameObject[] roots = scene.GetRootGameObjects();
        var stack = new Stack<Transform>(256);
        for (int r = 0; r < roots.Length; r++) stack.Push(roots[r].transform);
        while (stack.Count > 0)
        {
            Transform t = stack.Pop();
            GameObject go = t.gameObject;
            ulong id = GlobalObjectId.GetGlobalObjectIdSlow(go).targetObjectId;
            if (id != 0UL && !map.ContainsKey(id)) map[id] = go;
            for (int c = 0; c < t.childCount; c++) stack.Push(t.GetChild(c));
        }
        if (map.Count == 0) errors.Add("Сцена порожня або не вдалося побудувати карту GO ID.");
        return map;
    }

    private static float SampleTerrainWorldY(Terrain terrain, float wx, float wz)
    {
        return terrain.SampleHeight(new Vector3(wx, 0f, wz)) + terrain.transform.position.y;
    }

    private static bool IsAssetFolderEmpty(string assetFolderPath)
    {
        if (!AssetDatabase.IsValidFolder(assetFolderPath)) return false;
        string[] guids = AssetDatabase.FindAssets(string.Empty, new[] { assetFolderPath });
        return guids == null || guids.Length == 0;
    }

    private static string GetHierarchyPath(Transform t)
    {
        var parts = new List<string>(8);
        while (t != null) { parts.Add(t.name); t = t.parent; }
        parts.Reverse();
        return string.Join("/", parts);
    }

    private static bool ApproxVec3(Vector3 a, Vector3 b, float tol)
    {
        return Mathf.Abs(a.x - b.x) <= tol && Mathf.Abs(a.y - b.y) <= tol && Mathf.Abs(a.z - b.z) <= tol;
    }

    private static string FmtVec3(Vector3 v)
    {
        return string.Format(CultureInfo.InvariantCulture, "({0:F1}, {1:F1}, {2:F1})", v.x, v.y, v.z);
    }

    private static string ComputeFileSha256(string path)
    {
        using (var sha = SHA256.Create())
        using (var fs = File.OpenRead(path))
        {
            byte[] hash = sha.ComputeHash(fs);
            var sb = new StringBuilder(hash.Length * 2);
            for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("X2", CultureInfo.InvariantCulture));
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
                    if (i + 1 < line.Length && line[i + 1] == '"') { current.Append('"'); i++; }
                    else inQuotes = false;
                }
                else current.Append(c);
            }
            else
            {
                if (c == '"') inQuotes = true;
                else if (c == ',') { fields.Add(current.ToString()); current.Length = 0; }
                else current.Append(c);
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
            if (v.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0) sb.Append('"').Append(v.Replace("\"", "\"\"")).Append('"');
            else sb.Append(v);
        }
        return sb.ToString();
    }
}
