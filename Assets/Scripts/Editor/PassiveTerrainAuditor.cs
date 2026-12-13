using UnityEngine;
using UnityEditor;
using System.Text;

public static class PassiveTerrainAuditor
{
    [MenuItem("Tools/Usivka3D/Run Passive Terrain Audit")]
    public static void RunAudit()
    {
        Terrain[] terrains = Terrain.activeTerrains;

        if (terrains == null || terrains.Length == 0)
        {
            Debug.LogWarning("[Audit] Жодного активного Terrain у поточній сцені не знайдено!");
            return;
        }

        StringBuilder sb = new StringBuilder();
        sb.AppendLine("=== ЗВІТ ПАСИВНОГО АУДИТУ TERRAIN (USIVKA3D) ===");
        sb.AppendLine($"Кількість Terrain у сцені: {terrains.Length}\n");

        Bounds overallBounds = new Bounds(terrains[0].transform.position, Vector3.zero);

        for (int i = 0; i < terrains.Length; i++)
        {
            Terrain t = terrains[i];
            TerrainData data = t.terrainData;
            Vector3 pos = t.transform.position;

            if (data == null)
            {
                sb.AppendLine($"[{i + 1}] Terrain: {t.name} -> ПОМИЛКА: TerrainData відсутня!");
                continue;
            }

            Vector3 size = data.size;
            Bounds terrainBounds = new Bounds(pos + size * 0.5f, size);

            if (i == 0)
                overallBounds = terrainBounds;
            else
                overallBounds.Encapsulate(terrainBounds);

            // Визначення фактичного мін/макс діапазону висот у масиві heightmap
            int hmRes = data.heightmapResolution;
            float[,] heights = data.GetHeights(0, 0, hmRes, hmRes);
            float minH = float.MaxValue;
            float maxH = float.MinValue;

            for (int y = 0; y < hmRes; y++)
            {
                for (int x = 0; x < hmRes; x++)
                {
                    float val = heights[y, x];
                    if (val < minH) minH = val;
                    if (val > maxH) maxH = val;
                }
            }

            float worldMinY = pos.y + (minH * size.y);
            float worldMaxY = pos.y + (maxH * size.y);

            sb.AppendLine($"--- [Terrain #{i + 1}: \"{t.name}\"] ---");
            sb.AppendLine($"  Position (Світові координати X, Y, Z): ({pos.x:F2}, {pos.y:F2}, {pos.z:F2})");
            sb.AppendLine($"  Size (Розміри X, Y, Z): ({size.x:F2}, {size.y:F2}, {size.z:F2})");
            sb.AppendLine($"  Світові межі X: [{pos.x:F2} ... {pos.x + size.x:F2}]");
            sb.AppendLine($"  Світові межі Z: [{pos.z:F2} ... {pos.z + size.z:F2}]");
            sb.AppendLine($"  Фактичний діапазон висот (Y): [{worldMinY:F2} ... {worldMaxY:F2}] м (нормалізований: [{minH:F4} ... {maxH:F4}])");
            sb.AppendLine($"  Heightmap Resolution: {data.heightmapResolution}");
            sb.AppendLine($"  Heightmap Scale: ({data.heightmapScale.x:F4}, {data.heightmapScale.y:F4}, {data.heightmapScale.z:F4})");
            sb.AppendLine($"  Alphamap (Splatmap) Resolution: {data.alphamapResolution}");
            sb.AppendLine($"  Base Map Resolution: {data.baseMapResolution}");
            sb.AppendLine($"  Detail Resolution: {data.detailResolution} (Patch: {data.detailResolutionPerPatch})");
            sb.AppendLine($"  Terrain Layers (текстури): {data.terrainLayers.Length}");
            sb.AppendLine($"  Draw Trees / Detail Objects: {t.drawTreesAndFoliage}");
            sb.AppendLine();
        }

        sb.AppendLine("=== ЗАГАЛЬНІ ГЕОМЕТРИЧНІ МЕЖІ (BOUNDS ВСІХ TERRAIN) ===");
        sb.AppendLine($"  Min World: ({overallBounds.min.x:F2}, {overallBounds.min.y:F2}, {overallBounds.min.z:F2})");
        sb.AppendLine($"  Max World: ({overallBounds.max.x:F2}, {overallBounds.max.y:F2}, {overallBounds.max.z:F2})");
        sb.AppendLine($"  Загальний розмір (X, Z): {overallBounds.size.x:F2} × {overallBounds.size.z:F2} м");
        sb.AppendLine("==================================================");

        string result = sb.ToString();
        GUIUtility.systemCopyBuffer = result;
        Debug.Log(result);
        Debug.Log("<color=green>[Audit] Дані успішно зібрано та скопійовано в буфер обміну!</color>");
    }
}