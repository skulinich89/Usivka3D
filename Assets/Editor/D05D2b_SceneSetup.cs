// ============================================================================
// D05D2b_SceneSetup.cs — World Edge Walls (±4100) + Usivka NavMesh Zone Setup
// Unity 6.6 (6000.6.12f1) | Editor-only tool (pattern: D05A_Relocate)
// ============================================================================
// SCOPE:
//   1. Ground/Edge — 4 active world-edge BoxCollider walls:
//        GO:290478246  North : (3850, 5, 7720)  8200x40x1 -> (0, 5, +4100.5) 8202x40x1
//        GO:359469474  South : (3850, 5, -480)  8200x40x1 -> (0, 5, -4100.5) 8202x40x1
//        GO:783325500  East  : (7950, 5, 3620)  1x40x8200 -> (+4100.5, 5, 0) 1x40x8202
//        GO:1127944621 West  : (-250, 5, 3620)  1x40x8200 -> (-4100.5, 5, 0) 1x40x8202
//      4 disabled coastal barriers (GO:524588127, 825985964, 1962575411, 2024768204)
//      are strictly protected and verified untouched.
//   2. Ground/NavMesh (GO:1908145494, NavMeshSurface, Volume + PhysicsColliders):
//        m_Center (3850, 0, 3620) -> (800, 0, -350)
//        m_Size   (8200, 120, 8200) -> (600, 120, 600)
//      NEVER invokes NavMeshSurface.BuildNavMesh() and NEVER modifies NavMeshData.
//   3. Dry-Run reports coverage of all 13 core Usivka NPCs (and their 136 waypoints)
//      against the new Usivka NavMesh volume X[500..1100], Y[-60..+60], Z[-650..-50].
//
// SAFETY GUARANTEES:
//   - Default mode is Dry Run (strictly read-only; writes CSV log outside project).
//   - EXECUTE requires EditorUtility.DisplayDialog confirmation, uses ONE Undo group
//     with automatic Undo.RevertAllDownToGroup on exception or post-check failure.
//   - NEVER calls SaveScene, SaveOpenScenes, SaveAssets, WorldBuilder, BuildNavMesh,
//     or modifies Terrain, Prefabs, ScriptableObjects, or any other GameObject.
//   - Strict GO ID matching via GlobalObjectId.GetGlobalObjectIdSlow(go).targetObjectId
//     combined with HierarchyPath verification.
//   - Idempotency guard: stops cleanly if target values are already applied, and
//     refuses to proceed if current values do not match expected pre-D05D-2b state.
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

public static class D05D2b_SceneSetup
{
    private const string LogPrefix = "[D05D2b_SceneSetup]";

    private const string MenuDryRun = "Usivka3D/D05D-2b/1 Dry Run";
    private const string MenuExecute = "Usivka3D/D05D-2b/2 EXECUTE";

    private const string ExpectedScenePath = "Assets/Scenes/Usivka3D.unity";
    private const string ExpectedTerrainAssetPath = "Assets/Generated/Terrain_Final_4097.asset";
    private const string ExternalLogDir = @"E:\Usivka3D\D05A_Logs";
    private const string LogFilePrefix = "D05D2b_";

    private const ulong ExpectedGroundGoId = 1777067874UL;
    private const ulong ExpectedTerrainGoId = 1742740867UL;
    private static readonly Vector3 ExpectedTerrainPos = new Vector3(-4100.0f, -12.0f, -4100.0f);
    private static readonly Vector3 ExpectedTerrainSize = new Vector3(8200.0f, 32.0f, 8200.0f);
    private const int ExpectedTerrainHeightmapRes = 4097;

    private const ulong NavMeshGoId = 1908145494UL;
    private const string NavMeshExpectedPath = "Ground/NavMesh";
    private static readonly Vector3 NavMeshOldCenter = new Vector3(3850.0f, 0.0f, 3620.0f);
    private static readonly Vector3 NavMeshOldSize = new Vector3(8200.0f, 120.0f, 8200.0f);
    private static readonly Vector3 NavMeshNewCenter = new Vector3(800.0f, 0.0f, -350.0f);
    private static readonly Vector3 NavMeshNewSize = new Vector3(600.0f, 120.0f, 600.0f);

    private const float MatchTolerance = 0.01f;
    private const float PostCheckTolerance = 0.001f;

    private enum WallSizingMode
    {
        ColliderSize,
        LocalScale
    }

    private readonly struct WallSpec
    {
        public readonly ulong GoId;
        public readonly string Label;
        public readonly string ExpectedPath;
        public readonly Vector3 OldPos;
        public readonly Vector3 OldWorldSize;
        public readonly Vector3 NewPos;
        public readonly Vector3 NewWorldSize;

        public WallSpec(ulong goId, string label, string expectedPath, Vector3 oldPos, Vector3 oldWorldSize, Vector3 newPos, Vector3 newWorldSize)
        {
            GoId = goId;
            Label = label;
            ExpectedPath = expectedPath;
            OldPos = oldPos;
            OldWorldSize = oldWorldSize;
            NewPos = newPos;
            NewWorldSize = newWorldSize;
        }
    }

    private readonly struct ProtectedBarrierSpec
    {
        public readonly ulong GoId;
        public readonly string ExpectedPath;

        public ProtectedBarrierSpec(ulong goId, string expectedPath)
        {
            GoId = goId;
            ExpectedPath = expectedPath;
        }
    }

    private readonly struct CoreNpcSpec
    {
        public readonly ulong GoId;
        public readonly string ExpectedPath;

        public CoreNpcSpec(ulong goId, string expectedPath)
        {
            GoId = goId;
            ExpectedPath = expectedPath;
        }
    }

