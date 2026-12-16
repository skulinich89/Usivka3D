using UnityEditor;
using UnityEngine;

public static class FixTreesNow
{
    private static readonly string[] TreeNameKeywords =
    {
        "tree", "pine", "birch", "oak", "spruce", "acacia", "willow", "alder", "aspen", "maple",
        "дерев", "сосн", "дуб", "берез", "ялин", "акац", "верб", "вільх", "осик", "клен", "дрова"
    };

    private static readonly string[] ExcludedLegacyContainerNames =
    {
        "Forest_LegacyRim",
        "Legacy_River_Archive",
        "Legacy_River_SkyBirds"
    };

    [MenuItem("Usivka3D/Fix All Floating Trees Now")]
    public static void FixNow()
    {
#pragma warning disable CS0162
#if !USIVKA_D05B_DONE
        EditorUtility.DisplayDialog("Заблоковано (D05D-1)",
            "FixTreesNow заблоковано до завершення D05B (потрібен define USIVKA_D05B_DONE). Деталі: D05D1_Safeguards_Report.md",
            "OK");
        return;
#endif
        if (Application.isPlaying)
        {
            Debug.LogWarning("[FixTreesNow] Вийди з режиму Play перед запуском FixNow.");
            return;
        }

        Terrain terrain = Terrain.activeTerrain;
        if (terrain == null)
        {
            terrain = Object.FindAnyObjectByType<Terrain>();
        }

        if (terrain == null || terrain.terrainData == null)
        {
            Debug.LogError("[FixTreesNow] Активний Terrain не знайдено на сцені.");
            return;
        }

        Transform forestRoot = FindForestRoot();
        Transform[] allTransforms = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include);

        int movedCount = 0;
        int checkedCount = 0;
        int skippedLegacyCount = 0;
        int skippedInactiveCount = 0;

        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Fix All Floating Trees");

        foreach (Transform t in allTransforms)
        {
            if (t == null || t == terrain.transform || t == forestRoot)
            {
                continue;
            }

            if (IsExcludedLegacy(t))
            {
                skippedLegacyCount++;
                continue;
            }

            if (!t.gameObject.activeInHierarchy)
            {
                skippedInactiveCount++;
                continue;
            }

            if (!IsTreeCandidate(t, forestRoot))
            {
                continue;
            }

            // Якщо батько теж є деревом-кандидатом, рухаємо саме кореневий об'єкт дерева,
            // щоб не збити вкладену сітку (наприклад, дочірній mesh).
            if (t.parent != null && IsTreeCandidate(t.parent, forestRoot))
            {
                continue;
            }

            checkedCount++;

            Vector3 worldPos = t.position;
            float terrainHeight = terrain.SampleHeight(worldPos) + terrain.transform.position.y;

            // Невелике заглиблення (-0.05 м), щоб стовбур міцно сидів у ґрунті на схилах
            float targetY = terrainHeight - 0.05f;

            if (Mathf.Abs(worldPos.y - targetY) > 0.01f)
            {
                Undo.RecordObject(t, "Move Tree To Terrain");
                worldPos.y = targetY;
                t.position = worldPos;
                EditorUtility.SetDirty(t);
                movedCount++;
            }
        }

        Undo.CollapseUndoOperations(undoGroup);

        Debug.Log(
            $"[FixTreesNow] Перевірено {checkedCount} об'єктів дерев, переміщено {movedCount} на висоту Terrain ({terrain.name}). " +
            $"Пропущено: legacy={skippedLegacyCount}, неактивних={skippedInactiveCount}."
        );
#pragma warning restore CS0162
    }

    private static Transform FindForestRoot()
    {
        GameObject forestObj = GameObject.Find("Forest");
        if (forestObj != null)
        {
            return forestObj.transform;
        }

        Transform[] all = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include);
        foreach (Transform tr in all)
        {
            if (tr != null && tr.name == "Forest")
            {
                return tr;
            }
        }

        return null;
    }

    private static bool IsExcludedLegacy(Transform target)
    {
        Transform current = target;
        while (current != null)
        {
            for (int i = 0; i < ExcludedLegacyContainerNames.Length; i++)
            {
                if (string.Equals(current.name, ExcludedLegacyContainerNames[i], System.StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            current = current.parent;
        }

        return false;
    }

    private static bool IsTreeCandidate(Transform target, Transform forestRoot)
    {
        if (target == null || IsExcludedLegacy(target) || !target.gameObject.activeInHierarchy)
        {
            return false;
        }

        if (forestRoot != null && target.IsChildOf(forestRoot) && target != forestRoot)
        {
            return true;
        }

        string lowerName = target.name.ToLowerInvariant();
        for (int i = 0; i < TreeNameKeywords.Length; i++)
        {
            if (lowerName.Contains(TreeNameKeywords[i]))
            {
                return true;
            }
        }

        return false;
    }
}