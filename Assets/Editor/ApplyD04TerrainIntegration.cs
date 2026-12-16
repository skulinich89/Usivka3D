using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Sloboda.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Usivka3D.Hydrology;
using Object = UnityEngine.Object;

/// <summary>
/// Вузькоцільовий Editor-скрипт для контрольованої інтеграції D04 у вже відкритому Unity Editor.
///
/// Виконує строго три погоджені зміни на наявному Ground/Terrain (GO fileID 1742740867):
/// 1. Terrain.terrainData = Assets/Generated/Terrain_Final_4097.asset
/// 2. TerrainCollider.terrainData = Assets/Generated/Terrain_Final_4097.asset
/// 3. Transform.position = (-4100, -12, -4100) (Rotation і Scale без змін)
///
/// Гарантії безпеки:
/// - При будь-якій невідповідності початкових умов зупиняється БЕЗ змін.
/// - Використовує Undo та зберігає лише Assets/Scenes/Usivka3D.unity (не викликає AssetDatabase.SaveAssets).
/// - Не створює новий Terrain GameObject, не змінює Terrain.asset і Terrain_Final_4097.asset.
/// - Не запускає Play Mode, WorldBuilder або Supiy_Relief_Modifier.
/// </summary>
public static class ApplyD04TerrainIntegration
{
    private const string LogPrefix = "[ApplyD04TerrainIntegration]";

    private const string PreCheckMenuPath = "Usivka3D/Terrain D04/Dry Run: Pre-Check Scene & TerrainData";
    private const string ApplyMenuPath = "Usivka3D/Terrain D04/Apply D04 Terrain Integration (3 Changes + Save + 10 Checks)";

    private const string ExpectedScenePath = "Assets/Scenes/Usivka3D.unity";
    private const string OldTerrainAssetPath = "Assets/Generated/Terrain.asset";
    private const string NewTerrainAssetPath = "Assets/Generated/Terrain_Final_4097.asset";

    private const ulong ExpectedTerrainGameObjectFileId = 1742740867UL;
    private const ulong ExpectedTerrainComponentFileId = 1742740868UL;
    private const ulong ExpectedTerrainColliderFileId = 1742740869UL;

    private static readonly Vector3 ExpectedOldPosition = new Vector3(-250f, -6f, -480f);
    private static readonly Vector3 TargetPosition = new Vector3(-4100f, -12f, -4100f);
    private static readonly Vector3 ExpectedScale = Vector3.one;

    private static readonly Vector3 ExpectedOldSize = new Vector3(8200f, 12f, 8200f);
    private static readonly Vector3 ExpectedNewSize = new Vector3(8200f, 32f, 8200f);

    private const int ExpectedOldHeightmapRes = 1025;
    private const int ExpectedNewHeightmapRes = 4097;
    private const int ExpectedNewAlphamapRes = 2048;
    private const int ExpectedLayerCount = 4;
    private const int ExpectedDetailPrototypeCount = 5;

    private static readonly string[] ExpectedCanonicalLayerNames = { "Grass", "Path", "Woods", "Sand" };

    private const float PosTolerance = 0.001f;
    private const float AngleTolerance = 0.001f;

    private sealed class PreCheckContext
    {
        public bool Passed;
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> Notes = new List<string>();

        public Scene ActiveScene;
        public Terrain Terrain;
        public TerrainCollider TerrainCollider;
        public GameObject TerrainGameObject;
        public ulong TerrainGameObjectFileId;
        public ulong TerrainComponentFileId;
        public ulong TerrainColliderFileId;

        public TerrainData OldTerrainData;
        public TerrainData NewTerrainData;
        public int OldTerrainLayerCount;
        public int OldNonNullTerrainLayerCount;

        public GameRoot GameRoot;
        public SupiyTerrainReliefModifier SupiyModifier;

        public string OldTerrainAssetDiskPath;
        public string NewTerrainAssetDiskPath;
        public string SceneDiskPath;
        public string OldTerrainSha256Before;
        public string NewTerrainSha256Before;

        public int OtherTransformsCountBefore;
        public string OtherTransformsHashBefore;
    }

    [MenuItem(PreCheckMenuPath, false, 200)]
    public static void DryRunPreCheck()
    {
        PreCheckContext ctx = RunPreChecks();
        LogPreCheckReport("DRY RUN PRE-CHECK (БЕЗ ЗМІН)", ctx);
    }