    // 4 active world-edge BoxCollider walls under Ground/
    private static readonly WallSpec[] ActiveWalls =
    {
        new WallSpec(
            290478246UL, "Edge_North", "Ground/Edge",
            new Vector3(3850.0f, 5.0f, 7720.0f), new Vector3(8200.0f, 40.0f, 1.0f),
            new Vector3(0.0f, 5.0f, 4100.5f),    new Vector3(8202.0f, 40.0f, 1.0f)),
        new WallSpec(
            359469474UL, "Edge_South", "Ground/Edge",
            new Vector3(3850.0f, 5.0f, -480.0f), new Vector3(8200.0f, 40.0f, 1.0f),
            new Vector3(0.0f, 5.0f, -4100.5f),   new Vector3(8202.0f, 40.0f, 1.0f)),
        new WallSpec(
            783325500UL, "Edge_East", "Ground/Edge",
            new Vector3(7950.0f, 5.0f, 3620.0f), new Vector3(1.0f, 40.0f, 8200.0f),
            new Vector3(4100.5f, 5.0f, 0.0f),    new Vector3(1.0f, 40.0f, 8202.0f)),
        new WallSpec(
            1127944621UL, "Edge_West", "Ground/Edge",
            new Vector3(-250.0f, 5.0f, 3620.0f), new Vector3(1.0f, 40.0f, 8200.0f),
            new Vector3(-4100.5f, 5.0f, 0.0f),   new Vector3(1.0f, 40.0f, 8202.0f)),
    };

    // 4 disabled coastal barriers under Ground/ — MUST NOT BE MODIFIED
    private static readonly ProtectedBarrierSpec[] ProtectedBarriers =
    {
        new ProtectedBarrierSpec(524588127UL,  "Ground/Edge"),
        new ProtectedBarrierSpec(825985964UL,  "Ground/Edge"),
        new ProtectedBarrierSpec(1962575411UL, "Ground/Edge"),
        new ProtectedBarrierSpec(2024768204UL, "Ground/Edge"),
    };

    // 13 core Usivka NPCs (excluding People/Omelko GO:1615300703, deferred to D05B)
    private static readonly CoreNpcSpec[] CoreNpcs =
    {
        new CoreNpcSpec(177391851UL,  "People/Villager1"),
        new CoreNpcSpec(245832930UL,  "People/Onufriy"),
        new CoreNpcSpec(364588503UL,  "People/Villager2"),
        new CoreNpcSpec(877666170UL,  "People/Hrytsko"),
        new CoreNpcSpec(1005292299UL, "People/Villager5"),
        new CoreNpcSpec(1011380335UL, "People/Yaryna"),
        new CoreNpcSpec(1070074817UL, "People/Villager4"),
        new CoreNpcSpec(1121361763UL, "People/Yarema"),
        new CoreNpcSpec(1583285324UL, "People/Bohun"),
        new CoreNpcSpec(1623086737UL, "People/Taras"),
        new CoreNpcSpec(1668731118UL, "People/Vivdia"),
        new CoreNpcSpec(1982740855UL, "People/Villager3"),
        new CoreNpcSpec(2099411052UL, "People/Villager0"),
    };

    private sealed class WallPlan
    {
        public WallSpec Spec;
        public GameObject Go;
        public BoxCollider Collider;
        public WallSizingMode SizingMode;
        public Vector3 OldPos;
        public Quaternion OldRot;
        public Vector3 OldLocalScale;
        public Vector3 OldColliderSize;
        public Vector3 OldColliderCenter;
        public Vector3 OldWorldSize;
        public Vector3 NewLocalScale;
        public Vector3 NewColliderSize;
        public bool AlreadyAtTarget;
    }

    private sealed class ProtectedBarrierSnapshot
    {
        public ProtectedBarrierSpec Spec;
        public GameObject Go;
        public BoxCollider Collider;
        public bool ActiveSelf;
        public Vector3 Pos;
        public Quaternion Rot;
        public Vector3 LocalScale;
        public Vector3 ColliderSize;
        public Vector3 ColliderCenter;
    }

    private sealed class NavMeshPlan
    {
        public GameObject Go;
        public NavMeshSurface Surface;
        public Vector3 OldCenter;
        public Vector3 OldSize;
        public Vector3 NewCenter;
        public Vector3 NewSize;
        public CollectObjects CollectObjectsBefore;
        public NavMeshCollectGeometry UseGeometryBefore;
        public NavMeshData NavMeshDataBefore;
        public string NavMeshDataPathBefore;
        public bool AlreadyAtTarget;
    }

    private sealed class NpcCoverageReport
    {
        public CoreNpcSpec Spec;
        public GameObject Go;
        public Vector3 Position;
        public bool PositionInside;
        public float MinMarginM;
        public int WaypointTotal;
        public int WaypointInside;
        public int WaypointOutside;
    }

    private sealed class PlanContext
    {
        public Scene ActiveScene;
        public Terrain Terrain;
        public readonly List<WallPlan> WallPlans = new List<WallPlan>(4);
        public readonly List<ProtectedBarrierSnapshot> BarrierSnapshots = new List<ProtectedBarrierSnapshot>(4);
        public NavMeshPlan NavMesh;
        public readonly List<NpcCoverageReport> NpcCoverage = new List<NpcCoverageReport>(13);
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> Warnings = new List<string>();
        public bool AlreadyApplied;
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
            LogFailure(ctx.AlreadyApplied ? "DRY RUN ЗУПИНЕНО (ІДЕМПОТЕНТНІСТЬ — ВЖЕ ЗАСТОСОВАНО)" : "DRY RUN ЗУПИНЕНО (ПОМИЛКИ ПЕРЕДПЕРЕВІРКИ)", ctx);
            return;
        }

