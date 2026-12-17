// ============================================================================
// D05B_Relocate.cs — Non-Core Relocation, Legacy Archiving & NavMesh Expansion
// Unity 6.6 (6000.6.12f1) | Editor-only tool (pattern: D05A_Relocate / D05D2b)
// ============================================================================
// SOURCE OF TRUTH:
//   - E:\Usivka3D\D05B_A_Full_Plan.csv (1,742 logical non-core objects)
//   - E:\Usivka3D\D05B_A_Inventory_Plan.md
//   - D05B-B approved decisions:
//       * MOVE    : 1,081 objects (+770, -339; Rotation/Scale unchanged)
//                   - 1,036 Forest (Timber/Bush/Forage) : Y = SampleHeight - 0.05
//                   - 5 steep Forest (>10 deg)          : Y = SampleHeight - 0.15
//                   - 20 Wild/* NavMeshAgents           : Y = SampleHeight
//                   - 1 Camp Village/Lamp (1543988518)  : Y = SampleHeight + 1.20
//                   - 7 Camp props + 6 Omelko Cabin/Fence: Y = SampleHeight
//                   - 1 People/Omelko + 4 spots[]       : Y = SampleHeight
//                   - 5 village SkyBird (+ centre.x/z)  : keep Y & centre.y
//       * ARCHIVE : 650 objects (worldPositionStays=true, GO IDs preserved, disabled)
//                   - 550 Forest_LegacyRim (new disabled root container)
//                   - 95  Legacy_River_Archive (new disabled root container:
//                         River, 86 TallGrass, 4 river SkyBird, Pier,
//                         FishingWater, 2 Pier Lamps 254767935 & 1759905104)
//                   - 5   Floodplain_Settlements (disable existing root container)
//       * KEEP    : 11 objects (8 Edge, Ground/NavMesh, Stump,
//                   Supiy_Relief_Modifier + 3 crossing anchors)
//       * NavMeshSurface Ground/NavMesh (GO:1908145494):
//                   m_Center (800,0,-350) -> (850,0,-450)
//                   m_Size   (600,120,600) -> (700,120,700)
//                   NO BuildNavMesh() call; NavMeshData untouched (manual Bake).
//
// SAFETY GUARANTEES:
//   1. Default mode is Dry Run (read-only; writes CSV to E:\Usivka3D\D05A_Logs\).
//   2. EXECUTE requires EditorUtility.DisplayDialog confirmation, uses ONE Undo
//      group with automatic Undo.RevertAllDownToGroup on exception or post-check
//      failure, and NEVER calls SaveScene, SaveOpenScenes, or SaveAssets.
//   3. NEVER invokes WorldBuilder, NavMeshSurface.BuildNavMesh(), or modifies
//      Terrain, Prefabs, ScriptableObjects, Meshes, or D05A 198 core objects.
//   4. Idempotency guard: Wild/Hare (GO:301955497) must still be at (132, *, -45)
//      within 0.01 u, archive containers must not yet exist, and Ground/NavMesh
//      must still be at center=(800,0,-350), size=(600,120,600).
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Sloboda.Game;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static class D05B_Relocate
{
    private const string LogPrefix = "[D05B_Relocate]";

    private const string MenuDryRun = "Usivka3D/D05B Relocation/1. Dry Run: Preview Non-Core Relocation & Archive (Default, Read-Only)";
    private const string MenuExecute = "Usivka3D/D05B Relocation/2. EXECUTE: Relocate 1081 + Archive 650 + Expand NavMesh (Undo, No Save)";
    private const string MenuSelectReview = "Usivka3D/D05B Relocation/3. Select Needs-Review Objects (5 Steep + 3 Lowland, Read-Only)";

    private const string ExpectedScenePath = "Assets/Scenes/Usivka3D.unity";
    private const string ExpectedTerrainAssetPath = "Assets/Generated/Terrain_Final_4097.asset";
    private const string ExternalLogDir = @"E:\Usivka3D\D05A_Logs";
    private const string LogFilePrefix = "D05B_";

    private const float DeltaX = 770.0f;
    private const float DeltaZ = -339.0f;
    private const float TerrainMinBound = -4100.0f;
    private const float TerrainMaxBound = 4100.0f;

    private const ulong ExpectedTerrainGoId = 1742740867UL;
    private static readonly Vector3 ExpectedTerrainPos = new Vector3(-4100.0f, -12.0f, -4100.0f);
    private static readonly Vector3 ExpectedTerrainSize = new Vector3(8200.0f, 32.0f, 8200.0f);
    private const int ExpectedTerrainHeightmapRes = 4097;

    // Idempotency anchor: Wild/Hare (GO:301955497) at old X=132, Z=-45
    private const ulong IdempotencyHareGoId = 301955497UL;
    private const float ExpectedHareOldX = 132.0f;
    private const float ExpectedHareOldZ = -45.0f;
    private const float IdempotencyTolerance = 0.01f;

    // Ground/NavMesh (GO:1908145494)
    private const ulong NavMeshGoId = 1908145494UL;
    private const string NavMeshExpectedPath = "Ground/NavMesh";
    private static readonly Vector3 NavMeshOldCenter = new Vector3(800.0f, 0.0f, -350.0f);
    private static readonly Vector3 NavMeshOldSize = new Vector3(600.0f, 120.0f, 600.0f);
    private static readonly Vector3 NavMeshNewCenter = new Vector3(850.0f, 0.0f, -450.0f);
    private static readonly Vector3 NavMeshNewSize = new Vector3(700.0f, 120.0f, 700.0f);

    // Archive container names & existing Floodplain_Settlements container
    private const string ForestArchiveName = "Forest_LegacyRim";
    private const string RiverArchiveName = "Legacy_River_Archive";
    private const ulong FloodplainRootGoId = 1005234945UL;
    private const string FloodplainRootName = "Floodplain_Settlements";

    // Supiy_Relief_Modifier 3 protected crossing anchors (must remain untouched)
    private static readonly ulong[] ProtectedCrossingAnchorIds =
    {
        40116435UL,   // Supiy_Relief_Modifier/Anchor_T1024_Usivka_Zghurivka
        111645882UL,  // Supiy_Relief_Modifier/Anchor_O101004_Cherevky_Zghurivka
        1004072037UL, // Supiy_Relief_Modifier/Anchor_H07_NovyiBykiv_StaryiBykiv
    };

    // 8 Needs-Review GO IDs (5 steep >10 deg + 3 lowland DEM; note 1797470828 is archived Pine_5)
    private static readonly ulong[] NeedsReviewGoIds =
    {
        250991557UL,  // Steep 10.42 deg | Forest/Дуб лісовий (дрова) [MOVE, sink -0.15]
        312750994UL,  // Steep 18.57 deg | Forest/Акація лісова (дрова) [MOVE, sink -0.15]
        488105659UL,  // Steep 13.27 deg | Forest/Дуб лісовий (дрова) [MOVE, sink -0.15]
        1166151123UL, // Steep 10.33 deg | Forest/Bush [MOVE, sink -0.15]
        1170266505UL, // Steep 10.71 deg | Forest/Дуб (дрова) [MOVE, sink -0.15]
        1131383966UL, // Lowland H=120.2m | Forest/Сосна лісова (дрова) [MOVE, sink -0.05]
        1790289965UL, // Lowland H=120.2m | Forest/Ялина лісова (дрова) [MOVE, sink -0.05]
        1797470828UL, // Lowland H=120.0m | Forest/Pine_5 [ARCHIVE -> Forest_LegacyRim]
    };

    private const int ExpectedTotalItems = 1742;
    private const int ExpectedMoveCount = 1081;
    private const int ExpectedArchiveCount = 650;
    private const int ExpectedArchiveForestCount = 550;
    private const int ExpectedArchiveRiverCount = 95;
    private const int ExpectedArchiveFloodplainCount = 5;
    private const int ExpectedKeepCount = 11;
    private const int ExpectedWildAgentsCount = 20;
    private const int ExpectedOmelkoSpotsCount = 4;
    private const int ExpectedVillageSkyBirdsCount = 5;

    private const float MatchTolerance = 0.01f;
    private const float PostCheckTolerance = 0.001f;

    private enum ActionKind
    {
        MoveForestStd,
        MoveForestSteep,
        MoveWildAgent,
        MoveCampLamp,
        MoveGround,
        MoveOmelkoNpc,
        MoveSkyBird,
        ArchiveForestRim,
        ArchiveRiver,
        ArchiveFloodplain,
        Keep
    }

    private readonly struct ItemSpec
    {
        public readonly ulong GoId;
        public readonly string ExpectedPath;
        public readonly string Category;
        public readonly string Subcategory;
        public readonly ActionKind Kind;

        public ItemSpec(ulong goId, string expectedPath, string category, string subcategory, ActionKind kind)
        {
            GoId = goId;
            ExpectedPath = expectedPath;
            Category = category;
            Subcategory = subcategory;
            Kind = kind;
        }

        public bool IsMove =>
            Kind == ActionKind.MoveForestStd ||
            Kind == ActionKind.MoveForestSteep ||
            Kind == ActionKind.MoveWildAgent ||
            Kind == ActionKind.MoveCampLamp ||
            Kind == ActionKind.MoveGround ||
            Kind == ActionKind.MoveOmelkoNpc ||
            Kind == ActionKind.MoveSkyBird;

        public bool IsArchive =>
            Kind == ActionKind.ArchiveForestRim ||
            Kind == ActionKind.ArchiveRiver ||
            Kind == ActionKind.ArchiveFloodplain;
    }

    private sealed class ObjectPlan
    {
        public ItemSpec Spec;
        public GameObject Go;
        public Transform OldParent;
        public Vector3 OldPos;
        public Quaternion OldRot;
        public Vector3 OldScale;
        public bool OldActiveSelf;
        public Vector3 NewPos;
        public float SampleDemY;
        public float YOffset;
        public SkyBird SkyBirdComp;
        public Vector3 OldSkyCentre;
        public Vector3 NewSkyCentre;
        public string Note;
    }

    private sealed class OmelkoSpotPlan
    {
        public VillagerView Component;
        public int Index;
        public Vector3 OldPos;
        public Vector3 NewPos;
    }

    private sealed class AnchorSnapshot
    {
        public ulong GoId;
        public GameObject Go;
        public Vector3 Pos;
        public Quaternion Rot;
        public Vector3 Scale;
        public bool ActiveSelf;
    }

    private sealed class NavMeshPlan
    {
        public GameObject Go;
        public NavMeshSurface Surface;
        public Vector3 OldCenter;
        public Vector3 OldSize;
        public Vector3 NewCenter;
        public Vector3 NewSize;
        public CollectObjects CollectBefore;
        public NavMeshCollectGeometry GeometryBefore;
        public NavMeshData NavMeshDataBefore;
        public string NavMeshDataPath;
    }

    private sealed class PlanContext
    {
        public Scene ActiveScene;
        public Terrain Terrain;
        public GameObject FloodplainRoot;
        public NavMeshPlan NavMesh;
        public readonly List<ObjectPlan> Plans = new List<ObjectPlan>(ExpectedTotalItems);
        public readonly List<OmelkoSpotPlan> OmelkoSpots = new List<OmelkoSpotPlan>(4);
        public readonly List<AnchorSnapshot> AnchorSnapshots = new List<AnchorSnapshot>(3);
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> Warnings = new List<string>();
        public bool Passed;
    }

    // ========================================================================
    // MENU 1: DRY RUN (DEFAULT, READ-ONLY)
    // ========================================================================
    [MenuItem(MenuDryRun, false, 1)]
    public static void RunDryRun()
    {
        PlanContext ctx = BuildAndValidatePlan();
        if (!ctx.Passed)
        {
            LogFailure("DRY RUN ЗУПИНЕНО (ПОМИЛКИ ПЕРЕДПЕРЕВІРКИ)", ctx);
            return;
        }

        string csvPath = WriteCsvLog("DryRun", ctx);
        LogSuccess("DRY RUN PASS (ЗМІНИ СЦЕНИ НЕ ВИКОНУВАЛИСЬ)", ctx, csvPath, executed: false);
    }

    // ========================================================================
    // MENU 2: EXECUTE (CONFIRMATION + ONE UNDO GROUP + ATOMIC ROLLBACK + NO SAVE)
    // ========================================================================
    [MenuItem(MenuExecute, false, 2)]
    public static void RunExecute()
    {
        PlanContext ctx = BuildAndValidatePlan();
        if (!ctx.Passed)
        {
            LogFailure("EXECUTE ЗАБЛОКОВАНО (ПОМИЛКИ ПЕРЕДПЕРЕВІРКИ)", ctx);
            EditorUtility.DisplayDialog(
                "D05B EXECUTE — Заблоковано",
                $"Знайдено {ctx.Errors.Count} помилок передперевірки. Жодних змін не внесено.\nПерегляньте Unity Console для деталей.",
                "OK");
            return;
        }

        bool confirmed = EditorUtility.DisplayDialog(
            "D05B — Підтвердження EXECUTE",
            "Виконати перенесення та архівування не-ядрових об'єктів у Assets/Scenes/Usivka3D.unity?\n\n" +
            $"• MOVE: {ExpectedMoveCount} об'єктів (ΔX=+770, ΔZ=-339; 4 spots[] Омелька; 5 SkyBird.centre)\n" +
            $"• ARCHIVE: {ExpectedArchiveCount} об'єктів (Forest_LegacyRim=550, Legacy_River_Archive=95, Floodplain_Settlements=5)\n" +
            $"• KEEP: {ExpectedKeepCount} об'єктів (+ 3 анкери Supiy_Relief_Modifier без змін)\n" +
            "• Ground/NavMesh: center (800,0,-350)->(850,0,-450), size (600,120,600)->(700,120,700)\n\n" +
            "Гарантії:\n" +
            "• Одна група Undo (Ctrl+Z відкотить усе разом)\n" +
            "• BuildNavMesh() НЕ викликається (натисніть Bake вручну у Inspector)\n" +
            "• Сцена НЕ зберігається автоматично (Ctrl+S вручну після перевірки)",
            "Виконати EXECUTE",
            "Скасувати");

        if (!confirmed)
        {
            Debug.Log($"{LogPrefix} EXECUTE скасовано користувачем. Жодних змін не внесено.");
            return;
        }

        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("D05B: Relocate 1081 Non-Core + Archive 650 Legacy + Expand NavMesh");

        bool ok = false;
        GameObject forestArchiveGo = null;
        GameObject riverArchiveGo = null;

        try
        {
            // 1. Create disabled root archive containers at identity transform
            forestArchiveGo = new GameObject(ForestArchiveName);
            SceneManager.MoveGameObjectToScene(forestArchiveGo, ctx.ActiveScene);
            forestArchiveGo.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            forestArchiveGo.transform.localScale = Vector3.one;
            Undo.RegisterCreatedObjectUndo(forestArchiveGo, "D05B Create Forest_LegacyRim");
            Undo.RecordObject(forestArchiveGo, "D05B Disable Forest_LegacyRim");
            forestArchiveGo.SetActive(false);

            riverArchiveGo = new GameObject(RiverArchiveName);
            SceneManager.MoveGameObjectToScene(riverArchiveGo, ctx.ActiveScene);
            riverArchiveGo.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            riverArchiveGo.transform.localScale = Vector3.one;
            Undo.RegisterCreatedObjectUndo(riverArchiveGo, "D05B Create Legacy_River_Archive");
            Undo.RecordObject(riverArchiveGo, "D05B Disable Legacy_River_Archive");
            riverArchiveGo.SetActive(false);

            // 2. Disable existing Floodplain_Settlements root container (least invasive for 5 placeholders)
            Undo.RecordObject(ctx.FloodplainRoot, "D05B Disable Floodplain_Settlements");
            ctx.FloodplainRoot.SetActive(false);
            EditorUtility.SetDirty(ctx.FloodplainRoot);

            // 3. Execute MOVE and ARCHIVE operations
            for (int i = 0; i < ctx.Plans.Count; i++)
            {
                ObjectPlan op = ctx.Plans[i];
                if (op.Spec.IsMove)
                {
                    Undo.RecordObject(op.Go.transform, "D05B Relocate Non-Core Object");
                    op.Go.transform.position = op.NewPos;
                    EditorUtility.SetDirty(op.Go.transform);

                    if (op.Spec.Kind == ActionKind.MoveSkyBird && op.SkyBirdComp != null)
                    {
                        var sbSo = new SerializedObject(op.SkyBirdComp);
                        SerializedProperty centreProp = sbSo.FindProperty("centre");
                        if (centreProp == null)
                        {
                            throw new InvalidOperationException($"Не знайдено поле 'centre' на SkyBird GO:{op.Spec.GoId}.");
                        }
                        centreProp.vector3Value = op.NewSkyCentre;
                        sbSo.ApplyModifiedProperties();
                        EditorUtility.SetDirty(op.SkyBirdComp);
                    }
                }
                else if (op.Spec.Kind == ActionKind.ArchiveForestRim)
                {
                    Undo.SetTransformParent(op.Go.transform, forestArchiveGo.transform, true, "D05B Archive Forest_LegacyRim");
                    EditorUtility.SetDirty(op.Go.transform);
                }
                else if (op.Spec.Kind == ActionKind.ArchiveRiver)
                {
                    Undo.SetTransformParent(op.Go.transform, riverArchiveGo.transform, true, "D05B Archive Legacy_River_Archive");
                    EditorUtility.SetDirty(op.Go.transform);
                }
            }

            // 4. Update People/Omelko 4 serialized spots[]
            if (ctx.OmelkoSpots.Count > 0)
            {
                var omSo = new SerializedObject(ctx.OmelkoSpots[0].Component);
                SerializedProperty spotsProp = omSo.FindProperty("spots");
                if (spotsProp == null || !spotsProp.isArray || spotsProp.arraySize != ctx.OmelkoSpots.Count)
                {
                    throw new InvalidOperationException("Невалідний масив VillagerView.spots[] на People/Omelko.");
                }
                for (int i = 0; i < ctx.OmelkoSpots.Count; i++)
                {
                    spotsProp.GetArrayElementAtIndex(ctx.OmelkoSpots[i].Index).vector3Value = ctx.OmelkoSpots[i].NewPos;
                }
                omSo.ApplyModifiedProperties();
                EditorUtility.SetDirty(ctx.OmelkoSpots[0].Component);
            }

            // 5. Expand Ground/NavMesh volume ONLY (NO BuildNavMesh, NO NavMeshData touch)
            var navSo = new SerializedObject(ctx.NavMesh.Surface);
            SerializedProperty centerProp = navSo.FindProperty("m_Center");
            SerializedProperty sizeProp = navSo.FindProperty("m_Size");
            if (centerProp == null || sizeProp == null)
            {
                throw new InvalidOperationException("Не знайдено m_Center/m_Size на NavMeshSurface Ground/NavMesh.");
            }
            centerProp.vector3Value = ctx.NavMesh.NewCenter;
            sizeProp.vector3Value = ctx.NavMesh.NewSize;
            navSo.ApplyModifiedProperties();
            EditorUtility.SetDirty(ctx.NavMesh.Surface);

            Physics.SyncTransforms();

            // 6. Post-execution checks — auto-rollback on ANY failure
            List<string> postErrors = RunPostExecutionChecks(ctx, forestArchiveGo, riverArchiveGo);
            if (postErrors.Count > 0)
            {
                Undo.RevertAllDownToGroup(undoGroup);
                Physics.SyncTransforms();
                ctx.Errors.AddRange(postErrors);
                ctx.Passed = false;
                LogFailure("EXECUTE ВІДКОТЕНО (ПОМИЛКИ ПОСТПЕРЕВІРКИ)", ctx);
                EditorUtility.DisplayDialog(
                    "D05B EXECUTE — Відкотено",
                    $"Постперевірка виявила {postErrors.Count} відхилень. Усі зміни відкотено через Undo.\nПерегляньте Unity Console.",
                    "OK");
                return;
            }

            EditorSceneManager.MarkSceneDirty(ctx.ActiveScene);
            ok = true;
        }
        catch (Exception ex)
        {
            Undo.RevertAllDownToGroup(undoGroup);
            Physics.SyncTransforms();
            Debug.LogError($"{LogPrefix} EXECUTE ПЕРЕРВАНО ВИНЯТКОМ, ЗМІНИ ВІДКОТЕНО: {ex}");
            return;
        }
        finally
        {
            if (ok)
            {
                Undo.CollapseUndoOperations(undoGroup);
            }
        }

        string csvPath = WriteCsvLog("Execute", ctx);
        LogSuccess("EXECUTE PASS (СЦЕНА НЕ ЗБЕРЕЖЕНА, NAVMESH НЕ ЗАПЕЧЕНО)", ctx, csvPath, executed: true);

        EditorUtility.DisplayDialog(
            "D05B EXECUTE — Успішно",
            "Перенесено 1081 об'єкт, архівовано 650, збережено 11 без змін, розширено Ground/NavMesh.\n\n" +
            "Наступні ручні кроки:\n" +
            "1. Запустіть '3. Select Needs-Review Objects' для візуальної перевірки 5 схилових і 3 низинних об'єктів.\n" +
            "2. Виберіть Ground/NavMesh і натисніть Bake у Inspector.\n" +
            "3. Перевірте ліс, табір, Омелька, птахів і збережіть сцену вручну (Ctrl+S).\n\n" +
            $"CSV лог:\n{csvPath}",
            "OK");
    }

    // ========================================================================
    // MENU 3: SELECT NEEDS-REVIEW OBJECTS (5 STEEP + 3 LOWLAND, READ-ONLY)
    // ========================================================================
    [MenuItem(MenuSelectReview, false, 3)]
    public static void SelectNeedsReviewObjects()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.isLoaded || !string.Equals(scene.path, ExpectedScenePath, StringComparison.Ordinal))
        {
            Debug.LogError($"{LogPrefix} Відкрийте сцену '{ExpectedScenePath}' перед вибором Needs-Review об'єктів.");
            return;
        }

        var errors = new List<string>();
        Dictionary<ulong, GameObject> byId = IndexSceneByGoId(scene, errors);
        var selected = new List<Object>(NeedsReviewGoIds.Length);
        var sb = new StringBuilder();
        sb.AppendLine($"=== {LogPrefix} NEEDS-REVIEW OBJECTS ({NeedsReviewGoIds.Length}) ===");

        for (int i = 0; i < NeedsReviewGoIds.Length; i++)
        {
            ulong id = NeedsReviewGoIds[i];
            if (byId.TryGetValue(id, out GameObject go) && go != null)
            {
                selected.Add(go);
                sb.AppendLine($"  • GO:{id} | {GetHierarchyPath(go.transform)} | activeInHierarchy={go.activeInHierarchy} | pos={FmtVec3(go.transform.position)}");
            }
            else
            {
                sb.AppendLine($"  [MISSING] GO:{id}");
            }
        }

        sb.AppendLine("Примітка: GO:1797470828 (Pine_5) належить до Forest_LegacyRim (ARCHIVE, неактивний після D05B).");
        Selection.objects = selected.ToArray();
        Debug.Log(sb.ToString());
    }

    // ========================================================================
    // PLAN BUILDER & PRE-EXECUTION VALIDATION (READ-ONLY)
    // ========================================================================
    private static PlanContext BuildAndValidatePlan()
    {
        var ctx = new PlanContext();

        // 1. Block Play Mode
        if (Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
        {
            ctx.Errors.Add("Заборонено запуск у Play Mode. Вийдіть із Play Mode.");
            return ctx;
        }

        // 2. Verify active scene
        ctx.ActiveScene = SceneManager.GetActiveScene();
        if (!ctx.ActiveScene.IsValid() || !ctx.ActiveScene.isLoaded)
        {
            ctx.Errors.Add("Активна сцена не завантажена.");
            return ctx;
        }
        if (!string.Equals(ctx.ActiveScene.path, ExpectedScenePath, StringComparison.Ordinal))
        {
            ctx.Errors.Add($"Активна сцена '{ctx.ActiveScene.path}', очікується '{ExpectedScenePath}'.");
            return ctx;
        }

        // 3. Verify Terrain_Final_4097
        Terrain[] terrains = Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include);
        if (terrains == null || terrains.Length != 1)
        {
            ctx.Errors.Add($"Очікується рівно 1 Terrain у сцені, знайдено: {(terrains != null ? terrains.Length : 0)}.");
            return ctx;
        }
        ctx.Terrain = terrains[0];
        ulong terrainGoId = GlobalObjectId.GetGlobalObjectIdSlow(ctx.Terrain.gameObject).targetObjectId;
        if (terrainGoId != ExpectedTerrainGoId)
        {
            ctx.Errors.Add($"Terrain GO ID={terrainGoId}, очікувалося {ExpectedTerrainGoId}.");
        }
        if (ctx.Terrain.terrainData == null)
        {
            ctx.Errors.Add("Terrain.terrainData дорівнює null.");
            return ctx;
        }
        string tdPath = AssetDatabase.GetAssetPath(ctx.Terrain.terrainData);
        if (!string.Equals(tdPath, ExpectedTerrainAssetPath, StringComparison.Ordinal))
        {
            ctx.Errors.Add($"TerrainData='{tdPath}', очікується '{ExpectedTerrainAssetPath}'.");
        }
        if (!ApproxVec3(ctx.Terrain.transform.position, ExpectedTerrainPos, MatchTolerance))
        {
            ctx.Errors.Add($"Terrain.position={FmtVec3(ctx.Terrain.transform.position)}, очікується {FmtVec3(ExpectedTerrainPos)}.");
        }
        if (!ApproxVec3(ctx.Terrain.terrainData.size, ExpectedTerrainSize, MatchTolerance))
        {
            ctx.Errors.Add($"TerrainData.size={FmtVec3(ctx.Terrain.terrainData.size)}, очікується {FmtVec3(ExpectedTerrainSize)}.");
        }
        if (ctx.Terrain.terrainData.heightmapResolution != ExpectedTerrainHeightmapRes)
        {
            ctx.Errors.Add($"heightmapResolution={ctx.Terrain.terrainData.heightmapResolution}, очікується {ExpectedTerrainHeightmapRes}.");
        }

        // 4. Ensure archive containers do NOT already exist (idempotency guard)
        GameObject[] roots = ctx.ActiveScene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            if (roots[i] == null) continue;
            if (string.Equals(roots[i].name, ForestArchiveName, StringComparison.Ordinal) ||
                string.Equals(roots[i].name, RiverArchiveName, StringComparison.Ordinal))
            {
                ctx.Errors.Add($"ІДЕМПОТЕНТНІСТЬ: архівний контейнер '{roots[i].name}' вже існує в сцені. Зупинка.");
            }
        }

        // 5. Index all scene GameObjects by GlobalObjectId.targetObjectId
        Dictionary<ulong, GameObject> byId = IndexSceneByGoId(ctx.ActiveScene, ctx.Errors);
        if (ctx.Errors.Count > 0)
        {
            return ctx;
        }

        // 6. Verify Floodplain_Settlements container exists and is active
        if (!TryResolveWithPath(byId, FloodplainRootGoId, FloodplainRootName, ctx.Errors, out ctx.FloodplainRoot))
        {
            return ctx;
        }
        if (!ctx.FloodplainRoot.activeSelf)
        {
            ctx.Errors.Add($"ІДЕМПОТЕНТНІСТЬ: контейнер '{FloodplainRootName}' (GO:{FloodplainRootGoId}) уже вимкнено.");
        }

        // 7. Idempotency check on Wild/Hare (GO:301955497) at old X=132, Z=-45 (±0.01)
        if (!byId.TryGetValue(IdempotencyHareGoId, out GameObject hareGo) || hareGo == null)
        {
            ctx.Errors.Add($"Не знайдено якір ідемпотентності Wild/Hare (GO:{IdempotencyHareGoId}).");
            return ctx;
        }
        Vector3 harePos = hareGo.transform.position;
        if (Mathf.Abs(harePos.x - ExpectedHareOldX) > IdempotencyTolerance ||
            Mathf.Abs(harePos.z - ExpectedHareOldZ) > IdempotencyTolerance)
        {
            ctx.Errors.Add(
                $"ІДЕМПОТЕНТНІСТЬ: Wild/Hare (GO:{IdempotencyHareGoId}) зараз у {FmtVec3(harePos)}, " +
                $"очікувалося X={ExpectedHareOldX:F2}, Z={ExpectedHareOldZ:F2} (±{IdempotencyTolerance}). Ймовірно, D05B уже виконано.");
            return ctx;
        }

        // 8. Validate Ground/NavMesh (GO:1908145494) at (800,0,-350) / (600,120,600)
        if (TryResolveWithPath(byId, NavMeshGoId, NavMeshExpectedPath, ctx.Errors, out GameObject navGo))
        {
            NavMeshSurface surface = navGo.GetComponent<NavMeshSurface>();
            if (surface == null)
            {
                ctx.Errors.Add($"На {NavMeshExpectedPath} (GO:{NavMeshGoId}) не знайдено NavMeshSurface.");
            }
            else
            {
                if (surface.collectObjects != CollectObjects.Volume)
                {
                    ctx.Errors.Add($"NavMeshSurface.collectObjects={surface.collectObjects}, очікується CollectObjects.Volume.");
                }
                if (surface.useGeometry != NavMeshCollectGeometry.PhysicsColliders)
                {
                    ctx.Errors.Add($"NavMeshSurface.useGeometry={surface.useGeometry}, очікується PhysicsColliders.");
                }
                if (!ApproxVec3(surface.center, NavMeshOldCenter, MatchTolerance) ||
                    !ApproxVec3(surface.size, NavMeshOldSize, MatchTolerance))
                {
                    ctx.Errors.Add(
                        $"Ground/NavMesh має center={FmtVec3(surface.center)}, size={FmtVec3(surface.size)}; " +
                        $"очікувалося center={FmtVec3(NavMeshOldCenter)}, size={FmtVec3(NavMeshOldSize)}.");
                }

                ctx.NavMesh = new NavMeshPlan
                {
                    Go = navGo,
                    Surface = surface,
                    OldCenter = surface.center,
                    OldSize = surface.size,
                    NewCenter = NavMeshNewCenter,
                    NewSize = NavMeshNewSize,
                    CollectBefore = surface.collectObjects,
                    GeometryBefore = surface.useGeometry,
                    NavMeshDataBefore = surface.navMeshData,
                    NavMeshDataPath = surface.navMeshData != null ? AssetDatabase.GetAssetPath(surface.navMeshData) : "(null)"
                };
            }
        }

        // 9. Snapshot 3 Supiy_Relief_Modifier crossing anchors
        for (int i = 0; i < ProtectedCrossingAnchorIds.Length; i++)
        {
            ulong aid = ProtectedCrossingAnchorIds[i];
            if (!byId.TryGetValue(aid, out GameObject ago) || ago == null)
            {
                ctx.Errors.Add($"Не знайдено якір переправи Supiy_Relief_Modifier GO:{aid}.");
                continue;
            }
            ctx.AnchorSnapshots.Add(new AnchorSnapshot
            {
                GoId = aid,
                Go = ago,
                Pos = ago.transform.position,
                Rot = ago.transform.rotation,
                Scale = ago.transform.localScale,
                ActiveSelf = ago.activeSelf
            });
        }

        // 10. Resolve and plan all 1,742 inventory entries
        int moveCnt = 0;
        int archCnt = 0;
        int keepCnt = 0;
        int wildAgentCnt = 0;
        int skyBirdMoveCnt = 0;
        Bounds targetNavBounds = new Bounds(NavMeshNewCenter, NavMeshNewSize);

        for (int i = 0; i < Inventory.Length; i++)
        {
            ItemSpec spec = Inventory[i];
            if (!TryResolveWithPath(byId, spec.GoId, spec.ExpectedPath, ctx.Errors, out GameObject go))
            {
                continue;
            }

            Vector3 oldPos = go.transform.position;
            Quaternion oldRot = go.transform.rotation;
            Vector3 oldScale = go.transform.localScale;
            var op = new ObjectPlan
            {
                Spec = spec,
                Go = go,
                OldParent = go.transform.parent,
                OldPos = oldPos,
                OldRot = oldRot,
                OldScale = oldScale,
                OldActiveSelf = go.activeSelf,
                NewPos = oldPos,
                SampleDemY = SampleWorldHeight(ctx.Terrain, oldPos.x, oldPos.z),
                YOffset = 0.0f,
                Note = spec.Kind.ToString()
            };

            if (spec.IsMove)
            {
                moveCnt++;
                float nx = oldPos.x + DeltaX;
                float nz = oldPos.z + DeltaZ;
                if (nx < TerrainMinBound || nx > TerrainMaxBound || nz < TerrainMinBound || nz > TerrainMaxBound)
                {
                    ctx.Errors.Add($"MOVE поза межами ±4100: {spec.ExpectedPath} (GO:{spec.GoId}) -> ({nx:F2}, {nz:F2}).");
                    continue;
                }

                float demY = SampleWorldHeight(ctx.Terrain, nx, nz);
                op.SampleDemY = demY;

                switch (spec.Kind)
                {
                    case ActionKind.MoveForestStd:
                        op.YOffset = -0.05f;
                        op.NewPos = new Vector3(nx, demY - 0.05f, nz);
                        break;
                    case ActionKind.MoveForestSteep:
                        op.YOffset = -0.15f;
                        op.NewPos = new Vector3(nx, demY - 0.15f, nz);
                        op.Note = "Steep >10deg sink -0.15m (Needs-Review)";
                        break;
                    case ActionKind.MoveCampLamp:
                        op.YOffset = 1.20f;
                        op.NewPos = new Vector3(nx, demY + 1.20f, nz);
                        op.Note = "Camp Lamp offset +1.20m above terrain";
                        break;
                    case ActionKind.MoveSkyBird:
                        skyBirdMoveCnt++;
                        op.NewPos = new Vector3(nx, oldPos.y, nz);
                        SkyBird sbComp = go.GetComponent<SkyBird>();
                        if (sbComp == null)
                        {
                            ctx.Errors.Add($"На {spec.ExpectedPath} (GO:{spec.GoId}) не знайдено компонент SkyBird.");
                            continue;
                        }
                        var sbSo = new SerializedObject(sbComp);
                        SerializedProperty cProp = sbSo.FindProperty("centre");
                        if (cProp == null)
                        {
                            ctx.Errors.Add($"Не знайдено поле SkyBird.centre на GO:{spec.GoId}.");
                            continue;
                        }
                        op.SkyBirdComp = sbComp;
                        op.OldSkyCentre = cProp.vector3Value;
                        op.NewSkyCentre = new Vector3(op.OldSkyCentre.x + DeltaX, op.OldSkyCentre.y, op.OldSkyCentre.z + DeltaZ);
                        op.Note = $"SkyBird centre X/Z shifted; centre.y preserved ({op.OldSkyCentre.y:F2})";
                        break;
                    case ActionKind.MoveWildAgent:
                        wildAgentCnt++;
                        op.NewPos = new Vector3(nx, demY, nz);
                        if (!targetNavBounds.Contains(op.NewPos))
                        {
                            ctx.Errors.Add($"Агент {spec.ExpectedPath} (GO:{spec.GoId}) поза новим об'ємом NavMesh: {FmtVec3(op.NewPos)}.");
                        }
                        break;
                    case ActionKind.MoveOmelkoNpc:
                        op.NewPos = new Vector3(nx, demY, nz);
                        if (!targetNavBounds.Contains(op.NewPos))
                        {
                            ctx.Errors.Add($"People/Omelko (GO:{spec.GoId}) поза новим об'ємом NavMesh: {FmtVec3(op.NewPos)}.");
                        }
                        VillagerView omVv = go.GetComponent<VillagerView>();
                        if (omVv == null)
                        {
                            ctx.Errors.Add($"На People/Omelko (GO:{spec.GoId}) відсутній компонент VillagerView.");
                            continue;
                        }
                        var omSo = new SerializedObject(omVv);
                        SerializedProperty spotsArr = omSo.FindProperty("spots");
                        if (spotsArr == null || !spotsArr.isArray || spotsArr.arraySize != ExpectedOmelkoSpotsCount)
                        {
                            ctx.Errors.Add($"People/Omelko.spots[] має розмір {(spotsArr != null && spotsArr.isArray ? spotsArr.arraySize : -1)}, очікується {ExpectedOmelkoSpotsCount}.");
                            continue;
                        }
                        for (int sIdx = 0; sIdx < spotsArr.arraySize; sIdx++)
                        {
                            Vector3 oldSp = spotsArr.GetArrayElementAtIndex(sIdx).vector3Value;
                            float spX = oldSp.x + DeltaX;
                            float spZ = oldSp.z + DeltaZ;
                            float spY = SampleWorldHeight(ctx.Terrain, spX, spZ);
                            Vector3 newSp = new Vector3(spX, spY, spZ);
                            if (!targetNavBounds.Contains(newSp))
                            {
                                ctx.Errors.Add($"Omelko.spots[{sIdx}] поза новим об'ємом NavMesh: {FmtVec3(newSp)}.");
                            }
                            ctx.OmelkoSpots.Add(new OmelkoSpotPlan
                            {
                                Component = omVv,
                                Index = sIdx,
                                OldPos = oldSp,
                                NewPos = newSp
                            });
                        }
                        break;
                    default:
                        op.NewPos = new Vector3(nx, demY, nz);
                        break;
                }
            }
            else if (spec.IsArchive)
            {
                archCnt++;
            }
            else
            {
                keepCnt++;
            }

            ctx.Plans.Add(op);
        }

        if (Inventory.Length != ExpectedTotalItems)
        {
            ctx.Errors.Add($"Таблиця Inventory має {Inventory.Length} записів, очікується {ExpectedTotalItems}.");
        }
        if (ctx.Errors.Count == 0)
        {
            if (moveCnt != ExpectedMoveCount) ctx.Errors.Add($"MOVE={moveCnt}, очікується {ExpectedMoveCount}.");
            if (archCnt != ExpectedArchiveCount) ctx.Errors.Add($"ARCHIVE={archCnt}, очікується {ExpectedArchiveCount}.");
            if (keepCnt != ExpectedKeepCount) ctx.Errors.Add($"KEEP={keepCnt}, очікується {ExpectedKeepCount}.");
            if (wildAgentCnt != ExpectedWildAgentsCount) ctx.Errors.Add($"Wild agents={wildAgentCnt}, очікується {ExpectedWildAgentsCount}.");
            if (skyBirdMoveCnt != ExpectedVillageSkyBirdsCount) ctx.Errors.Add($"Village SkyBirds={skyBirdMoveCnt}, очікується {ExpectedVillageSkyBirdsCount}.");
            if (ctx.OmelkoSpots.Count != ExpectedOmelkoSpotsCount) ctx.Errors.Add($"Omelko spots={ctx.OmelkoSpots.Count}, очікується {ExpectedOmelkoSpotsCount}.");
        }

        ctx.Passed = ctx.Errors.Count == 0;
        return ctx;
    }

    // ========================================================================
    // POST-EXECUTION CHECKS
    // ========================================================================
    private static List<string> RunPostExecutionChecks(PlanContext ctx, GameObject forestArchiveGo, GameObject riverArchiveGo)
    {
        var postErrors = new List<string>();
        Bounds newNavBounds = new Bounds(ctx.NavMesh.NewCenter, ctx.NavMesh.NewSize);

        int movedVerified = 0;
        int archivedVerified = 0;
        int keptVerified = 0;
        int agentsInVolume = 0;

        for (int i = 0; i < ctx.Plans.Count; i++)
        {
            ObjectPlan op = ctx.Plans[i];
            if (op.Spec.IsMove)
            {
                Vector3 curPos = op.Go.transform.position;
                if (!ApproxVec3(curPos, op.NewPos, PostCheckTolerance))
                {
                    postErrors.Add($"MOVE GO:{op.Spec.GoId} ({op.Spec.ExpectedPath}) pos={FmtVec3(curPos)}, очікувалося {FmtVec3(op.NewPos)}.");
                }
                if (curPos.x < TerrainMinBound || curPos.x > TerrainMaxBound || curPos.z < TerrainMinBound || curPos.z > TerrainMaxBound)
                {
                    postErrors.Add($"MOVE GO:{op.Spec.GoId} поза ±4100: {FmtVec3(curPos)}.");
                }
                if (Quaternion.Angle(op.Go.transform.rotation, op.OldRot) > 0.001f)
                {
                    postErrors.Add($"MOVE GO:{op.Spec.GoId} змінив Rotation.");
                }
                if (!ApproxVec3(op.Go.transform.localScale, op.OldScale, PostCheckTolerance))
                {
                    postErrors.Add($"MOVE GO:{op.Spec.GoId} змінив Scale.");
                }
                if (op.Spec.Kind == ActionKind.MoveWildAgent)
                {
                    if (newNavBounds.Contains(curPos)) agentsInVolume++;
                    else postErrors.Add($"Wild агент GO:{op.Spec.GoId} поза новим NavMesh об'ємом: {FmtVec3(curPos)}.");
                }
                if (op.Spec.Kind == ActionKind.MoveSkyBird && op.SkyBirdComp != null)
                {
                    var sbSo = new SerializedObject(op.SkyBirdComp);
                    Vector3 nowCentre = sbSo.FindProperty("centre").vector3Value;
                    if (!ApproxVec3(nowCentre, op.NewSkyCentre, PostCheckTolerance))
                    {
                        postErrors.Add($"SkyBird GO:{op.Spec.GoId} centre={FmtVec3(nowCentre)}, очікувалося {FmtVec3(op.NewSkyCentre)}.");
                    }
                }
                movedVerified++;
            }
            else if (op.Spec.IsArchive)
            {
                if (op.Go.activeInHierarchy)
                {
                    postErrors.Add($"ARCHIVE GO:{op.Spec.GoId} ({op.Spec.ExpectedPath}) залишився activeInHierarchy=true.");
                }
                if (!ApproxVec3(op.Go.transform.position, op.OldPos, PostCheckTolerance))
                {
                    postErrors.Add($"ARCHIVE GO:{op.Spec.GoId} змінив світову позицію: {FmtVec3(op.OldPos)} -> {FmtVec3(op.Go.transform.position)}.");
                }
                if (op.Spec.Kind == ActionKind.ArchiveForestRim && op.Go.transform.parent != forestArchiveGo.transform)
                {
                    postErrors.Add($"ARCHIVE GO:{op.Spec.GoId} не в {ForestArchiveName}.");
                }
                if (op.Spec.Kind == ActionKind.ArchiveRiver && op.Go.transform.parent != riverArchiveGo.transform)
                {
                    postErrors.Add($"ARCHIVE GO:{op.Spec.GoId} не в {RiverArchiveName}.");
                }
                if (op.Spec.Kind == ActionKind.ArchiveFloodplain && op.Go.transform.parent != ctx.FloodplainRoot.transform)
                {
                    postErrors.Add($"ARCHIVE GO:{op.Spec.GoId} не в {FloodplainRootName}.");
                }
                archivedVerified++;
            }
            else
            {
                if (!ApproxVec3(op.Go.transform.position, op.OldPos, PostCheckTolerance) ||
                    Quaternion.Angle(op.Go.transform.rotation, op.OldRot) > 0.001f ||
                    !ApproxVec3(op.Go.transform.localScale, op.OldScale, PostCheckTolerance) ||
                    op.Go.activeSelf != op.OldActiveSelf)
                {
                    postErrors.Add($"KEEP GO:{op.Spec.GoId} ({op.Spec.ExpectedPath}) змінився під час EXECUTE.");
                }
                keptVerified++;
            }
        }

        // Verify counts
        if (movedVerified != ExpectedMoveCount) postErrors.Add($"Постперевірка MOVE={movedVerified}, очікувалося {ExpectedMoveCount}.");
        if (archivedVerified != ExpectedArchiveCount) postErrors.Add($"Постперевірка ARCHIVE={archivedVerified}, очікувалося {ExpectedArchiveCount}.");
        if (keptVerified != ExpectedKeepCount) postErrors.Add($"Постперевірка KEEP={keptVerified}, очікувалося {ExpectedKeepCount}.");
        if (agentsInVolume != ExpectedWildAgentsCount) postErrors.Add($"Постперевірка агентів у NavMesh={agentsInVolume}/{ExpectedWildAgentsCount}.");
        if (forestArchiveGo.transform.childCount != ExpectedArchiveForestCount) postErrors.Add($"Forest_LegacyRim.childCount={forestArchiveGo.transform.childCount}, очікувалося {ExpectedArchiveForestCount}.");
        if (riverArchiveGo.transform.childCount != ExpectedArchiveRiverCount) postErrors.Add($"Legacy_River_Archive.childCount={riverArchiveGo.transform.childCount}, очікувалося {ExpectedArchiveRiverCount}.");
        if (ctx.FloodplainRoot.activeSelf) postErrors.Add($"{FloodplainRootName} залишився активним.");

        // Verify People/Omelko 4 spots[]
        if (ctx.OmelkoSpots.Count == ExpectedOmelkoSpotsCount)
        {
            var omSo = new SerializedObject(ctx.OmelkoSpots[0].Component);
            SerializedProperty arr = omSo.FindProperty("spots");
            for (int i = 0; i < ctx.OmelkoSpots.Count; i++)
            {
                Vector3 now = arr.GetArrayElementAtIndex(ctx.OmelkoSpots[i].Index).vector3Value;
                if (!ApproxVec3(now, ctx.OmelkoSpots[i].NewPos, PostCheckTolerance))
                {
                    postErrors.Add($"Omelko.spots[{i}]={FmtVec3(now)}, очікувалося {FmtVec3(ctx.OmelkoSpots[i].NewPos)}.");
                }
            }
        }

        // Verify 3 Supiy_Relief_Modifier anchors untouched
        for (int i = 0; i < ctx.AnchorSnapshots.Count; i++)
        {
            AnchorSnapshot a = ctx.AnchorSnapshots[i];
            if (!ApproxVec3(a.Go.transform.position, a.Pos, PostCheckTolerance) ||
                Quaternion.Angle(a.Go.transform.rotation, a.Rot) > 0.001f ||
                !ApproxVec3(a.Go.transform.localScale, a.Scale, PostCheckTolerance) ||
                a.Go.activeSelf != a.ActiveSelf)
            {
                postErrors.Add($"Якір переправи Supiy GO:{a.GoId} змінився!");
            }
        }

        // Verify Ground/NavMesh center, size, and untouched NavMeshData
        NavMeshSurface s = ctx.NavMesh.Surface;
        if (!ApproxVec3(s.center, ctx.NavMesh.NewCenter, PostCheckTolerance))
            postErrors.Add($"Ground/NavMesh.center={FmtVec3(s.center)}, очікувалося {FmtVec3(ctx.NavMesh.NewCenter)}.");
        if (!ApproxVec3(s.size, ctx.NavMesh.NewSize, PostCheckTolerance))
            postErrors.Add($"Ground/NavMesh.size={FmtVec3(s.size)}, очікувалося {FmtVec3(ctx.NavMesh.NewSize)}.");
        if (s.collectObjects != ctx.NavMesh.CollectBefore)
            postErrors.Add($"Ground/NavMesh.collectObjects змінився.");
        if (s.useGeometry != ctx.NavMesh.GeometryBefore)
            postErrors.Add($"Ground/NavMesh.useGeometry змінився.");
        if (s.navMeshData != ctx.NavMesh.NavMeshDataBefore)
            postErrors.Add("Ground/NavMesh.navMeshData змінився (асет NavMeshData не повинен змінюватися).");

        return postErrors;
    }

    // ========================================================================
    // CSV LOGGING (E:\Usivka3D\D05A_Logs\D05B_<Mode>_<timestamp>.csv)
    // ========================================================================
    private static string WriteCsvLog(string modeTag, PlanContext ctx)
    {
        Directory.CreateDirectory(ExternalLogDir);
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        string filePath = Path.Combine(ExternalLogDir, $"{LogFilePrefix}{modeTag}_{stamp}.csv");

        var sb = new StringBuilder(262144);
        sb.AppendLine("RowType,GoId,HierarchyPath,Category,Subcategory,ActionKind,OldX,OldY,OldZ,NewX,NewY,NewZ,SampleDemY,YOffset,Note");

        for (int i = 0; i < ctx.Plans.Count; i++)
        {
            ObjectPlan op = ctx.Plans[i];
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "OBJECT,{0},{1},{2},{3},{4},{5:F4},{6:F4},{7:F4},{8:F4},{9:F4},{10:F4},{11:F4},{12:F3},{13}",
                op.Spec.GoId,
                CsvEscape(op.Spec.ExpectedPath),
                CsvEscape(op.Spec.Category),
                CsvEscape(op.Spec.Subcategory),
                op.Spec.Kind,
                op.OldPos.x, op.OldPos.y, op.OldPos.z,
                op.NewPos.x, op.NewPos.y, op.NewPos.z,
                op.SampleDemY,
                op.YOffset,
                CsvEscape(op.Note)));
        }

        for (int i = 0; i < ctx.OmelkoSpots.Count; i++)
        {
            OmelkoSpotPlan sp = ctx.OmelkoSpots[i];
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "OMELKO_SPOT,1615300703,People/Omelko,E_Omelko_Homestead,VillagerView.spots[{0}],MoveOmelkoSpot,{1:F4},{2:F4},{3:F4},{4:F4},{5:F4},{6:F4},{5:F4},0.000,Synced Omelko waypoint",
                sp.Index,
                sp.OldPos.x, sp.OldPos.y, sp.OldPos.z,
                sp.NewPos.x, sp.NewPos.y, sp.NewPos.z));
        }

        if (ctx.NavMesh != null)
        {
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "NAVMESH_ZONE,{0},{1},G_Ground_Pier,NavMeshSurface,ExpandVolume,{2:F3},{3:F3},{4:F3},{5:F3},{6:F3},{7:F3},0.0000,0.000,{8}",
                NavMeshGoId,
                CsvEscape(NavMeshExpectedPath),
                ctx.NavMesh.OldCenter.x, ctx.NavMesh.OldCenter.y, ctx.NavMesh.OldCenter.z,
                ctx.NavMesh.NewCenter.x, ctx.NavMesh.NewCenter.y, ctx.NavMesh.NewCenter.z,
                CsvEscape($"Size {FmtVec3(ctx.NavMesh.OldSize)} -> {FmtVec3(ctx.NavMesh.NewSize)}; NavMeshData={ctx.NavMesh.NavMeshDataPath} (untouched, manual Bake)")));
        }

        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return filePath;
    }

    // ========================================================================
    // CONSOLE LOGGING & HELPERS
    // ========================================================================
    private static void LogSuccess(string title, PlanContext ctx, string csvPath, bool executed)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== {LogPrefix} {title} ===");
        sb.AppendLine($"Сцена: {ctx.ActiveScene.path} | Terrain: {ctx.Terrain.name} (GO:{ExpectedTerrainGoId}, pos={FmtVec3(ctx.Terrain.transform.position)}, size={FmtVec3(ctx.Terrain.terrainData.size)})");
        sb.AppendLine($"Підсумок: MOVE={ExpectedMoveCount} | ARCHIVE={ExpectedArchiveCount} (Forest_LegacyRim={ExpectedArchiveForestCount}, Legacy_River_Archive={ExpectedArchiveRiverCount}, Floodplain_Settlements={ExpectedArchiveFloodplainCount}) | KEEP={ExpectedKeepCount} (+3 анкери Supiy)");
        sb.AppendLine($"Додатково: 20/20 Wild агентів у новому об'ємі NavMesh | People/Omelko + 4 spots[] | 5 сільських SkyBird.centre");
        sb.AppendLine($"Ground/NavMesh: center {FmtVec3(ctx.NavMesh.OldCenter)} -> {FmtVec3(ctx.NavMesh.NewCenter)} | size {FmtVec3(ctx.NavMesh.OldSize)} -> {FmtVec3(ctx.NavMesh.NewSize)} (БЕЗ BuildNavMesh)");
        if (executed)
        {
            sb.AppendLine("Наступні ручні кроки: Select Needs-Review Objects -> Ground/NavMesh Bake -> Ctrl+S.");
        }
        sb.AppendLine($"CSV лог: {csvPath}");
        sb.AppendLine("=====================================================================");
        Debug.Log(sb.ToString());
    }

    private static void LogFailure(string title, PlanContext ctx)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== {LogPrefix} {title} ===");
        int maxPrint = Mathf.Min(ctx.Errors.Count, 40);
        for (int i = 0; i < maxPrint; i++)
        {
            sb.AppendLine($"  [FAIL] {ctx.Errors[i]}");
        }
        if (ctx.Errors.Count > maxPrint)
        {
            sb.AppendLine($"  ... (+{ctx.Errors.Count - maxPrint} додаткових помилок)");
        }
        sb.AppendLine("=====================================================================");
        Debug.LogError(sb.ToString());
    }

    private static Dictionary<ulong, GameObject> IndexSceneByGoId(Scene scene, List<string> errors)
    {
        var map = new Dictionary<ulong, GameObject>(10000);
        GameObject[] roots = scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++)
        {
            IndexSubtree(roots[i].transform, map, errors);
        }
        return map;
    }

    private static void IndexSubtree(Transform t, Dictionary<ulong, GameObject> map, List<string> errors)
    {
        if (t == null) return;
        ulong id = GlobalObjectId.GetGlobalObjectIdSlow(t.gameObject).targetObjectId;
        if (id != 0UL)
        {
            if (map.TryGetValue(id, out GameObject existing) && existing != t.gameObject)
            {
                errors.Add($"Колізія targetObjectId={id} між '{GetHierarchyPath(existing.transform)}' та '{GetHierarchyPath(t)}'.");
            }
            else
            {
                map[id] = t.gameObject;
            }
        }
        for (int i = 0; i < t.childCount; i++)
        {
            IndexSubtree(t.GetChild(i), map, errors);
        }
    }

    private static bool TryResolveWithPath(Dictionary<ulong, GameObject> byId, ulong goId, string expectedPath, List<string> errors, out GameObject go)
    {
        if (!byId.TryGetValue(goId, out go) || go == null)
        {
            errors.Add($"Не знайдено {expectedPath} за GO ID={goId}.");
            return false;
        }
        string actualPath = GetHierarchyPath(go.transform);
        if (!string.Equals(actualPath, expectedPath, StringComparison.Ordinal))
        {
            errors.Add($"Невідповідність HierarchyPath для GO:{goId}: фактично '{actualPath}', очікувалося '{expectedPath}'.");
            return false;
        }
        return true;
    }

    private static float SampleWorldHeight(Terrain terrain, float wx, float wz)
    {
        return terrain.SampleHeight(new Vector3(wx, 0.0f, wz)) + terrain.transform.position.y;
    }

    private static bool ApproxVec3(Vector3 a, Vector3 b, float tol)
    {
        return Mathf.Abs(a.x - b.x) <= tol &&
               Mathf.Abs(a.y - b.y) <= tol &&
               Mathf.Abs(a.z - b.z) <= tol;
    }

    private static string GetHierarchyPath(Transform t)
    {
        var parts = new List<string>();
        Transform cur = t;
        while (cur != null)
        {
            parts.Add(cur.name);
            cur = cur.parent;
        }
        parts.Reverse();
        return string.Join("/", parts);
    }

    private static string FmtVec3(Vector3 v)
    {
        return string.Format(CultureInfo.InvariantCulture, "({0:F3}, {1:F3}, {2:F3})", v.x, v.y, v.z);
    }

    private static string CsvEscape(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        if (value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0)
        {
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
        return value;
    }

    // ========================================================================
    // EMBEDDED VERIFIED INVENTORY (1,742 ITEMS = 1,081 MOVE + 650 ARCHIVE + 11 KEEP)
    // Generated deterministically from E:\Usivka3D\D05B_A_Full_Plan.csv
    // ========================================================================
    private static readonly ItemSpec[] Inventory =
    {
        new ItemSpec(201164055UL, "Floodplain_Settlements/Settlement_StaryiBykiv", "H_Misc", "Floodplain_Settlement_Placeholder", ActionKind.ArchiveFloodplain),
        new ItemSpec(444857764UL, "Floodplain_Settlements/Settlement_Cherevky", "H_Misc", "Floodplain_Settlement_Placeholder", ActionKind.ArchiveFloodplain),
        new ItemSpec(591755726UL, "Floodplain_Settlements/Settlement_Usivka", "H_Misc", "Floodplain_Settlement_Placeholder", ActionKind.ArchiveFloodplain),
        new ItemSpec(1405117217UL, "Floodplain_Settlements/Settlement_Zghurivka", "H_Misc", "Floodplain_Settlement_Placeholder", ActionKind.ArchiveFloodplain),
        new ItemSpec(1645317838UL, "Floodplain_Settlements/Settlement_NovyiBykiv", "H_Misc", "Floodplain_Settlement_Placeholder", ActionKind.ArchiveFloodplain),
        new ItemSpec(2051353UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(5340847UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(6520516UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(9813378UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(12571263UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(14352955UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(18434958UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(28146808UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(32018160UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(34926571UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(35918405UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(38911795UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(42348696UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(47097305UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(47869331UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(52408680UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(53380763UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(56889711UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(61221961UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(67013325UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(79063928UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(80919552UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(81622362UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(81787472UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(85604364UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(91927320UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(93105029UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(93282175UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(93548853UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(96577516UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(102642221UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(102981510UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(105126368UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(110447400UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(117845288UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(119230585UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(123979278UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(134243059UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(135402704UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(136330799UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(138551875UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(138557771UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(142285726UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(146244491UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(151028259UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(153545517UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(159120326UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(159386455UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(170300302UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(182931414UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(187252090UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(189999661UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(191046742UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(194663285UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(199720515UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(200037758UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(207412611UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(213056448UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(215000180UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(216108444UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(217091608UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(217391419UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(218863579UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(220022883UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(224452401UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(224648832UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(225055283UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(226076775UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(227597911UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(229422264UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(239983840UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(242466013UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(245333023UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(249006875UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(251342930UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(252270103UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(253697190UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(254285180UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(256053086UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(257574319UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(259139804UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(262439787UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(268959486UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(271591857UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(271639257UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(285288593UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(290887908UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(301016362UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(303279829UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(308996869UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(311380410UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(314928458UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(317054172UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(318872428UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(320945683UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(321258233UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(321283768UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(325193086UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(325563649UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(326506180UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(327813315UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(332134768UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(332594440UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(339235019UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(341224405UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(348354450UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(356760522UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(360437195UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(366502936UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(367099178UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(368709582UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(386426631UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(387565657UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(387988524UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(392528529UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(396511913UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(401891879UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(406269461UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(408374385UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(417989117UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(419098548UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(423697234UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(424396487UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(424629475UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(427748871UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(430291527UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(432423380UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(443163649UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(443503949UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(449404617UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(453306843UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(454629211UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(456742160UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(470720426UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(479553139UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(480363222UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(480510261UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(481555903UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(503449672UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(503475154UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(503746356UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(510204469UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(522526462UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(525866900UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(527366900UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(532467661UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(534631504UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(536886168UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(536901575UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(540897113UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(542845102UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(545319686UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(545979105UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(547692236UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(556820130UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(561412465UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(565835099UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(569595511UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(569826381UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(572093138UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(573147006UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(574130865UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(580414929UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(587217828UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(594111477UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(594319158UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(601280686UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(604764480UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(614801087UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(619834369UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(622956875UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(627062558UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(628250835UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(635609034UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(644232118UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(644469139UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(646743579UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(650521736UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(655739072UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(658842704UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(659958918UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(661912420UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(669377766UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(670207686UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(673115218UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(675780399UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(676687666UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(680822298UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(682803984UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(694753157UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(703565311UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(706066867UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(710099827UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(711916707UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(713604693UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(716534960UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(717595495UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(719568774UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(722500088UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(726918960UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(729693588UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(731844756UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(733550173UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(733972743UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(734256171UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(734604958UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(740016135UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(746421106UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(747922046UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(750003722UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(752141125UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(763344872UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(769211575UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(778044140UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(782223460UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(782454565UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(783627989UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(785586717UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(785684571UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(791168166UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(791979344UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(796528456UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(797876187UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(800053478UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(800304148UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(801224439UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(804754956UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(809551404UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(812298176UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(816121426UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(820411486UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(831152110UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(832209189UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(839734362UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(860771110UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(862093823UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(872343336UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(880435026UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(887474607UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(890210213UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(891337916UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(892907750UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(896584991UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(899058381UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(905328561UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(909541426UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(909818733UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(909990561UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(910086297UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(912453014UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(912484767UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(918366950UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(923357821UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(932270657UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(937422234UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(937456500UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(948637890UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(955332405UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(958064475UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(959343383UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(960086866UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(960385301UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(962790094UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(964119371UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(966040517UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(971975307UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(974267998UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(974892647UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(985269112UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(998146480UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1006358563UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1013230546UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1015026311UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1016255410UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1028253689UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1028272304UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1037941482UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1039178010UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1048798492UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1049792986UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1051508071UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1052608118UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1063295361UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1064323581UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1064326514UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1067774919UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1070312087UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1074046558UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1077090714UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1087651389UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1092886284UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1101347084UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1102292473UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1115989846UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1121766364UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1126719455UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1131357148UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1133651221UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1136538354UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1136613636UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1140532244UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1140940958UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1141289502UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1143492668UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1146035437UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1149282225UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1160267782UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1163525911UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1164807710UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1165614610UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1168873170UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1182276946UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1185012511UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1186851657UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1188250134UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1195557424UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1200897827UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1209535886UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1215369452UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1221514795UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1221918115UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1226602792UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1229945659UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1241384488UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1242497853UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1248403452UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1248729347UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1257849066UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1260126372UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1262262444UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1276589956UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1278326790UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1278803506UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1282768778UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1287138172UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1289227059UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1291380614UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1292743591UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1298394267UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1300784946UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1301819521UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1306526036UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1308403623UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1312441287UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1315936444UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1317573446UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1330525091UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1336546720UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1345900390UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1351711729UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1354748101UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1355518849UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1360700947UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1367660195UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1372574162UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1373702771UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1383846784UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1390702591UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1391003373UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1395366498UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1411981716UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1412405586UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1416025288UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1431742570UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1433503539UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1451063474UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1455895547UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1456617067UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1461116686UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1464660346UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1466641386UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1468613629UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1472355552UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1472749416UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1475765161UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1477497303UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1498463877UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1513416889UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1514740917UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1522296118UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1523893936UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1527643363UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1528262602UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1529240894UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1530115071UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1530719943UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1531106920UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1533712402UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1534786328UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1542093541UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1544478082UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1545128030UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1557397767UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1561498013UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1573054734UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1575102229UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1577726420UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1579027443UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1590141322UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1592437766UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1593260803UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1594782337UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1595513869UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1597964014UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1604563045UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1606239099UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1613799806UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1628731036UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1633042089UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1633464661UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1638580159UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1643711946UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1647895950UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1650565042UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1652359068UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1653675096UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1656588259UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1661377345UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1666811624UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1669278077UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1669446408UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1670728614UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1672448137UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1677338542UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1685352130UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1688970374UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1690309706UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1704103717UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1704609696UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1709197953UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1715821663UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1718433039UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1719027417UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1719847537UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1722420663UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1727279972UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1730145881UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1730696223UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1731002430UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1734721803UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1736519007UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1750765902UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1752840950UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1752980547UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1754734772UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1755061551UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1758975569UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1759010746UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1768205967UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1769216170UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1774464418UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1779487299UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1779499212UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1781536478UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1782216289UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1794716202UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1796378719UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1797470828UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1798943358UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1799538112UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1799584753UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1802548553UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1807775869UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1815236400UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1821463239UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1831030975UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1837158628UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1841725621UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1849026422UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1849752149UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1857367611UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1859808686UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1865522142UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1868239034UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1873721256UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1874568488UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1875602764UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1875736729UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1883630251UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1894942006UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1894996345UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1904515916UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1918613421UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1918712237UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1922146530UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1924427108UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1930201651UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1932419396UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1933265744UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1934043826UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1934190663UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1938554704UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1941271325UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1941653372UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1941932667UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1943015008UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1946908299UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1953512484UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1954382134UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1962043170UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1975799042UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1980634078UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1984677516UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1985201112UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1989320791UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1995666506UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1997663481UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2000892290UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2011550922UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2024942132UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2025014616UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2030503549UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2033883963UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2035436950UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2036222068UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2040397214UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2044695954UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2045251592UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2048525566UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2060402464UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2064469909UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2065728632UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2066680528UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2066708233UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2069343235UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2070040374UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2075028894UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2079224328UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2081040084UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2081642760UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2082713930UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2083035469UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2085164207UL, "Forest/NormalTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2086768624UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2088420428UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2090047357UL, "Forest/CommonTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2090419049UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2092183887UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2092721091UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2095760643UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2096202339UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2100133690UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2106949760UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2109135506UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2109341964UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2114211416UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2127936308UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2128111072UL, "Forest/BirchTree_2", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2129120579UL, "Forest/Pine_5", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(2146311328UL, "Forest/BirchTree_1", "B_Forest", "DecorTree_LegacyRim", ActionKind.ArchiveForestRim),
        new ItemSpec(1385969UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(11281910UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(18140715UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(39044998UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(45918570UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(67589274UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(100428930UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(137713964UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(244107632UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(254767935UL, "Village/Lamp", "A2_PierLamps", "PierLighting", ActionKind.ArchiveRiver),
        new ItemSpec(299813446UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(312792358UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(342457503UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(358899988UL, "Wild/SkyBird", "F_SkyBird", "River_SkyBird", ActionKind.ArchiveRiver),
        new ItemSpec(411673361UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(423419838UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(423852029UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(428748194UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(475977083UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(553561947UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(572437293UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(588924925UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(590060319UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(594150543UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(619042454UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(676816175UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(677012491UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(692303224UL, "Ground/FishingWater", "G_Ground_Pier", "OldFishingWater", ActionKind.ArchiveRiver),
        new ItemSpec(694815533UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(703247602UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(729523873UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(739854412UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(757075888UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(764259748UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(780422067UL, "Village/Pier", "G_Ground_Pier", "OldPier", ActionKind.ArchiveRiver),
        new ItemSpec(804774002UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(815458041UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(820079602UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(820867622UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(843735754UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(857939957UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(945630654UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(984997518UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1105055152UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1119965024UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1137299648UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1156716902UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1167866411UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1188205553UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1237266521UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1292987753UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1293018263UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1331970446UL, "Wild/SkyBird", "F_SkyBird", "River_SkyBird", ActionKind.ArchiveRiver),
        new ItemSpec(1346674012UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1360172574UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1366062398UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1366194467UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1368351625UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1372061344UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1437229951UL, "Wild/SkyBird", "F_SkyBird", "River_SkyBird", ActionKind.ArchiveRiver),
        new ItemSpec(1453263968UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1458776223UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1489301670UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1529654047UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1560579835UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1562015724UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1572725195UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1582273909UL, "Wild/SkyBird", "F_SkyBird", "River_SkyBird", ActionKind.ArchiveRiver),
        new ItemSpec(1612737204UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1654696985UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1701719797UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1702894371UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1725087735UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1737085642UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1737498310UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1759905104UL, "Village/LampPost", "A2_PierLamps", "PierLighting", ActionKind.ArchiveRiver),
        new ItemSpec(1776842311UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1797904786UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1826490800UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1829071060UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1874109146UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1896062156UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1896660007UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1901261373UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1960981483UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(1977501511UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(2008849767UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(2011165359UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(2030699648UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(2036871807UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(2037456966UL, "Ground/River", "G_Ground_Pier", "OldRiver", ActionKind.ArchiveRiver),
        new ItemSpec(2054505204UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(2066583858UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(2113578418UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(2114988089UL, "Ground/TallGrass", "G_Ground_Pier", "TallGrass_River", ActionKind.ArchiveRiver),
        new ItemSpec(83086410UL, "Supiy_Relief_Modifier", "H_Misc", "Supiy_Relief_Modifier", ActionKind.Keep),
        new ItemSpec(290478246UL, "Ground/Edge", "G_Ground_Pier", "WorldEdge_Active", ActionKind.Keep),
        new ItemSpec(359469474UL, "Ground/Edge", "G_Ground_Pier", "WorldEdge_Active", ActionKind.Keep),
        new ItemSpec(524588127UL, "Ground/Edge", "G_Ground_Pier", "CoastalBarrier_Disabled", ActionKind.Keep),
        new ItemSpec(783325500UL, "Ground/Edge", "G_Ground_Pier", "WorldEdge_Active", ActionKind.Keep),
        new ItemSpec(825985964UL, "Ground/Edge", "G_Ground_Pier", "CoastalBarrier_Disabled", ActionKind.Keep),
        new ItemSpec(1127944621UL, "Ground/Edge", "G_Ground_Pier", "WorldEdge_Active", ActionKind.Keep),
        new ItemSpec(1452316042UL, "Stump", "H_Misc", "Stump_Template", ActionKind.Keep),
        new ItemSpec(1908145494UL, "Ground/NavMesh", "G_Ground_Pier", "NavMeshSurface", ActionKind.Keep),
        new ItemSpec(1962575411UL, "Ground/Edge", "G_Ground_Pier", "CoastalBarrier_Disabled", ActionKind.Keep),
        new ItemSpec(2024768204UL, "Ground/Edge", "G_Ground_Pier", "CoastalBarrier_Disabled", ActionKind.Keep),
        new ItemSpec(1543988518UL, "Village/Lamp", "D_Camp", "Lamp", ActionKind.MoveCampLamp),
        new ItemSpec(1160020UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2140587UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(4135740UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(13325604UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(14238124UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(15145557UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(15510479UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(15905971UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(17866780UL, "Forest/Ялина густа (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(18857895UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(19776336UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(20937427UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(21120847UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(23642508UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(28187453UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(28910485UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(31706671UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(33087998UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(34160221UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(35605771UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(39709103UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(45381243UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(45840595UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(48866007UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(50783664UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(50909861UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(55801711UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(57504048UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(57665295UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(58354935UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(62914993UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(63240715UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(63725927UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(65314325UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(66504445UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(67545429UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(70188965UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(72066974UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(73930184UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(77739534UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(77774332UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(83030110UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(84296667UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(87366416UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(89650732UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(91236471UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(94103588UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(97458926UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(107517190UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(109002444UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(109583824UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(117881305UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(118488457UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(119984153UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(122192630UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(123526965UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(126499170UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(126920956UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(128219560UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(134815264UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(137619119UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(142896008UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(144094393UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(145516597UL, "Forest/Forage blackberry", "B_Forest", "Forage", ActionKind.MoveForestStd),
        new ItemSpec(147275899UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(156097192UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(157514909UL, "Forest/Forage flax", "B_Forest", "Forage", ActionKind.MoveForestStd),
        new ItemSpec(157998605UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(160615377UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(161427161UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(167476215UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(169947749UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(171678347UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(179116536UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(179486375UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(182818032UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(183686166UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(185224767UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(186245219UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(189571901UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(192235640UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(195570970UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(195765604UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(196630432UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(198018987UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(199329613UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(200787385UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(201665642UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(201800175UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(201811739UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(204238650UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(209319916UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(212752178UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(224377478UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(224772447UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(226368915UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(227303197UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(227504293UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(229171292UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(229778969UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(234293717UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(234881553UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(236252166UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(236554627UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(237777659UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(238133042UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(242801700UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(243748211UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(247607328UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(249369289UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(249573812UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(250170368UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(251049946UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(251511178UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(252752930UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(254463005UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(255439464UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(257879431UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(262904320UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(266572814UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(266972133UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(267952265UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(268979479UL, "Forest/Акація дібровна (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(269412153UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(274590193UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(281269338UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(282487678UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(283499142UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(287863827UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(289354117UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(294580567UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(294830145UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(296675007UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(298220832UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(299166496UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(300401043UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(300930445UL, "Forest/Forage blackberry", "B_Forest", "Forage", ActionKind.MoveForestStd),
        new ItemSpec(301136122UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(302283669UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(306152325UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(307456704UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(314462171UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(318732728UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(320677453UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(322165639UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(323673459UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(325655794UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(327625379UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(330323518UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(335464825UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(337472993UL, "Forest/Forage blackberry", "B_Forest", "Forage", ActionKind.MoveForestStd),
        new ItemSpec(337939169UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(338786769UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(339739401UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(342689385UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(343476240UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(344939701UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(352876808UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(355413373UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(355715516UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(359036012UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(359594529UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(360216226UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(363719357UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(363789789UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(372064872UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(372352907UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(376514619UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(378057586UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(380481673UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(381334178UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(381630195UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(384400327UL, "Forest/Forage blackberry", "B_Forest", "Forage", ActionKind.MoveForestStd),
        new ItemSpec(385065694UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(388642385UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(389219248UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(391574513UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(393834330UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(394646128UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(395418247UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(402786438UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(404985344UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(406391461UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(407596112UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(408333887UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(411956737UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(413062048UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(413963577UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(423402517UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(425380432UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(426759832UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(431736601UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(434821487UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(440408871UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(440698238UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(445388223UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(446159803UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(447504117UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(448664483UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(455910005UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(456259010UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(456420881UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(457735722UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(458123537UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(460425842UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(460724349UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(460887268UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(464234823UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(470283483UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(471181714UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(472014345UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(473715640UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(474362153UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(475598561UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(479312146UL, "Forest/Ялина гірська (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(480611157UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(482058484UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(488478456UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(489258781UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(489895519UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(493222382UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(497516182UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(498117250UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(499528026UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(500166627UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(500462892UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(500652770UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(503213861UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(503269458UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(505175986UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(505763073UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(508425305UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(512651492UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(514177258UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(515075754UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(515088602UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(515109566UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(517966437UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(518656389UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(519943020UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(522358158UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(523601188UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(524218333UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(525128446UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(529983810UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(532029022UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(532933120UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(533992144UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(537990898UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(538189993UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(538849571UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(539438934UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(540119564UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(542062228UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(546095924UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(546544578UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(548532549UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(549116557UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(551752945UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(552262399UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(552566625UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(554750762UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(557040777UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(559322089UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(559822214UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(562981155UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(565826904UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(566765290UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(569674350UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(570400361UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(571572420UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(571742333UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(575527794UL, "Forest/Forage mushrooms", "B_Forest", "Forage", ActionKind.MoveForestStd),
        new ItemSpec(578276308UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(578665637UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(578917158UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(579385291UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(580484125UL, "Forest/Forage blackberry", "B_Forest", "Forage", ActionKind.MoveForestStd),
        new ItemSpec(580904554UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(583309082UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(586134850UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(587829139UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(587925788UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(592447146UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(592499115UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(597197610UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(602923681UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(604864545UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(605168026UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(605211163UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(605395486UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(605921595UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(606729808UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(607005701UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(607121209UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(609719749UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(610885311UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(612140171UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(619405461UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(621749368UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(623840029UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(626291401UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(632918201UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(635953539UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(636789799UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(636934143UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(641463388UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(644473059UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(645304082UL, "Forest/Forage blackberry", "B_Forest", "Forage", ActionKind.MoveForestStd),
        new ItemSpec(646416120UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(647145242UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(649979162UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(650509076UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(651673197UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(651922286UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(653447078UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(654119483UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(654554753UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(658238259UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(659820630UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(662431199UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(663601738UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(665783793UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(666084439UL, "Forest/Сосна вікова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(666485128UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(668472593UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(668577194UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(669363193UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(670920794UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(673449326UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(675518240UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(676857556UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(682659545UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(687515534UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(688440094UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(688815823UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(689077435UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(691456519UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(691485869UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(692024387UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(693193529UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(693944991UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(695102837UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(695629286UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(698291224UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(701484464UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(703973514UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(705760085UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(709026627UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(711077289UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(716678242UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(719522400UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(719584418UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(722570289UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(724569528UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(729296893UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(730337807UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(735815888UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(736825568UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(743508753UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(747621645UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(747947526UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(749688435UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(753155183UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(757453720UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(760427423UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(761295919UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(761863903UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(762005529UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(762973235UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(763548185UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(765726897UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(769425774UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(771608211UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(772623480UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(779252615UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(782848465UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(789874858UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(797936669UL, "Forest/Сосна висока (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(800098466UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(803729268UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(804204611UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(805657983UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(806681197UL, "Forest/Forage st_johns_wort", "B_Forest", "Forage", ActionKind.MoveForestStd),
        new ItemSpec(808742571UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(810438415UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(811076781UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(811221258UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(811313192UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(812572215UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(816230946UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(817486123UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(818663356UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(818748320UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(819466011UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(823155067UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(823387172UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(824493945UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(828027143UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(832313201UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(834156422UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(836563772UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(836801415UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(839308392UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(840814388UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(842717411UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(857955724UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(858261220UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(862254088UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(863542186UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(864071986UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(864633245UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(867237327UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(868630461UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(872460909UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(875496596UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(878365566UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(879389601UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(881898741UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(884075115UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(885399155UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(886008407UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(893201508UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(894980657UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(896121794UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(896539152UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(900188674UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(901758469UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(904662681UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(906574459UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(909344882UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(910739522UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(912268673UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(913287528UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(914136383UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(914188968UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(914259938UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(915124176UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(916265984UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(921590606UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(923025742UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(923620056UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(927436201UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(929172348UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(933756025UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(936071884UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(936925964UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(938183687UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(938503698UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(941970545UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(952108885UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(953071975UL, "Forest/Forage st_johns_wort", "B_Forest", "Forage", ActionKind.MoveForestStd),
        new ItemSpec(954828334UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(955783810UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(955887622UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(957996906UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(961114525UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(961815255UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(962553367UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(962950058UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(963004130UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(968102348UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(968512668UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(969358203UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(970162151UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(974449095UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(978572374UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(980133125UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(980938364UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(983811712UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(984757269UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(987336473UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(990670310UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(991325167UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(991607299UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(992757036UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(994738475UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(998177308UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1002313263UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1007844879UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1011708587UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1015547521UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1015733627UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1018068445UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1019676615UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1019881818UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1022052079UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1023417189UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1028543397UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1029486340UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1029959375UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1031139086UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1033037384UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1033388567UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1033762645UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1034429995UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1037020688UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1038158698UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1039108609UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1039503186UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1041566362UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1042870345UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1043977655UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1045506554UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1046498960UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1048133778UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1049359547UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1056660724UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1058613456UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1060677637UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1061034238UL, "Forest/Сосна корабельна (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1062301988UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1064710829UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1068742776UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1069427711UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1070804875UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1073698017UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1074450256UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1075376487UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1076975738UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1078893760UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1083711336UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1085003264UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1085755298UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1086944599UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1089319747UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1091514412UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1091993679UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1092742510UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1094700347UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1094805353UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1097439080UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1100975019UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1108796527UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1109422635UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1112131782UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1112224539UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1115601795UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1115965806UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1116261620UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1116325885UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1118106204UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1121836085UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1124098655UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1124584427UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1125917711UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1126270593UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1128483440UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1129345930UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1131383966UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1135829805UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1137772033UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1138619092UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1139239740UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1141022901UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1141579104UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1142348872UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1144585246UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1144797698UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1144910408UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1146614632UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1150659482UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1151618428UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1157805432UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1160459574UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1161314498UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1166981962UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1170648126UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1171958881UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1172239605UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1173132104UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1175152419UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1175561309UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1176254415UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1178089359UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1178939817UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1180350344UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1181109898UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1181154957UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1185153906UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1185596218UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1187231704UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1191051138UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1193830970UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1196313539UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1196501778UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1197062358UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1197238828UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1199740290UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1202647404UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1204009029UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1204346237UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1206350123UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1206648343UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1207239010UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1208319956UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1210452107UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1217053705UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1217174284UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1227343038UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1228014983UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1231832119UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1232345100UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1232818406UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1238726956UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1240816404UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1247935558UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1249349184UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1253540181UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1258809469UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1262961426UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1263254642UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1265518303UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1269734810UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1272925908UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1274786903UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1274903576UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1275964683UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1276942924UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1277661883UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1279110348UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1280656156UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1282000875UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1287996815UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1288523610UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1292141591UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1293552783UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1294220360UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1295252746UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1300910871UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1301010810UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1304271447UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1306969021UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1307808753UL, "Forest/Акація біла (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1310986590UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1312458422UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1313193561UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1313750346UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1318831023UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1319181084UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1320401672UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1323261538UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1324445117UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1324558829UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1324991294UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1326001009UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1326371999UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1329417558UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1331181301UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1332737417UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1332997936UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1336817813UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1337253958UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1342662704UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1344304633UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1345343059UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1345895704UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1346550220UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1348673011UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1350899185UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1352608513UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1357017645UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1357338765UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1357367443UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1359671224UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1360043995UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1372527031UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1373081458UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1375054900UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1387687217UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1388452699UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1393264492UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1396989121UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1397412932UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1398056450UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1400970754UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1403403989UL, "Forest/Акація степова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1405629709UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1407682370UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1411233435UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1413072727UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1417430152UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1417491162UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1418446198UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1419491897UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1421942549UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1424134903UL, "Forest/Дуб пралісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1424314235UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1426738413UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1428285214UL, "Forest/Дуб столітній (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1430101002UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1432745827UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1433534382UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1434765569UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1435537490UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1441098689UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1442003390UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1442135187UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1445022422UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1451413870UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1452789390UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1453221553UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1453292401UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1453906895UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1454586902UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1454841273UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1456130204UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1456426023UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1462642391UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1464814413UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1472647723UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1474210171UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1477744778UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1480021469UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1480192600UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1483025108UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1483878684UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1492308976UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1497342151UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1504107413UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1504638292UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1504726568UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1505548768UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1505625250UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1507844737UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1509443375UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1510310087UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1510468828UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1510681153UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1512816458UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1515132450UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1516430733UL, "Forest/Forage flax", "B_Forest", "Forage", ActionKind.MoveForestStd),
        new ItemSpec(1519628298UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1520715345UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1522503453UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1522959174UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1525573735UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1528086730UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1528092041UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1528519525UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1529365600UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1532881195UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1537311702UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1538175693UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1538526927UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1539197394UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1549326881UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1549534954UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1552005845UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1553696609UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1555869531UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1556991202UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1563103338UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1565577415UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1568022390UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1572657268UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1574571559UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1578087912UL, "Forest/Forage blackberry", "B_Forest", "Forage", ActionKind.MoveForestStd),
        new ItemSpec(1578314236UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1578482536UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1579075323UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1581165841UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1582021667UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1582476245UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1589009385UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1589534913UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1592551306UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1592880124UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1596688414UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1598253267UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1598649941UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1600597535UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1600932760UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1602690654UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1603234141UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1603921580UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1605244243UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1606039001UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1606173591UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1610618087UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1617123146UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1619463383UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1621009057UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1623667522UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1625221486UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1626951739UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1627012710UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1628606998UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1631197783UL, "Forest/Ялина темна (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1631254360UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1633907367UL, "Forest/Ялина карпатська (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1634436350UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1636687052UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1639742171UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1641457366UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1645936839UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1646033714UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1646559286UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1646947113UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1647528503UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1651767998UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1652980242UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1653692041UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1653715862UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1653909413UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1655966718UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1659174458UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1664986177UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1665003623UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1666240776UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1667688607UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1669324122UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1670305035UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1677448420UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1678257992UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1680826847UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1681269482UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1684741192UL, "Forest/Forage blackberry", "B_Forest", "Forage", ActionKind.MoveForestStd),
        new ItemSpec(1686970288UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1687894173UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1688227215UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1689849455UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1694620941UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1695986030UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1696515305UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1698415086UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1698676491UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1699909254UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1700344508UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1705214052UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1712966451UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1718007953UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1722343372UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1723938928UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1729188202UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1734171149UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1736414458UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1737199691UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1746664100UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1747065297UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1747293708UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1750762715UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1751590233UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1754145158UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1759248077UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1764989744UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1765635479UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1765946270UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1772248629UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1773014913UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1774087971UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1774585029UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1777601470UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1779732230UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1782007927UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1782893673UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1786352436UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1786420993UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1787336253UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1788333139UL, "Forest/Forage mushrooms", "B_Forest", "Forage", ActionKind.MoveForestStd),
        new ItemSpec(1789866758UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1790289965UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1791488317UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1793398045UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1796544758UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1797777189UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1798506657UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1807506978UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1807640502UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1808544415UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1811239372UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1816251728UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1817016746UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1817428852UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1819141799UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1822184668UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1822462223UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1823934370UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1827170829UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1828289751UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1831488302UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1831795475UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1833384889UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1835364639UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1835484783UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1838976595UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1842441978UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1845754841UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1845919651UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1847166425UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1847364731UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1850833773UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1856049855UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1856065771UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1857117332UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1858328469UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1861459755UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1864575084UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1867184485UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1868818884UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1870539212UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1871526314UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1872777274UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1873610764UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1874249008UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1878834946UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1879482249UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1881151866UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1881187521UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1881411751UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1888134449UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1888524282UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1890611018UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1894043820UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1895722107UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1896932471UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1899100959UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1899492900UL, "Forest/Сосна борна (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1899874166UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1900119146UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1900305644UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1901249850UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1902731700UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1903313694UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1904298137UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1904529736UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1911514854UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1913701152UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1916464770UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1918880041UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1920010768UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1921051930UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1924296336UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1928105147UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1928415100UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1928743694UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1929074807UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1929114378UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1934628679UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1938441702UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1938845806UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1950576956UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1951025809UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1953265273UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1955684721UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1955982924UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1958490126UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1958831447UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1959896348UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1960776795UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1961254847UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1966332655UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1966915998UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1970987863UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1972147756UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1972415268UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1972446281UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1972648693UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1978136733UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1979627710UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1979826847UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1980560362UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1980786311UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1982774104UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1986260727UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1986282297UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1987855868UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1990955279UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1993012879UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1994557193UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(1994984271UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1996344842UL, "Forest/Forage blackberry", "B_Forest", "Forage", ActionKind.MoveForestStd),
        new ItemSpec(1998068792UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(1999191026UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2004198127UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2004807063UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2012926271UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2013983547UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2016106172UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2023002342UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2028960619UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(2029557198UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(2033729294UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(2040041545UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2041857866UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2042133656UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2043715304UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2043738924UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2044255254UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(2049920761UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2050027337UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2050088504UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2052916766UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2052956636UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2056945886UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2057593555UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2057660825UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2059225546UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(2061575161UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(2062707454UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(2063288319UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2064739459UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2065313230UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2065882036UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2069043546UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2070243045UL, "Forest/BushFlowers", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(2077055406UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2077632181UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2080643219UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2080862834UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(2083763083UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2084711481UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2089576866UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2090182691UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2091819341UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2093256753UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2101253577UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2103535880UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2107845006UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2115242841UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2117017345UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(2119411722UL, "Forest/Акація (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2120687020UL, "Forest/Ялина лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2121517814UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2125364381UL, "Forest/Дуб узлісний (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2126315079UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2128277116UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2129140828UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2130557245UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(2130983721UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(2135809029UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(2136859321UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2138078778UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(2142658184UL, "Forest/Сосна лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2146427271UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestStd),
        new ItemSpec(2147137099UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestStd),
        new ItemSpec(250991557UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestSteep),
        new ItemSpec(312750994UL, "Forest/Акація лісова (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestSteep),
        new ItemSpec(488105659UL, "Forest/Дуб лісовий (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestSteep),
        new ItemSpec(1166151123UL, "Forest/Bush", "B_Forest", "Bush_DecorativeOrFlora", ActionKind.MoveForestSteep),
        new ItemSpec(1170266505UL, "Forest/Дуб (дрова)", "B_Forest", "Timber_Gameplay", ActionKind.MoveForestSteep),
        new ItemSpec(113813591UL, "Wild/Campfire", "D_Camp", "Campfire", ActionKind.MoveGround),
        new ItemSpec(214609549UL, "Village/Cabin", "E_Omelko_Homestead", "Cabin", ActionKind.MoveGround),
        new ItemSpec(230286294UL, "Wild/Tent", "D_Camp", "Tent", ActionKind.MoveGround),
        new ItemSpec(274658836UL, "Wild/Barrel", "D_Camp", "Barrel", ActionKind.MoveGround),
        new ItemSpec(663953127UL, "Village/Fence", "E_Omelko_Homestead", "Fence", ActionKind.MoveGround),
        new ItemSpec(667365949UL, "Wild/Tent", "D_Camp", "Tent", ActionKind.MoveGround),
        new ItemSpec(837973995UL, "Village/Fence", "E_Omelko_Homestead", "Fence", ActionKind.MoveGround),
        new ItemSpec(974028402UL, "Village/Fence", "E_Omelko_Homestead", "Fence", ActionKind.MoveGround),
        new ItemSpec(1078894215UL, "Wild/Tent", "D_Camp", "Tent", ActionKind.MoveGround),
        new ItemSpec(1333252274UL, "Village/Fence", "E_Omelko_Homestead", "Fence", ActionKind.MoveGround),
        new ItemSpec(1372462103UL, "Wild/Barrel", "D_Camp", "Barrel", ActionKind.MoveGround),
        new ItemSpec(1849730883UL, "Village/Fence", "E_Omelko_Homestead", "Fence", ActionKind.MoveGround),
        new ItemSpec(2007065202UL, "Wild/Barrel", "D_Camp", "Barrel", ActionKind.MoveGround),
        new ItemSpec(1615300703UL, "People/Omelko", "E_Omelko_Homestead", "Omelko", ActionKind.MoveOmelkoNpc),
        new ItemSpec(52989498UL, "Wild/SkyBird", "F_SkyBird", "Village_SkyBird", ActionKind.MoveSkyBird),
        new ItemSpec(945112147UL, "Wild/SkyBird", "F_SkyBird", "Village_SkyBird", ActionKind.MoveSkyBird),
        new ItemSpec(1060447624UL, "Wild/SkyBird", "F_SkyBird", "Village_SkyBird", ActionKind.MoveSkyBird),
        new ItemSpec(1153232411UL, "Wild/SkyBird", "F_SkyBird", "Village_SkyBird", ActionKind.MoveSkyBird),
        new ItemSpec(1624288911UL, "Wild/SkyBird", "F_SkyBird", "Village_SkyBird", ActionKind.MoveSkyBird),
        new ItemSpec(21031350UL, "Wild/Bandit", "C_Wild_Agents", "Bandit_Camp", ActionKind.MoveWildAgent),
        new ItemSpec(122208790UL, "Wild/Wolf", "C_Wild_Agents", "Wolf_Wild", ActionKind.MoveWildAgent),
        new ItemSpec(301955497UL, "Wild/Hare", "C_Wild_Agents", "Hare_Wild", ActionKind.MoveWildAgent),
        new ItemSpec(334942313UL, "Wild/Wolf", "C_Wild_Agents", "Wolf_Wild", ActionKind.MoveWildAgent),
        new ItemSpec(535195478UL, "Wild/Bandit", "C_Wild_Agents", "Bandit_Camp", ActionKind.MoveWildAgent),
        new ItemSpec(608285501UL, "Wild/Bandit", "C_Wild_Agents", "Bandit_Wild", ActionKind.MoveWildAgent),
        new ItemSpec(629172536UL, "Wild/Hare", "C_Wild_Agents", "Hare_Wild", ActionKind.MoveWildAgent),
        new ItemSpec(670960488UL, "Wild/Hare", "C_Wild_Agents", "Hare_Wild", ActionKind.MoveWildAgent),
        new ItemSpec(736833110UL, "Wild/Ataman", "C_Wild_Agents", "Ataman_Camp", ActionKind.MoveWildAgent),
        new ItemSpec(752445205UL, "Wild/Bandit", "C_Wild_Agents", "Bandit_Wild", ActionKind.MoveWildAgent),
        new ItemSpec(871599742UL, "Wild/Wolf", "C_Wild_Agents", "Wolf_Wild", ActionKind.MoveWildAgent),
        new ItemSpec(969155655UL, "Wild/Wolf", "C_Wild_Agents", "Wolf_Wild", ActionKind.MoveWildAgent),
        new ItemSpec(981061856UL, "Wild/Fox", "C_Wild_Agents", "Fox_Wild", ActionKind.MoveWildAgent),
        new ItemSpec(1198218842UL, "Wild/Fox", "C_Wild_Agents", "Fox_Wild", ActionKind.MoveWildAgent),
        new ItemSpec(1467072356UL, "Wild/Fox", "C_Wild_Agents", "Fox_Wild", ActionKind.MoveWildAgent),
        new ItemSpec(1484277123UL, "Wild/Bandit", "C_Wild_Agents", "Bandit_Camp", ActionKind.MoveWildAgent),
        new ItemSpec(1529314211UL, "Wild/Hare", "C_Wild_Agents", "Hare_Wild", ActionKind.MoveWildAgent),
        new ItemSpec(1862163170UL, "Wild/Fox", "C_Wild_Agents", "Fox_Wild", ActionKind.MoveWildAgent),
        new ItemSpec(1900472295UL, "Wild/Wolf", "C_Wild_Agents", "Wolf_Wild", ActionKind.MoveWildAgent),
        new ItemSpec(2144862377UL, "Wild/Hare", "C_Wild_Agents", "Hare_Wild", ActionKind.MoveWildAgent),
    };
}
