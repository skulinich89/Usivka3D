using System;
using System.Collections.Generic;
using System.Text;
using Sloboda.Game;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

public static class FixBushesNow
{
    private const string LogPrefix = "[FixBushesNow]";
    private const string DryRunMenuPath = "Usivka3D/Dry Run: Check Floating Bushes";
    private const string FixMenuPath = "Usivka3D/Fix All Floating Bushes Now";
    private const string RepairNestedMenuPath = "Usivka3D/Repair Nested Bush Child Y Offsets (Reset Child Y to 0)";

    // Допустимі імена вкладених дочірніх вузлів куща (у WorldBuilder/Figures їхній localPosition.y завжди 0)
    private static readonly string[] KnownNestedBushChildNames =
    {
        "mesh", "visual", "bush", "bushflowers", "fruit"
    };

    // Узгоджено з FixTreesNow.cs: невелике заглиблення (-0.05 м) для надійної посадки на схилах
    private const float SinkOffset = -0.05f;
    private const float HeightTolerance = 0.01f;
    private const float NestedOffsetWarningThreshold = 0.05f;
    private const int MaxDetailedMoveLogEntries = 25;

    // Усі ключові слова дерев із FixTreesNow.cs (обов'язково виключаються)
    private static readonly string[] TreeNameKeywords =
    {
        "tree", "pine", "birch", "oak", "spruce", "acacia", "willow", "alder", "aspen", "maple",
        "дерев", "сосн", "дуб", "берез", "ялин", "акац", "верб", "вільх", "осик", "клен", "дрова"
    };

    // Додаткові ключові слова плодових дерев та пнів у проєкті
    private static readonly string[] ExtraTreeKeywords =
    {
        "stump", "пень", "яблун", "груш", "слив", "вишн", "лип", "apple", "pear", "plum", "cherry"
    };

    // Однозначні ключові слова кущів (назви моделей, об'єктів та ягідних кущів)
    private static readonly string[] StrongBushKeywords =
    {
        "bush", "bushflowers", "shrub", "hedge", "bramble", "thicket",
        "blackberry", "raspberry", "currant", "redcurrant",
        "кущ", "чагар", "підлісок", "ожин", "малин", "смородин", "порічк"
    };

    // Слабкі/неоднозначні рослинні ключові слова: потрапляють у список неоднозначних (не чіпаємо автоматично)
    private static readonly string[] AmbiguousVegetationKeywords =
    {
        "forage", "foliage", "plant", "vegetation", "flora", "berry", "herb",
        "mushroom", "wort", "flax", "flower", "bloom",
        "ягод", "дикорос", "рослин", "гриб", "звіробій", "льон", "квіт"
    };

    // Кореневі контейнери сцен, які можуть містити кущі серед інших об'єктів (самі контейнери не рухаємо)
    private static readonly string[] SceneGroupContainers =
    {
        "forest", "village", "farm", "ground", "environment", "world", "props", "vegetation", "foliage", "nature"
    };

    // Назви контейнерів-груп саме для кущів (якщо контейнер без власного Mesh/StationView, обробляємо його дітей)
    private static readonly string[] BushContainerKeywords =
    {
        "bushes", "shrubs", "bushgroup", "bush_group", "shrubgroup", "undergrowth", "кущі", "чагарники"
    };

    // Піддерева, які гарантовано НЕ містять світових кущів на Terrain (зокрема Player/Camera/Hands/grip/*)
    private static readonly string[] ExcludedRootSubtrees =
    {
        "player", "people", "wild", "game", "floodplain_settlements", "supiy_relief_modifier"
    };

    // Трава, очерет та сільськогосподарські культури (включно з TallGrass і Sunflower)
    private static readonly string[] GrassAndCropKeywords =
    {
        "tallgrass", "grass", "grasspatch", "tuft", "reed", "hay", "stubble", "lawn",
        "field_", "crop", "wheat", "oats", "barley", "hemp", "alfalfa", "poppy", "millet", "sunflower",
        "трав", "очерет", "сіно", "соняшник", "пшениц", "жито", "овес", "ячмін", "конопл", "мак", "просо"
    };

    // Каміння та скелі
    private static readonly string[] RockKeywords =
    {
        "rock", "stone", "boulder", "cliff", "pebble", "crag",
        "камін", "камен", "скел", "валун", "брил"
    };

    // Будівлі, споруди, огорожі, інфраструктура та станції
    private static readonly string[] BuildingAndPropKeywords =
    {
        "house", "hata", "hut", "cabin", "church", "tower", "belltower", "well", "granary",
        "barn", "haybarn", "stall", "foodstall", "smithstall", "coop", "cowshed", "shed",
        "paddock", "fence", "wattle", "rail", "gate", "wall", "door", "roof", "chimney",
        "bed", "chest", "stove", "rack", "weaponrack", "lamp", "lamppost", "dryer",
        "barrel", "milkbarrel", "press", "cheesepress", "compost", "feeder", "hives",
        "mill", "loom", "tent", "campfire", "pier", "dock", "bridge", "building",
        "settlement", "plot", "anchor", "navmesh", "terrain", "smoke", "bees",
        "хата", "церкв", "криниц", "буд", "паркан", "тин", "сарай", "хлів", "млин", "вулик", "пасік", "міст"
    };