    [MenuItem(ApplyMenuPath, false, 201)]
    public static void ApplyD04Integration()
    {
        // Крок 1. Повна контрольна перевірка перед будь-якими змінами
        PreCheckContext ctx = RunPreChecks();
        if (!ctx.Passed)
        {
            LogPreCheckReport("ЗУПИНЕНО ДО ЗМІН (PRE-CHECK FAIL)", ctx);
            return;
        }

        // Крок 2. Виконання строго трьох погоджених змін із Undo
        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("D04 Controlled Terrain Scene Integration");

        // Зміна 1 — Terrain component
        Undo.RecordObject(ctx.Terrain, "D04 Assign Terrain_Final_4097 to Terrain");
        ctx.Terrain.terrainData = ctx.NewTerrainData;
        EditorUtility.SetDirty(ctx.Terrain);

        // Зміна 2 — TerrainCollider
        Undo.RecordObject(ctx.TerrainCollider, "D04 Assign Terrain_Final_4097 to TerrainCollider");
        ctx.TerrainCollider.terrainData = ctx.NewTerrainData;
        EditorUtility.SetDirty(ctx.TerrainCollider);

        // Зміна 3 — Transform Position (-4100, -12, -4100), Rotation та Scale без змін
        Undo.RecordObject(ctx.Terrain.transform, "D04 Move Ground/Terrain to (-4100, -12, -4100)");
        ctx.Terrain.transform.position = TargetPosition;
        EditorUtility.SetDirty(ctx.Terrain.transform);

        Undo.CollapseUndoOperations(undoGroup);
        Physics.SyncTransforms();

        // Крок 4a. Збереження ТІЛЬКИ Assets/Scenes/Usivka3D.unity (AssetDatabase.SaveAssets НЕ викликається!)
        EditorSceneManager.MarkSceneDirty(ctx.ActiveScene);
        bool sceneSaved = EditorSceneManager.SaveScene(ctx.ActiveScene);

        // Крок 4b. Усі 10 пост-перевірок через Unity API та стан на диску
        RunPostChecksAndLogReport(ctx, sceneSaved);
    }

    private static PreCheckContext RunPreChecks()
    {
        var ctx = new PreCheckContext();

        // 1. Play Mode guard
        if (Application.isPlaying)
        {
            ctx.Errors.Add("Unity Editor перебуває у Play Mode. Вийдіть із Play Mode перед виконанням D04.");
            return ctx;
        }

        // 2. Активна сцена
        ctx.ActiveScene = SceneManager.GetActiveScene();
        if (!ctx.ActiveScene.IsValid() || !ctx.ActiveScene.isLoaded)
        {
            ctx.Errors.Add("Активна сцена недійсна або не завантажена.");
            return ctx;
        }

        string activePath = (ctx.ActiveScene.path ?? string.Empty).Replace('\\', '/');
        if (!string.Equals(activePath, ExpectedScenePath, StringComparison.OrdinalIgnoreCase))
        {
            ctx.Errors.Add($"Активна сцена '{activePath}', очікувалося '{ExpectedScenePath}'.");
            return ctx;
        }

        if (ctx.ActiveScene.isDirty)
        {
            ctx.Errors.Add("Активна сцена має незбережені зміни (isDirty == true). Збережіть або скасуйте їх перед D04, щоб уникнути сторонніх змін.");
            return ctx;
        }

        // 3. Пошук Terrain у сцені
        Terrain[] allTerrains = Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include);
        if (allTerrains.Length != 1)
        {
            ctx.Errors.Add($"У сцені знайдено {allTerrains.Length} компонентів Terrain, очікувався рівно 1 (Ground/Terrain).");
            return ctx;
        }

        ctx.Terrain = allTerrains[0];
        ctx.TerrainGameObject = ctx.Terrain.gameObject;
        ctx.TerrainCollider = ctx.TerrainGameObject.GetComponent<TerrainCollider>();
        if (ctx.TerrainCollider == null)
        {
            ctx.Errors.Add("На об'єкті Terrain відсутній компонент TerrainCollider.");
            return ctx;
        }

        string hierarchyPath = GetHierarchyPath(ctx.Terrain.transform);
        if (!string.Equals(hierarchyPath, "Ground/Terrain", StringComparison.Ordinal))
        {
            ctx.Errors.Add($"Шлях Terrain в ієрархії '{hierarchyPath}', очікувалося 'Ground/Terrain'.");
        }

        ctx.TerrainGameObjectFileId = GlobalObjectId.GetGlobalObjectIdSlow(ctx.TerrainGameObject).targetObjectId;
        ctx.TerrainComponentFileId = GlobalObjectId.GetGlobalObjectIdSlow(ctx.Terrain).targetObjectId;
        ctx.TerrainColliderFileId = GlobalObjectId.GetGlobalObjectIdSlow(ctx.TerrainCollider).targetObjectId;