        string csvPath = WriteCsvLog("DryRun", ctx);
        LogReport("DRY RUN PASS (ЗМІНИ СЦЕНИ НЕ ВИКОНУВАЛИСЬ)", ctx, csvPath, executed: false);
    }

    // ========================================================================
    // MENU 2: EXECUTE (CONFIRMATION + ONE UNDO GROUP + NO SAVE + NO BAKE)
    // ========================================================================
    [MenuItem(MenuExecute, false, 2)]
    public static void RunExecute()
    {
        PlanContext ctx = BuildAndValidatePlan();
        if (!ctx.Passed)
        {
            LogFailure(ctx.AlreadyApplied ? "EXECUTE ЗУПИНЕНО (ІДЕМПОТЕНТНІСТЬ — ВЖЕ ЗАСТОСОВАНО)" : "EXECUTE ЗАБЛОКОВАНО (ПОМИЛКИ ПЕРЕДПЕРЕВІРКИ)", ctx);
            EditorUtility.DisplayDialog(
                "D05D-2b EXECUTE — Зупинено",
                ctx.AlreadyApplied
                    ? "Усі 4 стіни Ground/Edge та зона Ground/NavMesh уже мають цільові значення.\nПовторне застосування заблоковано (ідемпотентність)."
                    : $"Знайдено {ctx.Errors.Count} помилок передперевірки. Жодних змін не внесено.\nПерегляньте Unity Console для деталей.",
                "OK");
            return;
        }

        int npcsInside = CountNpcsInside(ctx.NpcCoverage);
        bool confirmed = EditorUtility.DisplayDialog(
            "D05D-2b — Підтвердження EXECUTE",
            "Виконати налаштування сцени Assets/Scenes/Usivka3D.unity?\n\n" +
            "• 4 активні стіни Ground/Edge -> межі світу ±4100 (8202x40x1 / 1x40x8202)\n" +
            "• 4 вимкнені берегові бар'єри Ground/Edge -> НЕ змінюються\n" +
            "• Ground/NavMesh (Volume) -> center=(800, 0, -350), size=(600, 120, 600)\n" +
            $"• Покриття NPC ядра в новій зоні: {npcsInside}/{ctx.NpcCoverage.Count}\n\n" +
            "Обмеження:\n" +
            "• Одна група Undo (Ctrl+Z відкотить усі зміни разом)\n" +
            "• BuildNavMesh() НЕ викликається (натисніть Bake вручну в Inspector)\n" +
            "• Сцена НЕ зберігається автоматично (збережіть вручну Ctrl+S після перевірки)",
            "Виконати EXECUTE",
            "Скасувати");

        if (!confirmed)
        {
            Debug.Log($"{LogPrefix} EXECUTE скасовано користувачем. Жодних змін не внесено.");
            return;
        }

        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("D05D-2b: World Edge Walls ±4100 & Usivka NavMesh Zone");

        bool ok = false;
        try
        {
            // 1. Apply 4 active world-edge walls
            for (int i = 0; i < ctx.WallPlans.Count; i++)
            {
                WallPlan wp = ctx.WallPlans[i];
                Undo.RecordObject(wp.Go.transform, "D05D-2b Move World Edge Wall");
                wp.Go.transform.position = wp.Spec.NewPos;
                if (wp.SizingMode == WallSizingMode.LocalScale)
                {
                    wp.Go.transform.localScale = wp.NewLocalScale;
                }
                EditorUtility.SetDirty(wp.Go.transform);

                if (wp.SizingMode == WallSizingMode.ColliderSize)
                {
                    Undo.RecordObject(wp.Collider, "D05D-2b Resize World Edge BoxCollider");
                    wp.Collider.size = wp.NewColliderSize;
                    EditorUtility.SetDirty(wp.Collider);
                }
            }

            // 2. Apply Ground/NavMesh volume center & size ONLY (no BuildNavMesh, no NavMeshData touch)
            SerializedObject navSo = new SerializedObject(ctx.NavMesh.Surface);
            SerializedProperty centerProp = navSo.FindProperty("m_Center");
            SerializedProperty sizeProp = navSo.FindProperty("m_Size");
            if (centerProp == null || sizeProp == null)
            {
                throw new InvalidOperationException("Не знайдено серіалізовані поля m_Center або m_Size на NavMeshSurface.");
            }

            centerProp.vector3Value = ctx.NavMesh.NewCenter;
            sizeProp.vector3Value = ctx.NavMesh.NewSize;
            navSo.ApplyModifiedProperties();
            EditorUtility.SetDirty(ctx.NavMesh.Surface);

            Physics.SyncTransforms();

            // 3. Post-execution verification before committing Undo group
            List<string> postErrors = RunPostExecutionChecks(ctx);
            if (postErrors.Count > 0)
            {
                Undo.RevertAllDownToGroup(undoGroup);
                Physics.SyncTransforms();
                ctx.Errors.AddRange(postErrors);
                ctx.Passed = false;
                LogFailure("EXECUTE ВІДКОТЕНО (ПОМИЛКИ ПОСТПЕРЕВІРКИ)", ctx);
                EditorUtility.DisplayDialog(
                    "D05D-2b EXECUTE — Відкотено",
                    $"Постперевірка виявила {postErrors.Count} відхилень. Усі зміни автоматично відкотено через Undo.\nПерегляньте Unity Console.",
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
        LogReport("EXECUTE PASS (СЦЕНА НЕ ЗБЕРЕЖЕНА, NAVMESH НЕ ЗАПЕЧЕНО)", ctx, csvPath, executed: true);

        EditorUtility.DisplayDialog(
            "D05D-2b EXECUTE — Успішно",
            "4 стіни Ground/Edge та зона Ground/NavMesh оновлено, постперевірка пройдена.\n\n" +
            "Наступні ручні кроки:\n" +
            "1. Перевірте у Scene View 4 стіни на ±4100 та зону Ground/NavMesh навколо Усівки.\n" +
            "2. Виберіть Ground/NavMesh і натисніть Bake у Inspector.\n" +
            "3. Перевірте запечений NavMesh і збережіть сцену вручну (Ctrl+S).\n\n" +
            $"CSV лог:\n{csvPath}",
            "OK");
    }

    // ========================================================================
    // PLAN BUILDER & PRE-EXECUTION VALIDATION (READ-ONLY)
    // ========================================================================
    private static PlanContext BuildAndValidatePlan()
    {
        var ctx = new PlanContext();

        // 1. Block in Play Mode
        if (Application.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
        {
            ctx.Errors.Add("Заборонено запуск у Play Mode. Вийдіть із Play Mode та повторіть спробу.");
            return ctx;
        }

        // 2. Verify active scene
        ctx.ActiveScene = SceneManager.GetActiveScene();
        if (!ctx.ActiveScene.IsValid() || !ctx.ActiveScene.isLoaded)
        {
            ctx.Errors.Add("Активна сцена не завантажена або невалідна.");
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
            ctx.Errors.Add($"Terrain GO ID = {terrainGoId}, очікувалося {ExpectedTerrainGoId}.");
        }
        if (ctx.Terrain.terrainData == null)
        {
            ctx.Errors.Add("Terrain.terrainData дорівнює null.");
            return ctx;
        }

        string tdPath = AssetDatabase.GetAssetPath(ctx.Terrain.terrainData);
        if (!string.Equals(tdPath, ExpectedTerrainAssetPath, StringComparison.Ordinal))
        {
            ctx.Errors.Add($"Terrain.terrainData = '{tdPath}', очікується '{ExpectedTerrainAssetPath}'.");
        }
        if (!ApproxVec3(ctx.Terrain.transform.position, ExpectedTerrainPos, MatchTolerance))
        {
            ctx.Errors.Add($"Terrain.position = {FmtVec3(ctx.Terrain.transform.position)}, очікується {FmtVec3(ExpectedTerrainPos)}.");
        }
        if (!ApproxVec3(ctx.Terrain.terrainData.size, ExpectedTerrainSize, MatchTolerance))
        {
            ctx.Errors.Add($"TerrainData.size = {FmtVec3(ctx.Terrain.terrainData.size)}, очікується {FmtVec3(ExpectedTerrainSize)}.");
        }
        if (ctx.Terrain.terrainData.heightmapResolution != ExpectedTerrainHeightmapRes)
        {
            ctx.Errors.Add($"TerrainData.heightmapResolution = {ctx.Terrain.terrainData.heightmapResolution}, очікується {ExpectedTerrainHeightmapRes}.");
        }

        // 4. Verify Ground & People root containers have identity Transform
        VerifyIdentityRootContainer(ctx.ActiveScene, "Ground", ExpectedGroundGoId, ctx.Errors);
        VerifyIdentityRootContainer(ctx.ActiveScene, "People", null, ctx.Errors);

        // 5. Build GO ID lookup across scene
        Dictionary<ulong, GameObject> byGoId = IndexSceneGameObjectsById(ctx.ActiveScene, ctx.Errors);
        if (ctx.Errors.Count > 0)
        {
            return ctx;
        }

        // 6. Validate 4 active world-edge walls
        int wallsAtOld = 0;
        int wallsAtNew = 0;
        for (int i = 0; i < ActiveWalls.Length; i++)
        {
            WallSpec spec = ActiveWalls[i];
            if (!TryResolveWithPath(byGoId, spec.GoId, spec.ExpectedPath, ctx.Errors, out GameObject go))
            {
                continue;
            }

            if (!go.activeSelf || !go.activeInHierarchy)
            {
                ctx.Errors.Add($"Стіна {spec.Label} (GO:{spec.GoId}) неактивна (activeSelf={go.activeSelf}, activeInHierarchy={go.activeInHierarchy}).");
                continue;
            }

            BoxCollider box = go.GetComponent<BoxCollider>();
            if (box == null)
            {
                ctx.Errors.Add($"На стіні {spec.Label} (GO:{spec.GoId}) відсутній компонент BoxCollider.");
                continue;
            }
            if (!box.enabled)
            {
                ctx.Errors.Add($"BoxCollider на стіні {spec.Label} (GO:{spec.GoId}) вимкнено.");
                continue;
            }
            if (Quaternion.Angle(go.transform.rotation, Quaternion.identity) > 0.01f)
            {
                ctx.Errors.Add($"Стіна {spec.Label} (GO:{spec.GoId}) має ненульовий Rotation {go.transform.eulerAngles}; очікується (0,0,0).");
                continue;
            }
            if (!ApproxVec3(box.center, Vector3.zero, MatchTolerance))
            {
                ctx.Errors.Add($"BoxCollider.center на {spec.Label} (GO:{spec.GoId}) = {FmtVec3(box.center)}, очікується (0,0,0).");
                continue;
            }

            Vector3 lossy = AbsVec3(go.transform.lossyScale);
            if (lossy.x < 1e-5f || lossy.y < 1e-5f || lossy.z < 1e-5f)
            {
                ctx.Errors.Add($"Стіна {spec.Label} (GO:{spec.GoId}) має нульовий масштаб {FmtVec3(go.transform.lossyScale)}.");
                continue;
            }

            Vector3 currentPos = go.transform.position;
            Vector3 currentWorldSize = Vector3.Scale(AbsVec3(box.size), lossy);

            // Detect whether dimension lives in BoxCollider.size (actual scene) or localScale
            bool unitScale = ApproxVec3(go.transform.localScale, Vector3.one, MatchTolerance);
            bool unitCollider = ApproxVec3(box.size, Vector3.one, MatchTolerance);
            WallSizingMode sizingMode = (!unitScale && unitCollider) ? WallSizingMode.LocalScale : WallSizingMode.ColliderSize;

            Vector3 parentLossy = go.transform.parent != null ? AbsVec3(go.transform.parent.lossyScale) : Vector3.one;
            Vector3 newLocalScale = go.transform.localScale;
            Vector3 newColliderSize = box.size;
            if (sizingMode == WallSizingMode.LocalScale)
            {
                newLocalScale = new Vector3(
                    spec.NewWorldSize.x / parentLossy.x,
                    spec.NewWorldSize.y / parentLossy.y,
                    spec.NewWorldSize.z / parentLossy.z);
            }
            else
            {
                newColliderSize = new Vector3(
                    spec.NewWorldSize.x / lossy.x,
                    spec.NewWorldSize.y / lossy.y,
                    spec.NewWorldSize.z / lossy.z);
            }

            bool isOld = ApproxVec3(currentPos, spec.OldPos, MatchTolerance) &&
                         ApproxVec3(currentWorldSize, spec.OldWorldSize, MatchTolerance);
            bool isNew = ApproxVec3(currentPos, spec.NewPos, MatchTolerance) &&
                         ApproxVec3(currentWorldSize, spec.NewWorldSize, MatchTolerance);

            if (isOld) wallsAtOld++;
            if (isNew) wallsAtNew++;

            if (!isOld && !isNew)
            {
                ctx.Errors.Add(
                    $"Стіна {spec.Label} (GO:{spec.GoId}) має неочікуваний стан: pos={FmtVec3(currentPos)}, worldSize={FmtVec3(currentWorldSize)}; " +
                    $"очікувалося OLD pos={FmtVec3(spec.OldPos)}, size={FmtVec3(spec.OldWorldSize)} або NEW pos={FmtVec3(spec.NewPos)}, size={FmtVec3(spec.NewWorldSize)}.");
            }

            ctx.WallPlans.Add(new WallPlan
            {
                Spec = spec,
                Go = go,
                Collider = box,
                SizingMode = sizingMode,
                OldPos = currentPos,
                OldRot = go.transform.rotation,
                OldLocalScale = go.transform.localScale,
                OldColliderSize = box.size,
                OldColliderCenter = box.center,
                OldWorldSize = currentWorldSize,
                NewLocalScale = newLocalScale,
                NewColliderSize = newColliderSize,
                AlreadyAtTarget = isNew
            });
        }

        // 7. Snapshot 4 disabled coastal barriers (strictly untouched)
        for (int i = 0; i < ProtectedBarriers.Length; i++)
        {
            ProtectedBarrierSpec bSpec = ProtectedBarriers[i];
            if (!TryResolveWithPath(byGoId, bSpec.GoId, bSpec.ExpectedPath, ctx.Errors, out GameObject bGo))
            {
                continue;
            }
            if (bGo.activeSelf)
            {
                ctx.Errors.Add($"Захищений береговий бар'єр {bSpec.ExpectedPath} (GO:{bSpec.GoId}) зараз активний; очікувалося activeSelf=false.");
            }
            BoxCollider bCol = bGo.GetComponent<BoxCollider>();
            if (bCol == null)
            {
                ctx.Errors.Add($"На захищеному бар'єрі GO:{bSpec.GoId} не знайдено BoxCollider.");
                continue;
            }
            ctx.BarrierSnapshots.Add(new ProtectedBarrierSnapshot
            {
                Spec = bSpec,
                Go = bGo,
                Collider = bCol,
                ActiveSelf = bGo.activeSelf,
                Pos = bGo.transform.position,
                Rot = bGo.transform.rotation,
                LocalScale = bGo.transform.localScale,
                ColliderSize = bCol.size,
                ColliderCenter = bCol.center
            });
        }

        // 8. Validate Ground/NavMesh (GO:1908145494)
        bool navAtOld = false;
        bool navAtNew = false;
        if (TryResolveWithPath(byGoId, NavMeshGoId, NavMeshExpectedPath, ctx.Errors, out GameObject navGo))
        {
            if (!navGo.activeSelf || !navGo.activeInHierarchy)
            {
                ctx.Errors.Add($"Об'єкт {NavMeshExpectedPath} (GO:{NavMeshGoId}) неактивний.");
            }
            if (!ApproxVec3(navGo.transform.position, Vector3.zero, MatchTolerance) ||
                Quaternion.Angle(navGo.transform.rotation, Quaternion.identity) > 0.01f ||
                !ApproxVec3(navGo.transform.localScale, Vector3.one, MatchTolerance))
            {
                ctx.Errors.Add($"Об'єкт {NavMeshExpectedPath} (GO:{NavMeshGoId}) не має identity Transform (pos={FmtVec3(navGo.transform.position)}, scale={FmtVec3(navGo.transform.localScale)}).");
            }

            NavMeshSurface surface = navGo.GetComponent<NavMeshSurface>();
            if (surface == null)
            {
                ctx.Errors.Add($"На {NavMeshExpectedPath} (GO:{NavMeshGoId}) не знайдено компонент NavMeshSurface.");
            }
            else
            {
                if (surface.collectObjects != CollectObjects.Volume)
                {
                    ctx.Errors.Add($"NavMeshSurface.collectObjects = {surface.collectObjects}, очікується CollectObjects.Volume.");
                }
                if (surface.useGeometry != NavMeshCollectGeometry.PhysicsColliders)
                {
                    ctx.Errors.Add($"NavMeshSurface.useGeometry = {surface.useGeometry}, очікується NavMeshCollectGeometry.PhysicsColliders.");
                }

                Vector3 curCenter = surface.center;
                Vector3 curSize = surface.size;
                navAtOld = ApproxVec3(curCenter, NavMeshOldCenter, MatchTolerance) &&
                           ApproxVec3(curSize, NavMeshOldSize, MatchTolerance);
                navAtNew = ApproxVec3(curCenter, NavMeshNewCenter, MatchTolerance) &&
                           ApproxVec3(curSize, NavMeshNewSize, MatchTolerance);

                if (!navAtOld && !navAtNew)
                {
                    ctx.Errors.Add(
                        $"NavMeshSurface ({NavMeshExpectedPath}, GO:{NavMeshGoId}) має неочікуваний стан: center={FmtVec3(curCenter)}, size={FmtVec3(curSize)}; " +
                        $"очікувалося OLD center={FmtVec3(NavMeshOldCenter)}, size={FmtVec3(NavMeshOldSize)} або NEW center={FmtVec3(NavMeshNewCenter)}, size={FmtVec3(NavMeshNewSize)}.");
                }

                string dataPath = surface.navMeshData != null ? AssetDatabase.GetAssetPath(surface.navMeshData) : "(null)";
                ctx.NavMesh = new NavMeshPlan
                {
                    Go = navGo,
                    Surface = surface,
                    OldCenter = curCenter,
                    OldSize = curSize,
                    NewCenter = NavMeshNewCenter,
                    NewSize = NavMeshNewSize,
                    CollectObjectsBefore = surface.collectObjects,
                    UseGeometryBefore = surface.useGeometry,
                    NavMeshDataBefore = surface.navMeshData,
                    NavMeshDataPathBefore = dataPath,
                    AlreadyAtTarget = navAtNew
                };
            }
        }

        // 9. Evaluate 13 core NPCs coverage inside the new NavMesh volume (informational + report)
        Bounds targetNavBounds = new Bounds(NavMeshNewCenter, NavMeshNewSize);
        for (int i = 0; i < CoreNpcs.Length; i++)
        {
            CoreNpcSpec nSpec = CoreNpcs[i];
            if (!TryResolveWithPath(byGoId, nSpec.GoId, nSpec.ExpectedPath, ctx.Errors, out GameObject nGo))
            {
                continue;
            }

            Vector3 pos = nGo.transform.position;
            bool posIn = targetNavBounds.Contains(pos);
            float margin = ComputeSignedMargin(targetNavBounds, pos);

            int wpTotal = 0;
            int wpIn = 0;
            int wpOut = 0;
            InspectNpcWaypointsCoverage(nGo, targetNavBounds, ref wpTotal, ref wpIn, ref wpOut);

            if (!posIn)
            {
                ctx.Warnings.Add($"NPC ядра {nSpec.ExpectedPath} (GO:{nSpec.GoId}) ПОЗА новим об'ємом NavMesh: pos={FmtVec3(pos)} (margin={margin:F2}м).");
            }
            if (wpOut > 0)
            {
                ctx.Warnings.Add($"NPC ядра {nSpec.ExpectedPath} (GO:{nSpec.GoId}) має {wpOut}/{wpTotal} точок маршруту поза новим об'ємом NavMesh.");
            }

            ctx.NpcCoverage.Add(new NpcCoverageReport
            {
                Spec = nSpec,
                Go = nGo,
                Position = pos,
                PositionInside = posIn,
                MinMarginM = margin,
                WaypointTotal = wpTotal,
                WaypointInside = wpIn,
                WaypointOutside = wpOut
            });
        }

        // 10. Idempotency / consistency guard
        if (ctx.Errors.Count == 0)
        {
            if (wallsAtNew == ActiveWalls.Length && navAtNew)
            {
                ctx.AlreadyApplied = true;
                ctx.Errors.Add("ІДЕМПОТЕНТНІСТЬ: усі 4 стіни Ground/Edge та Ground/NavMesh уже мають цільові значення D05D-2b. Повторне виконання зупинено.");
            }
            else if (!(wallsAtOld == ActiveWalls.Length && navAtOld))
            {
                ctx.Errors.Add(
                    $"НЕУЗГОДЖЕНИЙ/ЧАСТКОВИЙ СТАН СЦЕНИ: стін у старому стані={wallsAtOld}/{ActiveWalls.Length}, у новому={wallsAtNew}/{ActiveWalls.Length}; " +
                    $"NavMesh old={navAtOld}, new={navAtNew}. Зупинка для ручної перевірки.");
            }
        }

        ctx.Passed = ctx.Errors.Count == 0;
        return ctx;
    }

    // ========================================================================
    // POST-EXECUTION CHECKS
    // ========================================================================
    private static List<string> RunPostExecutionChecks(PlanContext ctx)
    {
        var postErrors = new List<string>();

        // 1. Verify 4 active walls world position & BoxCollider world bounds
        for (int i = 0; i < ctx.WallPlans.Count; i++)
        {
            WallPlan wp = ctx.WallPlans[i];
            if (!wp.Go.activeSelf || !wp.Collider.enabled)
            {
                postErrors.Add($"Стіна {wp.Spec.Label} (GO:{wp.Spec.GoId}) стала неактивною після EXECUTE.");
            }
            if (!ApproxVec3(wp.Go.transform.position, wp.Spec.NewPos, PostCheckTolerance))
            {
                postErrors.Add($"Стіна {wp.Spec.Label} pos={FmtVec3(wp.Go.transform.position)}, очікувалося {FmtVec3(wp.Spec.NewPos)}.");
            }
            if (Quaternion.Angle(wp.Go.transform.rotation, wp.OldRot) > 0.001f)
            {
                postErrors.Add($"Стіна {wp.Spec.Label} змінила Rotation.");
            }

            Bounds wb = wp.Collider.bounds;
            if (!ApproxVec3(wb.center, wp.Spec.NewPos, PostCheckTolerance))
            {
                postErrors.Add($"Стіна {wp.Spec.Label} BoxCollider.bounds.center={FmtVec3(wb.center)}, очікувалося {FmtVec3(wp.Spec.NewPos)}.");
            }
            if (!ApproxVec3(wb.size, wp.Spec.NewWorldSize, PostCheckTolerance))
            {
                postErrors.Add($"Стіна {wp.Spec.Label} BoxCollider.bounds.size={FmtVec3(wb.size)}, очікувалося {FmtVec3(wp.Spec.NewWorldSize)}.");
            }
        }

        // 2. Verify 4 disabled coastal barriers are 100% untouched
        for (int i = 0; i < ctx.BarrierSnapshots.Count; i++)
        {
            ProtectedBarrierSnapshot bs = ctx.BarrierSnapshots[i];
            if (bs.Go.activeSelf != bs.ActiveSelf ||
                !ApproxVec3(bs.Go.transform.position, bs.Pos, PostCheckTolerance) ||
                Quaternion.Angle(bs.Go.transform.rotation, bs.Rot) > 0.001f ||
                !ApproxVec3(bs.Go.transform.localScale, bs.LocalScale, PostCheckTolerance) ||
                !ApproxVec3(bs.Collider.size, bs.ColliderSize, PostCheckTolerance) ||
                !ApproxVec3(bs.Collider.center, bs.ColliderCenter, PostCheckTolerance))
            {
                postErrors.Add($"Захищений береговий бар'єр GO:{bs.Spec.GoId} змінився під час EXECUTE!");
            }
        }

        // 3. Verify Ground/NavMesh center, size, settings, and untouched NavMeshData
        NavMeshSurface s = ctx.NavMesh.Surface;
        if (!ApproxVec3(s.center, ctx.NavMesh.NewCenter, PostCheckTolerance))
        {
            postErrors.Add($"NavMeshSurface.center={FmtVec3(s.center)}, очікувалося {FmtVec3(ctx.NavMesh.NewCenter)}.");
        }
        if (!ApproxVec3(s.size, ctx.NavMesh.NewSize, PostCheckTolerance))
        {
            postErrors.Add($"NavMeshSurface.size={FmtVec3(s.size)}, очікувалося {FmtVec3(ctx.NavMesh.NewSize)}.");
        }
        if (s.collectObjects != ctx.NavMesh.CollectObjectsBefore)
        {
            postErrors.Add($"NavMeshSurface.collectObjects змінився: {ctx.NavMesh.CollectObjectsBefore} -> {s.collectObjects}.");
        }
        if (s.useGeometry != ctx.NavMesh.UseGeometryBefore)
        {
            postErrors.Add($"NavMeshSurface.useGeometry змінився: {ctx.NavMesh.UseGeometryBefore} -> {s.useGeometry}.");
        }
        if (s.navMeshData != ctx.NavMesh.NavMeshDataBefore)
        {
            postErrors.Add("NavMeshSurface.navMeshData посилання змінилося (асет NavMeshData не повинен змінюватися скриптом).");
        }

        return postErrors;
    }

    // ========================================================================
    // CSV LOGGING (E:\Usivka3D\D05A_Logs\D05D2b_<Mode>_<timestamp>.csv)
    // ========================================================================
    private static string WriteCsvLog(string modeTag, PlanContext ctx)
    {
        Directory.CreateDirectory(ExternalLogDir);
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        string filePath = Path.Combine(ExternalLogDir, $"{LogFilePrefix}{modeTag}_{stamp}.csv");

        var sb = new StringBuilder();
        sb.AppendLine("RowType,GoId,Label,HierarchyPath,SizingOrField,OldPosOrCenter,OldSize,NewPosOrCenter,NewSize,Status,Note");

        for (int i = 0; i < ctx.WallPlans.Count; i++)
        {
            WallPlan wp = ctx.WallPlans[i];
            string status = modeTag == "Execute" ? "UPDATED" : "DRY_RUN_PREVIEW";
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "WORLD_EDGE,{0},{1},{2},{3},{4},{5},{6},{7},{8},{9}",
                wp.Spec.GoId,
                CsvEscape(wp.Spec.Label),
                CsvEscape(wp.Spec.ExpectedPath),
                wp.SizingMode.ToString(),
                CsvEscape(FmtVec3(wp.OldPos)),
                CsvEscape(FmtVec3(wp.OldWorldSize)),
                CsvEscape(FmtVec3(wp.Spec.NewPos)),
                CsvEscape(FmtVec3(wp.Spec.NewWorldSize)),
                status,
                CsvEscape($"World bounds X[{wp.Spec.NewPos.x - wp.Spec.NewWorldSize.x * 0.5f:F1}..{wp.Spec.NewPos.x + wp.Spec.NewWorldSize.x * 0.5f:F1}] Z[{wp.Spec.NewPos.z - wp.Spec.NewWorldSize.z * 0.5f:F1}..{wp.Spec.NewPos.z + wp.Spec.NewWorldSize.z * 0.5f:F1}]")));
        }

        for (int i = 0; i < ctx.BarrierSnapshots.Count; i++)
        {
            ProtectedBarrierSnapshot bs = ctx.BarrierSnapshots[i];
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "COASTAL_BARRIER,{0},ProtectedBarrier_{1},{2},ProtectedUntouched,{3},{4},{3},{4},EXCLUDED_UNCHANGED,Disabled coastal barrier (activeSelf=false)",
                bs.Spec.GoId,
                i + 1,
                CsvEscape(bs.Spec.ExpectedPath),
                CsvEscape(FmtVec3(bs.Pos)),
                CsvEscape(FmtVec3(bs.ColliderSize))));
        }

        if (ctx.NavMesh != null)
        {
            string navStatus = modeTag == "Execute" ? "UPDATED_NO_BAKE" : "DRY_RUN_PREVIEW";
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "NAVMESH_ZONE,{0},Usivka_NavMeshSurface,{1},m_Center+m_Size,{2},{3},{4},{5},{6},{7}",
                NavMeshGoId,
                CsvEscape(NavMeshExpectedPath),
                CsvEscape(FmtVec3(ctx.NavMesh.OldCenter)),
                CsvEscape(FmtVec3(ctx.NavMesh.OldSize)),
                CsvEscape(FmtVec3(ctx.NavMesh.NewCenter)),
                CsvEscape(FmtVec3(ctx.NavMesh.NewSize)),
                navStatus,
                CsvEscape($"CollectObjects={ctx.NavMesh.CollectObjectsBefore}; UseGeometry={ctx.NavMesh.UseGeometryBefore}; NavMeshData={ctx.NavMesh.NavMeshDataPathBefore} (untouched, manual Bake required)")));
        }

        for (int i = 0; i < ctx.NpcCoverage.Count; i++)
        {
            NpcCoverageReport nr = ctx.NpcCoverage[i];
            string npcStatus = (nr.PositionInside && nr.WaypointOutside == 0) ? "INSIDE_ALL" : (nr.PositionInside ? "POS_IN_WP_PARTIAL" : "OUTSIDE");
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "NPC_COVERAGE,{0},{1},{2},Transform+Waypoints,{3},,,,{4},{5}",
                nr.Spec.GoId,
                CsvEscape(nr.Go.name),
                CsvEscape(nr.Spec.ExpectedPath),
                CsvEscape(FmtVec3(nr.Position)),
                npcStatus,
                CsvEscape($"minMargin={nr.MinMarginM:F2}m; waypoints={nr.WaypointInside}/{nr.WaypointTotal} inside (outside={nr.WaypointOutside})")));
        }

        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return filePath;
    }

    // ========================================================================
    // CONSOLE LOGGING & HELPERS
    // ========================================================================
    private static void LogReport(string title, PlanContext ctx, string csvPath, bool executed)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== {LogPrefix} {title} ===");
        sb.AppendLine($"Сцена: {ctx.ActiveScene.path} | Terrain: {ctx.Terrain.name} (GO:{ExpectedTerrainGoId}, pos={FmtVec3(ctx.Terrain.transform.position)}, size={FmtVec3(ctx.Terrain.terrainData.size)})");

        sb.AppendLine("--- 1. Ground/Edge: 4 активні стіни меж світу (±4100) ---");
        for (int i = 0; i < ctx.WallPlans.Count; i++)
        {
            WallPlan wp = ctx.WallPlans[i];
            sb.AppendLine(
                $"  • {wp.Spec.Label} (GO:{wp.Spec.GoId}, mode={wp.SizingMode}): " +
                $"pos {FmtVec3(wp.OldPos)} -> {FmtVec3(wp.Spec.NewPos)} | " +
                $"size {FmtVec3(wp.OldWorldSize)} -> {FmtVec3(wp.Spec.NewWorldSize)}");
        }
        sb.AppendLine($"Захищені вимкнені берегові бар'єри (не чіпаються): {ctx.BarrierSnapshots.Count}/4");

        sb.AppendLine("--- 2. Ground/NavMesh: зона Usivka (БЕЗ BuildNavMesh) ---");
        sb.AppendLine(
            $"  • {NavMeshExpectedPath} (GO:{NavMeshGoId}, Collect={ctx.NavMesh.CollectObjectsBefore}, Geometry={ctx.NavMesh.UseGeometryBefore}): " +
            $"center {FmtVec3(ctx.NavMesh.OldCenter)} -> {FmtVec3(ctx.NavMesh.NewCenter)} | " +
            $"size {FmtVec3(ctx.NavMesh.OldSize)} -> {FmtVec3(ctx.NavMesh.NewSize)}");
        sb.AppendLine(
            $"  • Світовий об'єм: X[{NavMeshNewCenter.x - NavMeshNewSize.x * 0.5f:F1}..{NavMeshNewCenter.x + NavMeshNewSize.x * 0.5f:F1}], " +
            $"Y[{NavMeshNewCenter.y - NavMeshNewSize.y * 0.5f:F1}..{NavMeshNewCenter.y + NavMeshNewSize.y * 0.5f:F1}], " +
            $"Z[{NavMeshNewCenter.z - NavMeshNewSize.z * 0.5f:F1}..{NavMeshNewCenter.z + NavMeshNewSize.z * 0.5f:F1}]");
        sb.AppendLine($"  • NavMeshData asset (не змінюється): {ctx.NavMesh.NavMeshDataPathBefore}");

        int npcsIn = CountNpcsInside(ctx.NpcCoverage);
        int wpTotalAll = 0;
        int wpInAll = 0;
        for (int i = 0; i < ctx.NpcCoverage.Count; i++)
        {
            wpTotalAll += ctx.NpcCoverage[i].WaypointTotal;
            wpInAll += ctx.NpcCoverage[i].WaypointInside;
        }
        sb.AppendLine($"--- 3. Покриття 13 NPC ядра Усівки в новому об'ємі NavMesh ({npcsIn}/{ctx.NpcCoverage.Count} NPC; {wpInAll}/{wpTotalAll} точок) ---");
        for (int i = 0; i < ctx.NpcCoverage.Count; i++)
        {
            NpcCoverageReport nr = ctx.NpcCoverage[i];
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "  • {0} (GO:{1}) pos={2} -> {3} (запас до краю={4:F1}м; точок у зоні={5}/{6})",
                nr.Spec.ExpectedPath, nr.Spec.GoId, FmtVec3(nr.Position),
                nr.PositionInside ? "INSIDE" : "OUTSIDE",
                nr.MinMarginM, nr.WaypointInside, nr.WaypointTotal));
        }

        if (ctx.Warnings.Count > 0)
        {
            sb.AppendLine($"Попередження ({ctx.Warnings.Count}):");
            for (int i = 0; i < ctx.Warnings.Count; i++)
            {
                sb.AppendLine($"  [WARN] {ctx.Warnings[i]}");
            }
        }

        if (executed)
        {
            sb.AppendLine("Наступні ручні дії: виберіть Ground/NavMesh -> Bake у Inspector -> збережіть сцену (Ctrl+S).");
        }
        sb.AppendLine($"CSV лог: {csvPath}");
        sb.AppendLine("=====================================================================");

        if (ctx.Warnings.Count > 0) Debug.LogWarning(sb.ToString());
        else Debug.Log(sb.ToString());
    }

    private static void LogFailure(string title, PlanContext ctx)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== {LogPrefix} {title} ===");
        for (int i = 0; i < ctx.Errors.Count; i++)
        {
            sb.AppendLine($"  [FAIL] {ctx.Errors[i]}");
        }
        sb.AppendLine("=====================================================================");
        Debug.LogError(sb.ToString());
    }

    private static Dictionary<ulong, GameObject> IndexSceneGameObjectsById(Scene scene, List<string> errors)
    {
        var map = new Dictionary<ulong, GameObject>(4096);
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

    private static bool TryResolveWithPath(Dictionary<ulong, GameObject> byGoId, ulong goId, string expectedPath, List<string> errors, out GameObject go)
    {
        if (!byGoId.TryGetValue(goId, out go) || go == null)
        {
            errors.Add($"Не знайдено об'єкт {expectedPath} за GO ID={goId}.");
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

    private static void VerifyIdentityRootContainer(Scene scene, string rootName, ulong? expectedGoId, List<string> errors)
    {
        GameObject[] roots = scene.GetRootGameObjects();
        GameObject found = null;
        for (int i = 0; i < roots.Length; i++)
        {
            if (roots[i] != null && string.Equals(roots[i].name, rootName, StringComparison.Ordinal))
            {
                found = roots[i];
                break;
            }
        }
        if (found == null)
        {
            errors.Add($"Не знайдено кореневий контейнер '{rootName}' у сцені.");
            return;
        }
        if (expectedGoId.HasValue)
        {
            ulong actualId = GlobalObjectId.GetGlobalObjectIdSlow(found).targetObjectId;
            if (actualId != expectedGoId.Value)
            {
                errors.Add($"Кореневий контейнер '{rootName}' має GO ID={actualId}, очікувалося {expectedGoId.Value}.");
            }
        }
        if (!ApproxVec3(found.transform.position, Vector3.zero, MatchTolerance) ||
            Quaternion.Angle(found.transform.rotation, Quaternion.identity) > 0.01f ||
            !ApproxVec3(found.transform.localScale, Vector3.one, MatchTolerance))
        {
            errors.Add($"Кореневий контейнер '{rootName}' не має identity Transform.");
        }
    }

    private static void InspectNpcWaypointsCoverage(GameObject npcGo, Bounds volume, ref int total, ref int inside, ref int outside)
    {
        VillagerView vv = npcGo.GetComponent<VillagerView>();
        if (vv != null)
        {
            CheckVector3ArrayInBounds(vv, "spots", volume, ref total, ref inside, ref outside);
        }

        Stroller st = npcGo.GetComponent<Stroller>();
        if (st != null)
        {
            CheckVector3ArrayInBounds(st, "stops", volume, ref total, ref inside, ref outside);
        }
    }

    private static void CheckVector3ArrayInBounds(Component comp, string propName, Bounds volume, ref int total, ref int inside, ref int outside)
    {
        var so = new SerializedObject(comp);
        SerializedProperty arr = so.FindProperty(propName);
        if (arr == null || !arr.isArray) return;
        for (int i = 0; i < arr.arraySize; i++)
        {
            Vector3 pt = arr.GetArrayElementAtIndex(i).vector3Value;
            total++;
            if (volume.Contains(pt)) inside++;
            else outside++;
        }
    }

    private static float ComputeSignedMargin(Bounds b, Vector3 p)
    {
        float dx = Mathf.Min(p.x - b.min.x, b.max.x - p.x);
        float dy = Mathf.Min(p.y - b.min.y, b.max.y - p.y);
        float dz = Mathf.Min(p.z - b.min.z, b.max.z - p.z);
        return Mathf.Min(dx, Mathf.Min(dy, dz));
    }

    private static int CountNpcsInside(List<NpcCoverageReport> list)
    {
        int count = 0;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].PositionInside) count++;
        }
        return count;
    }

    private static Vector3 AbsVec3(Vector3 v)
    {
        return new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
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
}