    // Точні назви службових/бар'єрних об'єктів (уникаємо колізій на кшталт "edge" у "hedge")
    private static readonly string[] ExactExcludedNames =
    {
        "edge"
    };

    // Дороги та стежки
    private static readonly string[] RoadKeywords =
    {
        "road", "street", "path", "track", "asphalt", "pavement", "sidewalk", "highway",
        "lane", "spline", "gravel", "cobble", "trail",
        "дорог", "вулиц", "шлях", "тротуар", "стеж", "бруків", "трас", "колія"
    };

    // Вода та гідрологія ("річк" перевіряється як початок слова, щоб не конфліктувати з "порічка")
    private static readonly string[] WaterKeywords =
    {
        "water", "river", "fishingwater", "stream", "creek", "pond", "lake", "canal", "flood", "supiy",
        "вод", "став", "озер", "струм", "русл", "заплав", "супій"
    };

    private static readonly string[] WaterWordPrefixKeywords =
    {
        "річк"
    };

    private enum ClassificationKind
    {
        Excluded,
        ConfirmedBush,
        Ambiguous
    }

    private sealed class BushCandidate
    {
        public Transform Root;
        public Terrain Terrain;
        public string HierarchyPath;
        public float CurrentY;
        public float TargetY;
        public float DeltaY;
        public bool NeedsMove;
        public bool HasNestedChildYOffset;
        public float MaxNestedChildYOffset;
        public float SignedWorstNestedChildY;
        public bool OutsideTerrainBounds;
    }

    private sealed class AmbiguousEntry
    {
        public Transform Transform;
        public string HierarchyPath;
        public string Reason;
    }

    private sealed class ScanResult
    {
        public readonly List<BushCandidate> ConfirmedBushes = new List<BushCandidate>();
        public readonly List<AmbiguousEntry> AmbiguousObjects = new List<AmbiguousEntry>();
        public int NeedsMoveCount;
        public int NestedOffsetWarningCount;
        public int FloatingNestedChildCount;
        public int SunkNestedChildCount;
    }

    [MenuItem(DryRunMenuPath)]
    public static void DryRunCheck()
    {
        if (!TryGetTerrains(out Terrain[] terrains, out Terrain defaultTerrain))
        {
            Debug.LogError($"{LogPrefix} Активний Terrain з TerrainData не знайдено на сцені.");
            return;
        }

        ScanResult result = ScanScene(terrains, defaultTerrain);
        LogDryRunReport(result, terrains, defaultTerrain);
    }

    [MenuItem(FixMenuPath)]
    public static void FixNow()
    {
#pragma warning disable CS0162
#if !USIVKA_D05B_DONE
        EditorUtility.DisplayDialog("Заблоковано (D05D-1)",
            "FixBushesNow заблоковано до завершення D05B (потрібен define USIVKA_D05B_DONE). Деталі: D05D1_Safeguards_Report.md",
            "OK");
        return;
#endif
        if (Application.isPlaying)
        {
            Debug.LogWarning($"{LogPrefix} Вийди з режиму Play перед запуском виправлення кущів.");
            return;
        }

        if (!TryGetTerrains(out Terrain[] terrains, out Terrain defaultTerrain))
        {
            Debug.LogError($"{LogPrefix} Активний Terrain з TerrainData не знайдено на сцені.");
            return;
        }

        ScanResult result = ScanScene(terrains, defaultTerrain);

        int movedCount = 0;
        HashSet<UnityEngine.SceneManagement.Scene> dirtyScenes = new HashSet<UnityEngine.SceneManagement.Scene>();

        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Fix All Floating Bushes");

        for (int i = 0; i < result.ConfirmedBushes.Count; i++)
        {
            BushCandidate bush = result.ConfirmedBushes[i];
            if (bush.Root == null || bush.Terrain == null || !bush.NeedsMove)
            {
                continue;
            }

            Vector3 worldPos = bush.Root.position;
            Undo.RecordObject(bush.Root, "Move Bush To Terrain");
            worldPos.y = bush.TargetY;
            bush.Root.position = worldPos;
            EditorUtility.SetDirty(bush.Root);

            if (bush.Root.gameObject.scene.IsValid())
            {
                dirtyScenes.Add(bush.Root.gameObject.scene);
            }

            movedCount++;
        }

        Undo.CollapseUndoOperations(undoGroup);

        foreach (UnityEngine.SceneManagement.Scene scene in dirtyScenes)
        {
            EditorSceneManager.MarkSceneDirty(scene);
        }

        Debug.Log(
            $"{LogPrefix} Перевірено однозначних кущів: {result.ConfirmedBushes.Count}, " +
            $"переміщено по Y: {movedCount}, " +
            $"неоднозначних об'єктів пропущено (не змінено): {result.AmbiguousObjects.Count}. " +
            $"Terrain за замовчуванням: {defaultTerrain.name}.");

        if (result.AmbiguousObjects.Count > 0)
        {
            Debug.LogWarning(
                $"{LogPrefix} {result.AmbiguousObjects.Count} неоднозначних об'єктів не змінювались. " +
                $"Запусти '{DryRunMenuPath}', щоб переглянути повний список.");
        }

        if (result.NestedOffsetWarningCount > 0)
        {
            Debug.LogWarning(
                $"{LogPrefix} Увага: у {result.NestedOffsetWarningCount} кущів виявлено ненульовий localPosition.y " +
                "на дочірніх об'єктах (Mesh/Visual/BushFlowers). Скрипт навмисно перемістив лише кореневий GameObject куща. " +
                $"Щоб обнулити збитий localPosition.y на дочірніх частинах кущів, запусти '{RepairNestedMenuPath}'.");
        }
#pragma warning restore CS0162
    }