        if (ctx.TerrainGameObjectFileId != ExpectedTerrainGameObjectFileId)
        {
            ctx.Errors.Add($"GameObject fileID={ctx.TerrainGameObjectFileId}, очікувалося {ExpectedTerrainGameObjectFileId}.");
        }
        if (ctx.TerrainComponentFileId != ExpectedTerrainComponentFileId)
        {
            ctx.Errors.Add($"Terrain component fileID={ctx.TerrainComponentFileId}, очікувалося {ExpectedTerrainComponentFileId}.");
        }
        if (ctx.TerrainColliderFileId != ExpectedTerrainColliderFileId)
        {
            ctx.Errors.Add($"TerrainCollider component fileID={ctx.TerrainColliderFileId}, очікувалося {ExpectedTerrainColliderFileId}.");
        }

        Transform groundParent = ctx.Terrain.transform.parent;
        if (groundParent == null ||
            !ApproximatelyEqual(groundParent.position, Vector3.zero) ||
            Quaternion.Angle(groundParent.rotation, Quaternion.identity) > AngleTolerance ||
            !ApproximatelyEqual(groundParent.localScale, Vector3.one))
        {
            ctx.Errors.Add("Батьківський контейнер 'Ground' не має identity Transform (0,0,0) / (0,0,0) / (1,1,1).");
        }

        if (!ApproximatelyEqual(ctx.Terrain.transform.position, ExpectedOldPosition))
        {
            ctx.Errors.Add($"Поточна Position Ground/Terrain = {FormatVec3(ctx.Terrain.transform.position)}, очікувалося {FormatVec3(ExpectedOldPosition)}.");
        }
        if (Quaternion.Angle(ctx.Terrain.transform.rotation, Quaternion.identity) > AngleTolerance)
        {
            ctx.Errors.Add($"Поточна Rotation Ground/Terrain = {FormatVec3(ctx.Terrain.transform.eulerAngles)}, очікувалося (0, 0, 0).");
        }
        if (!ApproximatelyEqual(ctx.Terrain.transform.localScale, ExpectedScale))
        {
            ctx.Errors.Add($"Поточний Scale Ground/Terrain = {FormatVec3(ctx.Terrain.transform.localScale)}, очікувалося (1, 1, 1).");
        }

        // 4. Перевірка старого Terrain.asset через Unity API
        ctx.OldTerrainData = AssetDatabase.LoadAssetAtPath<TerrainData>(OldTerrainAssetPath);
        if (ctx.OldTerrainData == null)
        {
            ctx.Errors.Add($"Не вдалося завантажити старий TerrainData '{OldTerrainAssetPath}'.");
            return ctx;
        }

        if (ctx.Terrain.terrainData != ctx.OldTerrainData)
        {
            ctx.Errors.Add($"Terrain.terrainData зараз вказує на '{(ctx.Terrain.terrainData != null ? AssetDatabase.GetAssetPath(ctx.Terrain.terrainData) : "null")}', очікувалося '{OldTerrainAssetPath}'.");
        }
        if (ctx.TerrainCollider.terrainData != ctx.OldTerrainData)
        {
            ctx.Errors.Add($"TerrainCollider.terrainData зараз вказує на '{(ctx.TerrainCollider.terrainData != null ? AssetDatabase.GetAssetPath(ctx.TerrainCollider.terrainData) : "null")}', очікувалося '{OldTerrainAssetPath}'.");
        }

        if (!ApproximatelyEqual(ctx.OldTerrainData.size, ExpectedOldSize))
        {
            ctx.Errors.Add($"Старий Terrain.asset size={FormatVec3(ctx.OldTerrainData.size)}, очікувалося {FormatVec3(ExpectedOldSize)}.");
        }
        if (ctx.OldTerrainData.heightmapResolution != ExpectedOldHeightmapRes)
        {
            ctx.Errors.Add($"Старий Terrain.asset heightmapResolution={ctx.OldTerrainData.heightmapResolution}, очікувалося {ExpectedOldHeightmapRes}.");
        }
        int oldDetailCount = ctx.OldTerrainData.detailPrototypes != null ? ctx.OldTerrainData.detailPrototypes.Length : 0;
        if (oldDetailCount != ExpectedDetailPrototypeCount)
        {
            ctx.Errors.Add($"Старий Terrain.asset detailPrototypes={oldDetailCount}, очікувалося {ExpectedDetailPrototypeCount}.");
        }

        // Обов'язкова перевірка фактичного стану TerrainLayers старого Terrain.asset (Крок 1.5)
        TerrainLayer[] oldLayers = ctx.OldTerrainData.terrainLayers;
        ctx.OldTerrainLayerCount = oldLayers != null ? oldLayers.Length : 0;
        ctx.OldNonNullTerrainLayerCount = 0;
        if (oldLayers != null)
        {
            for (int i = 0; i < oldLayers.Length; i++)
            {
                if (oldLayers[i] != null)
                {
                    ctx.OldNonNullTerrainLayerCount++;
                }
            }
        }