    [MenuItem(RepairNestedMenuPath)]
    public static void RepairNestedChildOffsets()
    {
#pragma warning disable CS0162
#if !USIVKA_D05B_DONE
        EditorUtility.DisplayDialog("Заблоковано (D05D-1)",
            "FixBushesNow заблоковано до завершення D05B (потрібен define USIVKA_D05B_DONE). Деталі: D05D1_Safeguards_Report.md",
            "OK");
        return;
#endif
        if (Application.isPlaying)
        {
            Debug.LogWarning($"{LogPrefix} Вийди з режиму Play перед відновленням дочірніх об'єктів кущів.");
            return;
        }

        if (!TryGetTerrains(out Terrain[] terrains, out Terrain defaultTerrain))
        {
            Debug.LogError($"{LogPrefix} Активний Terrain з TerrainData не знайдено на сцені.");
            return;
        }

        ScanResult result = ScanScene(terrains, defaultTerrain);

        int repairedBushes = 0;
        int repairedChildren = 0;
        HashSet<UnityEngine.SceneManagement.Scene> dirtyScenes = new HashSet<UnityEngine.SceneManagement.Scene>();

        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Repair Nested Bush Child Y Offsets");

        for (int i = 0; i < result.ConfirmedBushes.Count; i++)
        {
            BushCandidate bush = result.ConfirmedBushes[i];
            if (bush.Root == null)
            {
                continue;
            }

            Transform[] descendants = bush.Root.GetComponentsInChildren<Transform>(true);
            bool bushRepaired = false;

            for (int c = 0; c < descendants.Length; c++)
            {
                Transform child = descendants[c];
                if (child == null || child == bush.Root)
                {
                    continue;
                }

                if (!MatchesExactAny(child.name.ToLowerInvariant(), KnownNestedBushChildNames))
                {
                    continue;
                }

                Vector3 localPos = child.localPosition;
                if (Mathf.Abs(localPos.y) <= HeightTolerance)
                {
                    continue;
                }

                Undo.RecordObject(child, "Reset Nested Bush Child Local Y");
                localPos.y = 0f;
                child.localPosition = localPos;
                EditorUtility.SetDirty(child);

                if (child.gameObject.scene.IsValid())
                {
                    dirtyScenes.Add(child.gameObject.scene);
                }

                repairedChildren++;
                bushRepaired = true;
            }

            if (bushRepaired)
            {
                repairedBushes++;
            }
        }

        Undo.CollapseUndoOperations(undoGroup);

        foreach (UnityEngine.SceneManagement.Scene scene in dirtyScenes)
        {
            EditorSceneManager.MarkSceneDirty(scene);
        }

        Debug.Log(
            $"{LogPrefix} Відновлено localPosition.y = 0 для {repairedChildren} вкладених об'єктів " +
            $"у {repairedBushes} із {result.ConfirmedBushes.Count} однозначних кущів " +
            $"(неоднозначних пропущено: {result.AmbiguousObjects.Count}).");
#pragma warning restore CS0162
    }

    private static bool TryGetTerrains(out Terrain[] validTerrains, out Terrain defaultTerrain)
    {
        Terrain[] allTerrains = Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include);
        List<Terrain> list = new List<Terrain>();

        for (int i = 0; i < allTerrains.Length; i++)
        {
            Terrain t = allTerrains[i];
            if (t != null && t.terrainData != null && IsSceneObject(t.transform))
            {
                list.Add(t);
            }
        }