        if (ctx.OldTerrainLayerCount != ExpectedLayerCount || ctx.OldNonNullTerrainLayerCount != 0)
        {
            ctx.Errors.Add(
                $"Стан TerrainLayers старого '{OldTerrainAssetPath}' відрізняється від D04-звіту: " +
                $"Length={ctx.OldTerrainLayerCount}, nonNull={ctx.OldNonNullTerrainLayerCount} (у D04-звіті: Length=4, усі 4 null). " +
                $"Зупинка без змін згідно з вимогою Кроку 1.5.");
        }
        else
        {
            ctx.Notes.Add("Підтверджено стан TerrainLayers старого Terrain.asset: Length=4, усі 4 слоти null (повний збіг із D04-звітом).");
        }

        // 5. Перевірка нового Terrain_Final_4097.asset через Unity API
        ctx.NewTerrainData = AssetDatabase.LoadAssetAtPath<TerrainData>(NewTerrainAssetPath);
        if (ctx.NewTerrainData == null)
        {
            ctx.Errors.Add($"Не вдалося завантажити новий TerrainData '{NewTerrainAssetPath}'.");
            return ctx;
        }

        if (!ApproximatelyEqual(ctx.NewTerrainData.size, ExpectedNewSize))
        {
            ctx.Errors.Add($"Новий Terrain_Final_4097.asset size={FormatVec3(ctx.NewTerrainData.size)}, очікувалося {FormatVec3(ExpectedNewSize)}.");
        }
        if (ctx.NewTerrainData.heightmapResolution != ExpectedNewHeightmapRes)
        {
            ctx.Errors.Add($"Новий Terrain_Final_4097.asset heightmapResolution={ctx.NewTerrainData.heightmapResolution}, очікувалося {ExpectedNewHeightmapRes}.");
        }
        if (ctx.NewTerrainData.alphamapResolution != ExpectedNewAlphamapRes)
        {
            ctx.Errors.Add($"Новий Terrain_Final_4097.asset alphamapResolution={ctx.NewTerrainData.alphamapResolution}, очікувалося {ExpectedNewAlphamapRes}.");
        }
        int newDetailCount = ctx.NewTerrainData.detailPrototypes != null ? ctx.NewTerrainData.detailPrototypes.Length : 0;
        if (newDetailCount != ExpectedDetailPrototypeCount)
        {
            ctx.Errors.Add($"Новий Terrain_Final_4097.asset detailPrototypes={newDetailCount}, очікувалося {ExpectedDetailPrototypeCount}.");
        }

        TerrainLayer[] newLayers = ctx.NewTerrainData.terrainLayers;
        if (newLayers == null || newLayers.Length != ExpectedLayerCount)
        {
            ctx.Errors.Add($"Новий Terrain_Final_4097.asset terrainLayers.Length={newLayers?.Length ?? 0}, очікувалося {ExpectedLayerCount}.");
        }
        else
        {
            for (int i = 0; i < ExpectedLayerCount; i++)
            {
                if (newLayers[i] == null || !string.Equals(newLayers[i].name, ExpectedCanonicalLayerNames[i], StringComparison.Ordinal))
                {
                    ctx.Errors.Add(
                        $"Новий Terrain_Final_4097.asset terrainLayers[{i}]='{(newLayers[i] != null ? newLayers[i].name : "null")}', " +
                        $"очікувалося '{ExpectedCanonicalLayerNames[i]}'.");
                }
            }
        }

        // 6. Перевірка залежностей у сцені до змін (GameRoot.terrain, Supiy_Relief_Modifier.targetTerrain)
        GameRoot[] roots = Object.FindObjectsByType<GameRoot>(FindObjectsInactive.Include);
        if (roots.Length != 1)
        {
            ctx.Errors.Add($"Знайдено {roots.Length} компонентів GameRoot, очікувався 1.");
        }
        else
        {
            ctx.GameRoot = roots[0];
            if (ctx.GameRoot.terrain != ctx.Terrain)
            {
                ctx.Errors.Add("GameRoot.terrain не вказує на Ground/Terrain до змін.");
            }
        }

        SupiyTerrainReliefModifier[] mods = Object.FindObjectsByType<SupiyTerrainReliefModifier>(FindObjectsInactive.Include);
        if (mods.Length != 1)
        {
            ctx.Errors.Add($"Знайдено {mods.Length} компонентів SupiyTerrainReliefModifier, очікувався 1.");
        }
        else
        {
            ctx.SupiyModifier = mods[0];
            Terrain modTerrain = GetSupiyTargetTerrain(ctx.SupiyModifier);
            if (modTerrain != ctx.Terrain)
            {
                ctx.Errors.Add("Supiy_Relief_Modifier.targetTerrain не вказує на Ground/Terrain до змін.");
            }
        }

        // 7. Дискові SHA-256 та знімок усіх інших Transform у сцені
        ctx.OldTerrainAssetDiskPath = AssetPathToDiskPath(OldTerrainAssetPath);
        ctx.NewTerrainAssetDiskPath = AssetPathToDiskPath(NewTerrainAssetPath);
        ctx.SceneDiskPath = AssetPathToDiskPath(ExpectedScenePath);

        if (!File.Exists(ctx.OldTerrainAssetDiskPath))
        {
            ctx.Errors.Add($"Файл не знайдено на диску: {ctx.OldTerrainAssetDiskPath}");
        }
        else
        {
            ctx.OldTerrainSha256Before = ComputeFileSha256(ctx.OldTerrainAssetDiskPath);
        }

        if (!File.Exists(ctx.NewTerrainAssetDiskPath))
        {
            ctx.Errors.Add($"Файл не знайдено на диску: {ctx.NewTerrainAssetDiskPath}");
        }
        else
        {
            ctx.NewTerrainSha256Before = ComputeFileSha256(ctx.NewTerrainAssetDiskPath);
        }

        ComputeOtherTransformsSnapshot(ctx.Terrain.transform, out ctx.OtherTransformsCountBefore, out ctx.OtherTransformsHashBefore);

        ctx.Passed = ctx.Errors.Count == 0;
        return ctx;
    }

    private static void RunPostChecksAndLogReport(PreCheckContext ctx, bool sceneSaved)
    {
        var failures = new List<string>();
        var warnings = new List<string>();

        if (!sceneSaved)
        {
            failures.Add("EditorSceneManager.SaveScene повернув false.");
        }
        if (ctx.ActiveScene.isDirty)
        {
            failures.Add("Сцена залишається dirty після SaveScene.");
        }

        // 1. Terrain.terrainData посилається саме на новий TerrainData
        bool check1 = ctx.Terrain != null && ctx.Terrain.terrainData == ctx.NewTerrainData;
        if (!check1) failures.Add("Check 1 FAIL: Terrain.terrainData не дорівнює Terrain_Final_4097.asset.");

        // 2. TerrainCollider.terrainData посилається на той самий новий TerrainData
        bool check2 = ctx.TerrainCollider != null && ctx.TerrainCollider.terrainData == ctx.NewTerrainData;
        if (!check2) failures.Add("Check 2 FAIL: TerrainCollider.terrainData не дорівнює Terrain_Final_4097.asset.");

        // 3. Обидва посилання збігаються
        bool check3 = ctx.Terrain != null && ctx.TerrainCollider != null &&
                      ctx.Terrain.terrainData != null &&
                      ctx.Terrain.terrainData == ctx.TerrainCollider.terrainData;
        if (!check3) failures.Add("Check 3 FAIL: Terrain.terrainData != TerrainCollider.terrainData.");

        // 4. Terrain GameObject залишився тим самим
        ulong postGoId = GlobalObjectId.GetGlobalObjectIdSlow(ctx.Terrain.gameObject).targetObjectId;
        ulong postTerrainId = GlobalObjectId.GetGlobalObjectIdSlow(ctx.Terrain).targetObjectId;
        ulong postColliderId = GlobalObjectId.GetGlobalObjectIdSlow(ctx.TerrainCollider).targetObjectId;
        string postPath = GetHierarchyPath(ctx.Terrain.transform);
        bool check4 = ctx.Terrain.gameObject == ctx.TerrainGameObject &&
                      postGoId == ExpectedTerrainGameObjectFileId &&
                      postTerrainId == ExpectedTerrainComponentFileId &&
                      postColliderId == ExpectedTerrainColliderFileId &&
                      string.Equals(postPath, "Ground/Terrain", StringComparison.Ordinal);
        if (!check4) failures.Add($"Check 4 FAIL: Terrain GameObject змінився (path='{postPath}', goId={postGoId}, terrainId={postTerrainId}, colliderId={postColliderId}).");

        // 5. Transform Position (-4100, -12, -4100), Rotation (0, 0, 0), Scale (1, 1, 1)
        Vector3 postPos = ctx.Terrain.transform.position;
        Quaternion postRot = ctx.Terrain.transform.rotation;
        Vector3 postScale = ctx.Terrain.transform.localScale;
        bool check5 = ApproximatelyEqual(postPos, TargetPosition) &&
                      Quaternion.Angle(postRot, Quaternion.identity) <= AngleTolerance &&
                      ApproximatelyEqual(postScale, ExpectedScale);
        if (!check5) failures.Add($"Check 5 FAIL: Transform не відповідає цільовому: pos={FormatVec3(postPos)}, euler={FormatVec3(ctx.Terrain.transform.eulerAngles)}, scale={FormatVec3(postScale)}.");

        // 6. World Bounds: X[-4100,+4100], Z[-4100,+4100], Y[-12,+20]
        Vector3 minB = postPos;
        Vector3 maxB = postPos + ctx.Terrain.terrainData.size;
        Bounds colBounds = ctx.TerrainCollider.bounds;
        bool check6 = ApproximatelyEqual(minB, new Vector3(-4100f, -12f, -4100f)) &&
                      ApproximatelyEqual(maxB, new Vector3(4100f, 20f, 4100f));
        if (!check6)
        {
            failures.Add($"Check 6 FAIL: World Bounds = X[{minB.x:F3},{maxB.x:F3}], Z[{minB.z:F3},{maxB.z:F3}], Y[{minB.y:F3},{maxB.y:F3}].");
        }

        // Контрольний замір висоти церкви (+800, -350) через Terrain.SampleHeight
        float churchSampleY = ctx.Terrain.SampleHeight(new Vector3(800f, 0f, -350f)) + postPos.y;
        if (Mathf.Abs(churchSampleY - 2.959453f) > 0.002f)
        {
            warnings.Add(string.Format(
                CultureInfo.InvariantCulture,
                "Контрольна точка церкви (+800,-350): SampleHeight+pos.y = {0:F6} (очікувано ~2.9595).",
                churchSampleY));
        }

        // 7. GameRoot.terrain і Supiy_Relief_Modifier.targetTerrain продовжують посилатися на той самий Terrain
        Terrain postSupiyTerrain = GetSupiyTargetTerrain(ctx.SupiyModifier);
        bool check7 = ctx.GameRoot != null && ctx.GameRoot.terrain == ctx.Terrain &&
                      ctx.SupiyModifier != null && postSupiyTerrain == ctx.Terrain;
        if (!check7) failures.Add("Check 7 FAIL: Порушено посилання GameRoot.terrain або Supiy_Relief_Modifier.targetTerrain.");

        // 8. У сцені не створився другий Terrain GameObject
        Terrain[] postTerrains = Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include);
        bool check8 = postTerrains.Length == 1 && postTerrains[0] == ctx.Terrain;
        if (!check8) failures.Add($"Check 8 FAIL: У сцені знайдено {postTerrains.Length} об'єктів Terrain.");

        // 9. Старий Terrain.asset (та новий Terrain_Final_4097.asset) не змінені на диску
        string oldShaAfter = ComputeFileSha256(ctx.OldTerrainAssetDiskPath);
        string newShaAfter = ComputeFileSha256(ctx.NewTerrainAssetDiskPath);
        bool check9 = string.Equals(oldShaAfter, ctx.OldTerrainSha256Before, StringComparison.OrdinalIgnoreCase) &&
                      string.Equals(newShaAfter, ctx.NewTerrainSha256Before, StringComparison.OrdinalIgnoreCase);
        if (!check9)
        {
            failures.Add($"Check 9 FAIL: SHA-256 TerrainData змінився! oldBefore={ctx.OldTerrainSha256Before}, oldAfter={oldShaAfter}; newBefore={ctx.NewTerrainSha256Before}, newAfter={newShaAfter}.");
        }

        // 10. Жодні інші об'єкти сцени не переміщені та не змінені
        ComputeOtherTransformsSnapshot(ctx.Terrain.transform, out int otherCountAfter, out string otherHashAfter);
        bool check10 = otherCountAfter == ctx.OtherTransformsCountBefore &&
                       string.Equals(otherHashAfter, ctx.OtherTransformsHashBefore, StringComparison.Ordinal);
        if (!check10)
        {
            failures.Add($"Check 10 FAIL: Інші Transform сцени змінилися (count {ctx.OtherTransformsCountBefore}->{otherCountAfter}, hash {ctx.OtherTransformsHashBefore}->{otherHashAfter}).");
        }

        string sceneShaAfter = File.Exists(ctx.SceneDiskPath) ? ComputeFileSha256(ctx.SceneDiskPath) : "<NOT FOUND>";
        string verdict = failures.Count > 0 ? "FAIL" : (warnings.Count > 0 ? "PASS WITH WARNINGS" : "PASS");

        var sb = new StringBuilder();
        sb.AppendLine($"=== {LogPrefix} ЗВІТ ВИКОНАННЯ D04 ===");
        sb.AppendLine($"РЕЗУЛЬТАТ: {verdict}");
        sb.AppendLine($"Сцена збережена: {sceneSaved} | isDirty={ctx.ActiveScene.isDirty}");
        sb.AppendLine();
        sb.AppendLine("--- Виконані 3 зміни на Ground/Terrain (GO fileID 1742740867) ---");
        sb.AppendLine($"1. Terrain.terrainData -> {AssetDatabase.GetAssetPath(ctx.Terrain.terrainData)}");
        sb.AppendLine($"2. TerrainCollider.terrainData -> {AssetDatabase.GetAssetPath(ctx.TerrainCollider.terrainData)}");
        sb.AppendLine($"3. Transform.position -> {FormatVec3(postPos)} (Rotation={FormatVec3(ctx.Terrain.transform.eulerAngles)}, Scale={FormatVec3(postScale)})");
        sb.AppendLine();
        sb.AppendLine("--- Результати 10 пост-перевірок ---");
        sb.AppendLine($"  [1] Terrain.terrainData == Terrain_Final_4097: {(check1 ? "PASS" : "FAIL")}");
        sb.AppendLine($"  [2] TerrainCollider.terrainData == Terrain_Final_4097: {(check2 ? "PASS" : "FAIL")}");
        sb.AppendLine($"  [3] Terrain і TerrainCollider посилаються на один TerrainData: {(check3 ? "PASS" : "FAIL")}");
        sb.AppendLine($"  [4] Той самий Terrain GameObject (GO={postGoId}, Terrain={postTerrainId}, Collider={postColliderId}): {(check4 ? "PASS" : "FAIL")}");
        sb.AppendLine($"  [5] Transform Position/Rotation/Scale точні: {(check5 ? "PASS" : "FAIL")}");
        sb.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "  [6] World Bounds X[{0:F1},{1:F1}] Z[{2:F1},{3:F1}] Y[{4:F1},{5:F1}] (ColliderBounds min={6}, max={7}): {8}",
            minB.x, maxB.x, minB.z, maxB.z, minB.y, maxB.y, FormatVec3(colBounds.min), FormatVec3(colBounds.max), (check6 ? "PASS" : "FAIL")));
        sb.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "      Контрольна висота церкви (+800, -350): UnityY={0:+0.0000;-0.0000} (очік. +2.9595)",
            churchSampleY));
        sb.AppendLine($"  [7] GameRoot.terrain і Supiy_Relief_Modifier.targetTerrain збережені: {(check7 ? "PASS" : "FAIL")}");
        sb.AppendLine($"  [8] Рівно 1 Terrain GameObject у сцені (count={postTerrains.Length}): {(check8 ? "PASS" : "FAIL")}");
        sb.AppendLine($"  [9] Старий Terrain.asset і новий Terrain_Final_4097.asset не змінені: {(check9 ? "PASS" : "FAIL")}");
        sb.AppendLine($"  [10] Інші об'єкти сцени не переміщені (otherTransforms={otherCountAfter}, hash збігається): {(check10 ? "PASS" : "FAIL")}");
        sb.AppendLine();
        sb.AppendLine("--- SHA-256 файлів ---");
        sb.AppendLine($"  Assets/Scenes/Usivka3D.unity:           {sceneShaAfter}");
        sb.AppendLine($"  Assets/Generated/Terrain.asset:         {oldShaAfter} (без змін)");
        sb.AppendLine($"  Assets/Generated/Terrain_Final_4097:    {newShaAfter} (без змін)");

        if (warnings.Count > 0)
        {
            sb.AppendLine("--- ПОПЕРЕДЖЕННЯ ---");
            for (int i = 0; i < warnings.Count; i++)
            {
                sb.AppendLine($"  ! {warnings[i]}");
            }
        }

        if (failures.Count > 0)
        {
            sb.AppendLine("--- ПОМИЛКИ ---");
            for (int i = 0; i < failures.Count; i++)
            {
                sb.AppendLine($"  X {failures[i]}");
            }
        }

        sb.AppendLine("==========================================");

        if (failures.Count > 0)
        {
            Debug.LogError(sb.ToString());
        }
        else if (warnings.Count > 0)
        {
            Debug.LogWarning(sb.ToString());
        }
        else
        {
            Debug.Log(sb.ToString());
        }
    }

    private static void LogPreCheckReport(string title, PreCheckContext ctx)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== {LogPrefix} {title} ===");
        sb.AppendLine($"СТАТУС PRE-CHECK: {(ctx.Passed ? "PASS" : "FAIL")}");
        sb.AppendLine($"Сцена: {ctx.ActiveScene.path} | isDirty={ctx.ActiveScene.isDirty}");
        if (ctx.Terrain != null)
        {
            sb.AppendLine($"Terrain GO: {GetHierarchyPath(ctx.Terrain.transform)} (GO={ctx.TerrainGameObjectFileId}, Terrain={ctx.TerrainComponentFileId}, Collider={ctx.TerrainColliderFileId})");
            sb.AppendLine($"Transform зараз: pos={FormatVec3(ctx.Terrain.transform.position)}, euler={FormatVec3(ctx.Terrain.transform.eulerAngles)}, scale={FormatVec3(ctx.Terrain.transform.localScale)}");
        }
        if (ctx.OldTerrainData != null)
        {
            sb.AppendLine($"Старий Terrain.asset: size={FormatVec3(ctx.OldTerrainData.size)}, heightmapRes={ctx.OldTerrainData.heightmapResolution}, layers={ctx.OldTerrainLayerCount} (nonNull={ctx.OldNonNullTerrainLayerCount}), details={ctx.OldTerrainData.detailPrototypes?.Length ?? 0}");
        }
        if (ctx.NewTerrainData != null)
        {
            string[] newNames = new string[ctx.NewTerrainData.terrainLayers?.Length ?? 0];
            for (int i = 0; i < newNames.Length; i++)
            {
                newNames[i] = ctx.NewTerrainData.terrainLayers[i] != null ? ctx.NewTerrainData.terrainLayers[i].name : "null";
            }
            sb.AppendLine($"Новий Terrain_Final_4097.asset: size={FormatVec3(ctx.NewTerrainData.size)}, heightmapRes={ctx.NewTerrainData.heightmapResolution}, alphamapRes={ctx.NewTerrainData.alphamapResolution}, layers=[{string.Join(", ", newNames)}], details={ctx.NewTerrainData.detailPrototypes?.Length ?? 0}");
        }
        for (int i = 0; i < ctx.Notes.Count; i++)
        {
            sb.AppendLine($"  [INFO] {ctx.Notes[i]}");
        }
        for (int i = 0; i < ctx.Errors.Count; i++)
        {
            sb.AppendLine($"  [FAIL] {ctx.Errors[i]}");
        }
        sb.AppendLine("==========================================");

        if (ctx.Passed)
        {
            Debug.Log(sb.ToString());
        }
        else
        {
            Debug.LogError(sb.ToString());
        }
    }

    private static Terrain GetSupiyTargetTerrain(SupiyTerrainReliefModifier mod)
    {
        if (mod == null) return null;
        SerializedObject so = new SerializedObject(mod);
        SerializedProperty prop = so.FindProperty("targetTerrain");
        return prop != null ? prop.objectReferenceValue as Terrain : null;
    }

    private static void ComputeOtherTransformsSnapshot(Transform excludedTerrain, out int count, out string sha256)
    {
        Transform[] all = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include);
        var entries = new List<string>(all.Length);
        for (int i = 0; i < all.Length; i++)
        {
            Transform t = all[i];
            if (t == null || t == excludedTerrain)
            {
                continue;
            }

            Vector3 p = t.localPosition;
            Quaternion r = t.localRotation;
            Vector3 s = t.localScale;
            entries.Add(string.Format(
                CultureInfo.InvariantCulture,
                "{0}|{1}|{2}|{3:R},{4:R},{5:R}|{6:R},{7:R},{8:R},{9:R}|{10:R},{11:R},{12:R}|{13}",
                RuntimeHelpers.GetHashCode(t), t.name, t.GetSiblingIndex(), p.x, p.y, p.z, r.x, r.y, r.z, r.w, s.x, s.y, s.z, t.gameObject.activeSelf ? 1 : 0));
        }

        entries.Sort(StringComparer.Ordinal);
        count = entries.Count;

        string joined = string.Join("\n", entries);
        byte[] bytes = Encoding.UTF8.GetBytes(joined);
        using (SHA256 sha = SHA256.Create())
        {
            sha256 = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty).ToUpperInvariant();
        }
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

    private static string AssetPathToDiskPath(string assetRelativePath)
    {
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        return Path.GetFullPath(Path.Combine(projectRoot, assetRelativePath));
    }

    private static string ComputeFileSha256(string diskPath)
    {
        using (FileStream fs = File.OpenRead(diskPath))
        using (SHA256 sha = SHA256.Create())
        {
            return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", string.Empty).ToUpperInvariant();
        }
    }

    private static bool ApproximatelyEqual(Vector3 a, Vector3 b)
    {
        return Mathf.Abs(a.x - b.x) <= PosTolerance &&
               Mathf.Abs(a.y - b.y) <= PosTolerance &&
               Mathf.Abs(a.z - b.z) <= PosTolerance;
    }

    private static string FormatVec3(Vector3 v)
    {
        return string.Format(CultureInfo.InvariantCulture, "({0:F3}, {1:F3}, {2:F3})", v.x, v.y, v.z);
    }
}