        defaultTerrain = Terrain.activeTerrain;
        if (defaultTerrain == null || defaultTerrain.terrainData == null)
        {
            defaultTerrain = Object.FindAnyObjectByType<Terrain>();
        }

        if (defaultTerrain != null && defaultTerrain.terrainData != null && !list.Contains(defaultTerrain))
        {
            list.Add(defaultTerrain);
        }

        if ((defaultTerrain == null || defaultTerrain.terrainData == null) && list.Count > 0)
        {
            defaultTerrain = list[0];
        }

        validTerrains = list.ToArray();
        return defaultTerrain != null && defaultTerrain.terrainData != null;
    }

    private static Terrain FindTerrainForPosition(
        Vector3 worldPos,
        Terrain[] terrains,
        Terrain fallbackTerrain,
        out bool outsideAllBounds)
    {
        Terrain bestMatch = null;
        float bestDistSq = float.MaxValue;

        for (int i = 0; i < terrains.Length; i++)
        {
            Terrain t = terrains[i];
            if (t == null || t.terrainData == null)
            {
                continue;
            }

            Vector3 origin = t.transform.position;
            Vector3 size = t.terrainData.size;

            bool insideX = worldPos.x >= origin.x && worldPos.x <= origin.x + size.x;
            bool insideZ = worldPos.z >= origin.z && worldPos.z <= origin.z + size.z;

            if (insideX && insideZ)
            {
                float cx = origin.x + size.x * 0.5f;
                float cz = origin.z + size.z * 0.5f;
                float dx = worldPos.x - cx;
                float dz = worldPos.z - cz;
                float distSq = dx * dx + dz * dz;

                if (bestMatch == null || distSq < bestDistSq)
                {
                    bestMatch = t;
                    bestDistSq = distSq;
                }
            }
        }

        if (bestMatch != null)
        {
            outsideAllBounds = false;
            return bestMatch;
        }

        outsideAllBounds = true;
        return fallbackTerrain;
    }

    private static ScanResult ScanScene(Terrain[] terrains, Terrain defaultTerrain)
    {
        ScanResult result = new ScanResult();

        Transform[] rawTransforms = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include);
        List<Transform> sceneTransforms = new List<Transform>(rawTransforms.Length);

        for (int i = 0; i < rawTransforms.Length; i++)
        {
            Transform tr = rawTransforms[i];
            if (IsSceneObject(tr))
            {
                sceneTransforms.Add(tr);
            }
        }

        // Сортуємо за глибиною ієрархії (від коренів до дітей), щоб завжди обробляти кореневий GameObject першим
        sceneTransforms.Sort(CompareByDepthThenPath);

        HashSet<Transform> claimedSubtrees = new HashSet<Transform>();
        HashSet<Transform> terrainTransforms = new HashSet<Transform>();
        for (int i = 0; i < terrains.Length; i++)
        {
            if (terrains[i] != null)
            {
                terrainTransforms.Add(terrains[i].transform);
            }
        }

        for (int i = 0; i < sceneTransforms.Count; i++)
        {
            Transform tr = sceneTransforms[i];
            if (tr == null || HasClaimedAncestor(tr, claimedSubtrees))
            {
                continue;
            }

            if (terrainTransforms.Contains(tr))
            {
                claimedSubtrees.Add(tr);
                continue;
            }

            // Кореневі піддерева, які точно не є кущами (Player/Hands, People, Wild, Game тощо)
            if (tr.parent == null && IsExcludedRootSubtree(tr.name))
            {
                claimedSubtrees.Add(tr);
                continue;
            }

            // Контейнерні групи (Forest, Village, Farm, Ground або порожня група Bushes/Кущі) — пропускаємо контейнер, але перевіряємо дітей
            if (IsPassThroughContainer(tr))
            {
                continue;
            }

            ClassificationKind kind = ClassifyObject(tr, out string reason);

            if (kind == ClassificationKind.Excluded)
            {
                // Якщо це явно виключений корінь іншої категорії (дерево, будівля, трава, культура, вода, NPC тощо),
                // блокуємо все його піддерево, щоб не підхопити вкладені частини.
                if (ShouldClaimExcludedSubtree(tr))
                {
                    claimedSubtrees.Add(tr);
                }

                continue;
            }

            if (kind == ClassificationKind.Ambiguous)
            {
                claimedSubtrees.Add(tr);
                result.AmbiguousObjects.Add(new AmbiguousEntry
                {
                    Transform = tr,
                    HierarchyPath = GetHierarchyPath(tr),
                    Reason = reason
                });
                continue;
            }

            // Однозначно класифікований кореневий GameObject куща
            claimedSubtrees.Add(tr);

            Vector3 worldPos = tr.position;
            Terrain targetTerrain = FindTerrainForPosition(worldPos, terrains, defaultTerrain, out bool outsideBounds);
            float terrainHeight = targetTerrain.SampleHeight(worldPos) + targetTerrain.transform.position.y;
            float targetY = terrainHeight + SinkOffset;
            float deltaY = targetY - worldPos.y;
            bool needsMove = Mathf.Abs(deltaY) > HeightTolerance;

            float maxNestedOffset = GetMaxNestedChildYOffset(tr, out float signedWorstNestedY);
            bool hasNestedOffset = maxNestedOffset > NestedOffsetWarningThreshold;

            BushCandidate candidate = new BushCandidate
            {
                Root = tr,
                Terrain = targetTerrain,
                HierarchyPath = GetHierarchyPath(tr),
                CurrentY = worldPos.y,
                TargetY = targetY,
                DeltaY = deltaY,
                NeedsMove = needsMove,
                HasNestedChildYOffset = hasNestedOffset,
                MaxNestedChildYOffset = maxNestedOffset,
                SignedWorstNestedChildY = signedWorstNestedY,
                OutsideTerrainBounds = outsideBounds
            };

            result.ConfirmedBushes.Add(candidate);
            if (needsMove)
            {
                result.NeedsMoveCount++;
            }

            if (hasNestedOffset)
            {
                result.NestedOffsetWarningCount++;
                if (signedWorstNestedY > 0f)
                {
                    result.FloatingNestedChildCount++;
                }
                else
                {
                    result.SunkNestedChildCount++;
                }
            }
        }

        return result;
    }

    private static ClassificationKind ClassifyObject(Transform tr, out string reason)
    {
        reason = string.Empty;
        string lowerName = tr.name.ToLowerInvariant();

        // 1. Компоненти, які точно належать не кущам
        if (HasNonBushSystemOrActorComponent(tr))
        {
            return ClassificationKind.Excluded;
        }

        // 2. Перевірка StationView (найточніше джерело для інтерактивних об'єктів сцени Sloboda/Usivka3D)
        StationView station = tr.GetComponent<StationView>();
        if (station != null)
        {
            if (station.kind == StationKind.FruitBush)
            {
                if (!HasMeshInHierarchy(tr))
                {
                    reason = "StationKind.FruitBush без MeshFilter/Renderer у гілці";
                    return ClassificationKind.Ambiguous;
                }

                return ClassificationKind.ConfirmedBush;
            }

            if (station.kind == StationKind.Timber ||
                station.kind == StationKind.FruitTree ||
                station.kind == StationKind.Grass ||
                station.kind == StationKind.Crop)
            {
                return ClassificationKind.Excluded;
            }

            if (station.kind == StationKind.Forage)
            {
                bool isBushForage = IsBushForageStation(tr, station);
                if (isBushForage)
                {
                    if (!HasMeshInHierarchy(tr))
                    {
                        reason = "StationKind.Forage (кущовий) без MeshFilter/Renderer у гілці";
                        return ClassificationKind.Ambiguous;
                    }

                    return ClassificationKind.ConfirmedBush;
                }

                reason = $"StationKind.Forage (item='{station.item}') без кущової сітки (не кущ — гриби/трави/дикороси)";
                return ClassificationKind.Ambiguous;
            }

            // Інші StationKind (будівлі, ремесло, риболовля, двері тощо)
            return ClassificationKind.Excluded;
        }

        // 3. Перевірка ключових слів на самому об'єкті та у дочірніх мешах
        bool matchesTree = ContainsAnyKeyword(lowerName, TreeNameKeywords) ||
                           ContainsAnyKeyword(lowerName, ExtraTreeKeywords) ||
                           HasDescendantMatchingKeywords(tr, TreeNameKeywords) ||
                           HasDescendantMatchingKeywords(tr, ExtraTreeKeywords);

        bool matchesGrassOrCrop = ContainsAnyKeyword(lowerName, GrassAndCropKeywords);
        bool matchesRock = ContainsAnyKeyword(lowerName, RockKeywords);
        bool matchesBuilding = ContainsAnyKeyword(lowerName, BuildingAndPropKeywords) ||
                               MatchesExactAny(lowerName, ExactExcludedNames);
        bool matchesRoad = ContainsAnyKeyword(lowerName, RoadKeywords);
        bool matchesWater = ContainsAnyKeyword(lowerName, WaterKeywords) ||
                            ContainsAnyWordPrefix(lowerName, WaterWordPrefixKeywords);

        bool matchesAnyExcluded = matchesTree || matchesGrassOrCrop || matchesRock ||
                                  matchesBuilding || matchesRoad || matchesWater;

        bool matchesStrongBush = ContainsAnyKeyword(lowerName, StrongBushKeywords);
        bool hasDirectBushChildMesh = HasNestedBushNamedMesh(tr);
        bool matchesAmbiguousVeg = ContainsAnyKeyword(lowerName, AmbiguousVegetationKeywords);

        // Конфлікт категорій: одночасно схоже на кущ і на виключену категорію
        if ((matchesStrongBush || hasDirectBushChildMesh) && matchesAnyExcluded)
        {
            reason = BuildConflictReason(matchesTree, matchesGrassOrCrop, matchesRock, matchesBuilding, matchesRoad, matchesWater);
            return ClassificationKind.Ambiguous;
        }

        // Якщо об'єкт належить до виключеної категорії (і не має кущових ознак)
        if (matchesAnyExcluded)
        {
            return ClassificationKind.Excluded;
        }

        // Однозначний кущ за назвою або вкладеною кущовою сіткою
        if (matchesStrongBush || hasDirectBushChildMesh)
        {
            if (!HasMeshInHierarchy(tr))
            {
                reason = "Назва відповідає кущу, але в ієрархії відсутній MeshFilter/Renderer";
                return ClassificationKind.Ambiguous;
            }

            return ClassificationKind.ConfirmedBush;
        }

        // Неоднозначна рослинність (наприклад, об'єкти з 'forage', 'berry', 'plant', 'flower', 'herb' тощо)
        if (matchesAmbiguousVeg && HasMeshInHierarchy(tr))
        {
            reason = "Слабка/неоднозначна рослинна назва без підтвердження, що це кущ";
            return ClassificationKind.Ambiguous;
        }

        return ClassificationKind.Excluded;
    }

    private static bool IsBushForageStation(Transform tr, StationView station)
    {
        if (HasNestedBushNamedMesh(tr))
        {
            return true;
        }

        string lowerName = tr.name.ToLowerInvariant();
        if (ContainsAnyKeyword(lowerName, StrongBushKeywords))
        {
            return true;
        }

        if (!string.IsNullOrEmpty(station.item))
        {
            string lowerItem = station.item.ToLowerInvariant();
            if (ContainsAnyKeyword(lowerItem, StrongBushKeywords))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsPassThroughContainer(Transform tr)
    {
        if (tr.GetComponent<StationView>() != null ||
            tr.GetComponent<Renderer>() != null ||
            tr.GetComponent<MeshFilter>() != null ||
            tr.GetComponent<Collider>() != null)
        {
            return false;
        }

        string lowerName = tr.name.ToLowerInvariant();

        // Кореневі групи сцени (Forest, Village, Farm, Ground тощо)
        if (tr.parent == null && MatchesExactAny(lowerName, SceneGroupContainers))
        {
            return true;
        }

        // Спеціальні групи-контейнери кущів (Bushes, Shrubs, Кущі тощо), якщо мають дітей
        if (tr.childCount > 0 && ContainsAnyKeyword(lowerName, BushContainerKeywords))
        {
            return true;
        }

        // Порожній груповий контейнер без компонентів, який містить >= 2 окремих кущових нащадків
        if (tr.childCount >= 2 && CountDirectBushLikeChildren(tr) >= 2)
        {
            return true;
        }

        return false;
    }

    private static int CountDirectBushLikeChildren(Transform parent)
    {
        int count = 0;
        for (int i = 0; i < parent.childCount; i++)
        {
            Transform child = parent.GetChild(i);
            if (child == null)
            {
                continue;
            }

            StationView st = child.GetComponent<StationView>();
            if (st != null && (st.kind == StationKind.FruitBush || st.kind == StationKind.Forage))
            {
                count++;
                continue;
            }

            string lower = child.name.ToLowerInvariant();
            if (ContainsAnyKeyword(lower, StrongBushKeywords) && HasMeshInHierarchy(child))
            {
                count++;
            }
        }

        return count;
    }

    private static bool ShouldClaimExcludedSubtree(Transform tr)
    {
        if (HasNonBushSystemOrActorComponent(tr))
        {
            return true;
        }

        StationView station = tr.GetComponent<StationView>();
        if (station != null && station.kind != StationKind.FruitBush && station.kind != StationKind.Forage)
        {
            return true;
        }

        string lowerName = tr.name.ToLowerInvariant();
        if (ContainsAnyKeyword(lowerName, TreeNameKeywords) ||
            ContainsAnyKeyword(lowerName, ExtraTreeKeywords) ||
            ContainsAnyKeyword(lowerName, GrassAndCropKeywords) ||
            ContainsAnyKeyword(lowerName, RockKeywords) ||
            ContainsAnyKeyword(lowerName, BuildingAndPropKeywords) ||
            MatchesExactAny(lowerName, ExactExcludedNames) ||
            ContainsAnyKeyword(lowerName, RoadKeywords) ||
            ContainsAnyKeyword(lowerName, WaterKeywords) ||
            ContainsAnyWordPrefix(lowerName, WaterWordPrefixKeywords))
        {
            return true;
        }

        return false;
    }

    private static bool HasNonBushSystemOrActorComponent(Transform tr)
    {
        return tr.GetComponent<Terrain>() != null ||
               tr.GetComponent<Camera>() != null ||
               tr.GetComponent<Light>() != null ||
               tr.GetComponent<NavMeshSurface>() != null ||
               tr.GetComponent<NavMeshAgent>() != null ||
               tr.GetComponent<AudioListener>() != null ||
               tr.GetComponent<ParticleSystem>() != null ||
               tr.GetComponent<Animator>() != null ||
               tr.GetComponent<SkinnedMeshRenderer>() != null ||
               tr.GetComponent<PlayerController>() != null ||
               tr.GetComponent<VillagerView>() != null ||
               tr.GetComponent<BeastView>() != null ||
               tr.GetComponent<CowView>() != null ||
               tr.GetComponent<BirdView>() != null ||
               tr.GetComponent<SkyBird>() != null ||
               tr.GetComponent<GameRoot>() != null ||
               tr.GetComponent<SwingDoor>() != null ||
               tr.GetComponent<DropView>() != null;
    }

    private static bool HasMeshInHierarchy(Transform root)
    {
        MeshFilter[] filters = root.GetComponentsInChildren<MeshFilter>(true);
        for (int i = 0; i < filters.Length; i++)
        {
            if (filters[i] != null && filters[i].sharedMesh != null)
            {
                return true;
            }
        }

        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] != null && !(renderers[i] is ParticleSystemRenderer))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasNestedBushNamedMesh(Transform root)
    {
        Transform[] children = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < children.Length; i++)
        {
            Transform child = children[i];
            if (child == null || child == root)
            {
                continue;
            }

            string lower = child.name.ToLowerInvariant();
            if (ContainsAnyKeyword(lower, StrongBushKeywords) && HasMeshInHierarchy(child))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasDescendantMatchingKeywords(Transform root, string[] keywords)
    {
        Transform[] children = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < children.Length; i++)
        {
            Transform child = children[i];
            if (child == null || child == root)
            {
                continue;
            }

            if (ContainsAnyKeyword(child.name.ToLowerInvariant(), keywords))
            {
                return true;
            }
        }

        return false;
    }

    private static float GetMaxNestedChildYOffset(Transform root, out float signedWorstY)
    {
        float maxOffset = 0f;
        signedWorstY = 0f;
        Transform[] children = root.GetComponentsInChildren<Transform>(true);

        for (int i = 0; i < children.Length; i++)
        {
            Transform child = children[i];
            if (child == null || child == root)
            {
                continue;
            }

            float localY = child.localPosition.y;
            float absY = Mathf.Abs(localY);
            if (absY > maxOffset)
            {
                maxOffset = absY;
                signedWorstY = localY;
            }
        }

        return maxOffset;
    }

    private static void LogDryRunReport(ScanResult result, Terrain[] terrains, Terrain defaultTerrain)
    {
        StringBuilder sb = new StringBuilder();
        sb.AppendLine($"=== {LogPrefix} DRY RUN: ПЕРЕВІРКА КУЩІВ (БЕЗ ЗМІН СЦЕНИ) ===");

        if (Application.isPlaying)
        {
            sb.AppendLine("Примітка: запущено в Play Mode (сцена не змінюється).");
        }

        sb.AppendLine($"Знайдено Terrain: {terrains.Length} (основний: {defaultTerrain.name})");
        sb.AppendLine($"Знайдено однозначних кущів (кореневих GameObject): {result.ConfirmedBushes.Count}");
        sb.AppendLine($"Потребують переміщення по Y (|ΔY| > {HeightTolerance:F2} м, sink={SinkOffset:F2} м): {result.NeedsMoveCount}");
        sb.AppendLine($"Неоднозначних об'єктів (будуть пропущені під час виправлення): {result.AmbiguousObjects.Count}");

        if (result.NeedsMoveCount > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"--- Приклади кущів, що потребують переміщення по Y (до {MaxDetailedMoveLogEntries} шт.) ---");

            int logged = 0;
            for (int i = 0; i < result.ConfirmedBushes.Count; i++)
            {
                BushCandidate b = result.ConfirmedBushes[i];
                if (!b.NeedsMove)
                {
                    continue;
                }

                if (logged < MaxDetailedMoveLogEntries)
                {
                    string boundsNote = b.OutsideTerrainBounds ? " [поза межами Terrain, fallback]" : string.Empty;
                    string childNote = b.HasNestedChildYOffset ? $" [увага: дочірній localY до {b.MaxNestedChildYOffset:F2}м]" : string.Empty;
                    sb.AppendLine(
                        $"  • {b.HierarchyPath} | Y: {b.CurrentY:F3} -> {b.TargetY:F3} (ΔY={b.DeltaY:+0.000;-0.000} м) | Terrain: {b.Terrain.name}{boundsNote}{childNote}");
                }

                logged++;
            }

            if (logged > MaxDetailedMoveLogEntries)
            {
                sb.AppendLine($"  ... та ще {logged - MaxDetailedMoveLogEntries} кущів.");
            }
        }

        if (result.AmbiguousObjects.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("--- Список неоднозначних об'єктів (не чіпатимуться автоматично) ---");
            for (int i = 0; i < result.AmbiguousObjects.Count; i++)
            {
                AmbiguousEntry entry = result.AmbiguousObjects[i];
                sb.AppendLine($"  ? {entry.HierarchyPath} — {entry.Reason}");
            }
        }

        if (result.NestedOffsetWarningCount > 0)
        {
            sb.AppendLine();
            sb.AppendLine(
                $"! ПОПЕРЕДЖЕННЯ: у {result.NestedOffsetWarningCount} однозначних кущів дочірні об'єкти (mesh/Visual/BushFlowers/Fruit) " +
                $"мають |localPosition.y| > {NestedOffsetWarningThreshold:F2} м " +
                $"(висять вище кореня: {result.FloatingNestedChildCount}, заглиблені нижче кореня: {result.SunkNestedChildCount}).");
            sb.AppendLine(
                $"  Для відновлення збитого localPosition.y = 0 запусти '{RepairNestedMenuPath}'.");
        }

        sb.AppendLine("============================================================");
        Debug.Log(sb.ToString());
    }

    private static string BuildConflictReason(
        bool tree,
        bool grassOrCrop,
        bool rock,
        bool building,
        bool road,
        bool water)
    {
        List<string> conflicts = new List<string>();
        if (tree) conflicts.Add("дерево");
        if (grassOrCrop) conflicts.Add("трава/культура");
        if (rock) conflicts.Add("камінь");
        if (building) conflicts.Add("будівля/проп");
        if (road) conflicts.Add("дорога");
        if (water) conflicts.Add("вода");
        return "Конфлікт класифікації: ознаки куща + виключена категорія (" + string.Join(", ", conflicts) + ")";
    }

    private static bool IsExcludedRootSubtree(string rootName)
    {
        return MatchesExactAny(rootName.ToLowerInvariant(), ExcludedRootSubtrees);
    }

    private static bool IsSceneObject(Transform tr)
    {
        if (tr == null)
        {
            return false;
        }

        if (EditorUtility.IsPersistent(tr))
        {
            return false;
        }

        GameObject go = tr.gameObject;
        if (!go.scene.IsValid() || !go.scene.isLoaded)
        {
            return false;
        }

        if ((go.hideFlags & (HideFlags.HideAndDontSave | HideFlags.DontSaveInEditor)) != 0)
        {
            return false;
        }

        return true;
    }

    private static bool HasClaimedAncestor(Transform tr, HashSet<Transform> claimed)
    {
        Transform current = tr.parent;
        while (current != null)
        {
            if (claimed.Contains(current))
            {
                return true;
            }

            current = current.parent;
        }

        return false;
    }

    private static int CompareByDepthThenPath(Transform a, Transform b)
    {
        int depthCmp = GetDepth(a).CompareTo(GetDepth(b));
        if (depthCmp != 0)
        {
            return depthCmp;
        }

        return string.CompareOrdinal(GetHierarchyPath(a), GetHierarchyPath(b));
    }

    private static int GetDepth(Transform tr)
    {
        int depth = 0;
        Transform current = tr.parent;
        while (current != null)
        {
            depth++;
            current = current.parent;
        }

        return depth;
    }

    private static string GetHierarchyPath(Transform tr)
    {
        if (tr == null)
        {
            return string.Empty;
        }

        Stack<string> parts = new Stack<string>();
        Transform current = tr;
        while (current != null)
        {
            parts.Push(current.name);
            current = current.parent;
        }

        return string.Join("/", parts);
    }

    private static bool ContainsAnyKeyword(string lowerText, string[] keywords)
    {
        if (string.IsNullOrEmpty(lowerText))
        {
            return false;
        }

        for (int i = 0; i < keywords.Length; i++)
        {
            if (lowerText.Contains(keywords[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsAnyWordPrefix(string lowerText, string[] prefixes)
    {
        if (string.IsNullOrEmpty(lowerText))
        {
            return false;
        }

        for (int i = 0; i < prefixes.Length; i++)
        {
            string prefix = prefixes[i];
            int startIndex = 0;
            while (startIndex < lowerText.Length)
            {
                int found = lowerText.IndexOf(prefix, startIndex, StringComparison.Ordinal);
                if (found < 0)
                {
                    break;
                }

                if (found == 0 || !char.IsLetter(lowerText[found - 1]))
                {
                    return true;
                }

                startIndex = found + 1;
            }
        }

        return false;
    }

    private static bool MatchesExactAny(string lowerText, string[] values)
    {
        if (string.IsNullOrEmpty(lowerText))
        {
            return false;
        }

        for (int i = 0; i < values.Length; i++)
        {
            if (string.Equals(lowerText, values[i], StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
