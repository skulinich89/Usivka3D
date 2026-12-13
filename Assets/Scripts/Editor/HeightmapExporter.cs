using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Usivka3D.EditorTools
{
    public static class HeightmapExporter
    {
        private const string TerrainDataAssetPath = "Assets/Generated/Terrain.asset";
        private const string TargetSceneAssetPath = "Assets/Scenes/Sloboda.unity";
        private const string ExportDirectoryPath = @"E:\Usivka3D\Exports\Heightmap";

        private const int ExpectedResolution = 1025;
        private const float ExpectedSizeX = 720f;
        private const float ExpectedSizeY = 60f;
        private const float ExpectedSizeZ = 720f;
        private const float ExpectedStepMeters = 0.703125f;

        private const float RotationToleranceDegrees = 0.01f;
        private const float ScaleTolerance = 0.001f;

        private const string ReferencePositionText = "(-250, -6, -480)";
        private const string ReferenceSizeText = "(720, 60, 720)";

        [MenuItem("Usivka3D/Audit/Export Heightmap")]
        public static void ExportHeightmapMenu()
        {
            ExecuteExport();
        }

        private static void ExecuteExport()
        {
            TerrainData terrainData = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainDataAssetPath);
            if (terrainData == null)
            {
                Debug.LogError($"[HeightmapExporter] Не вдалося завантажити TerrainData за шляхом: {TerrainDataAssetPath}");
                return;
            }

            int resolution = terrainData.heightmapResolution;
            Vector3 terrainSize = terrainData.size;

            if (resolution != ExpectedResolution)
            {
                Debug.LogError(
                    $"[HeightmapExporter] Невідповідність heightmapResolution: фактично {resolution}, очікувалося {ExpectedResolution}. Експорт зупинено.");
                return;
            }

            bool sizeMatchesExpected =
                Mathf.Approximately(terrainSize.x, ExpectedSizeX) &&
                Mathf.Approximately(terrainSize.y, ExpectedSizeY) &&
                Mathf.Approximately(terrainSize.z, ExpectedSizeZ);

            if (!sizeMatchesExpected)
            {
                Debug.LogError(
                    $"[HeightmapExporter] Невідповідність TerrainData.size: фактично ({terrainSize.x}, {terrainSize.y}, {terrainSize.z}), " +
                    $"очікувалося ({ExpectedSizeX}, {ExpectedSizeY}, {ExpectedSizeZ}). Експорт зупинено.");
                return;
            }

            // Пасивний пошук відкритої сцени Sloboda без її автоматичного завантаження.
            bool sceneWasLoaded = TryFindLoadedSceneTerrain(
                TargetSceneAssetPath,
                terrainData,
                out string loadedSceneName,
                out bool foundTerrainInScene,
                out bool terrainDataMatched,
                out string terrainName,
                out Vector3 terrainWorldPos,
                out Quaternion terrainWorldRotation,
                out Vector3 terrainWorldEulerAngles,
                out Vector3 terrainWorldScale);

            var transformWarnings = new List<string>();
            if (sceneWasLoaded && foundTerrainInScene && terrainDataMatched)
            {
                float rotationAngleDiff = Quaternion.Angle(terrainWorldRotation, Quaternion.identity);
                if (rotationAngleDiff > RotationToleranceDegrees)
                {
                    transformWarnings.Add(
                        $"Rotation відхиляється від Quaternion.identity на {rotationAngleDiff:F4} deg " +
                        $"(EulerAngles=({terrainWorldEulerAngles.x:F4}, {terrainWorldEulerAngles.y:F4}, {terrainWorldEulerAngles.z:F4})).");
                }

                bool scaleMatchesOne =
                    Mathf.Abs(terrainWorldScale.x - 1f) <= ScaleTolerance &&
                    Mathf.Abs(terrainWorldScale.y - 1f) <= ScaleTolerance &&
                    Mathf.Abs(terrainWorldScale.z - 1f) <= ScaleTolerance;

                if (!scaleMatchesOne)
                {
                    transformWarnings.Add(
                        $"LossyScale відхиляється від Vector3.one " +
                        $"(LossyScale=({terrainWorldScale.x:F4}, {terrainWorldScale.y:F4}, {terrainWorldScale.z:F4})).");
                }

                for (int w = 0; w < transformWarnings.Count; w++)
                {
                    Debug.LogWarning($"[HeightmapExporter] Попередження Transform: {transformWarnings[w]}");
                }
            }

            float[,] sourceHeights = terrainData.GetHeights(0, 0, resolution, resolution);
            if (sourceHeights == null)
            {
                Debug.LogError("[HeightmapExporter] GetHeights повернув null.");
                return;
            }

            int rowsZ = sourceHeights.GetLength(0);
            int colsX = sourceHeights.GetLength(1);

            if (rowsZ != ExpectedResolution || colsX != ExpectedResolution)
            {
                Debug.LogError(
                    $"[HeightmapExporter] Невідповідність розмірів масиву GetHeights: rowsZ={rowsZ}, colsX={colsX}, " +
                    $"очікувалося {ExpectedResolution}x{ExpectedResolution}. Експорт зупинено до створення файлів.");
                return;
            }

            long totalCount = (long)rowsZ * colsX;

            double sum = 0.0;
            float minVal = float.PositiveInfinity;
            float maxVal = float.NegativeInfinity;
            long invalidCount = 0;

            for (int zIdx = 0; zIdx < rowsZ; zIdx++)
            {
                for (int xIdx = 0; xIdx < colsX; xIdx++)
                {
                    float h = sourceHeights[zIdx, xIdx];
                    if (float.IsNaN(h) || float.IsInfinity(h))
                    {
                        invalidCount++;
                        continue;
                    }

                    if (h < minVal) minVal = h;
                    if (h > maxVal) maxVal = h;
                    sum += h;
                }
            }

            if (invalidCount > 0)
            {
                Debug.LogError(
                    $"[HeightmapExporter] Виявлено некоректні значення (NaN/Infinity): {invalidCount}. Експорт зупинено.");
                return;
            }

            double meanVal = totalCount > 0 ? sum / totalCount : 0.0;
            byte[] sourceCanonicalBytes = BuildLittleEndianFloat32Bytes(sourceHeights, rowsZ, colsX);
            string sourceSha256 = ComputeSha256Hex(sourceCanonicalBytes);

            string csvPath = Path.Combine(ExportDirectoryPath, "heightmap_1025x1025_norm.csv");
            string rawPath = Path.Combine(ExportDirectoryPath, "heightmap_1025x1025_zx_float32_le.raw");
            string reportPath = Path.Combine(ExportDirectoryPath, "heightmap_export_report.txt");

            // Захист від перезапису наявних експортних файлів.
            var existingFiles = new List<string>();
            if (File.Exists(csvPath)) existingFiles.Add(csvPath);
            if (File.Exists(rawPath)) existingFiles.Add(rawPath);
            if (File.Exists(reportPath)) existingFiles.Add(reportPath);

            if (existingFiles.Count > 0)
            {
                Debug.LogError(
                    "[HeightmapExporter] Експорт зупинено для запобігання перезапису наявних файлів:\n" +
                    string.Join("\n", existingFiles));
                return;
            }

            // Папка створюється лише під час явного запуску експорту.
            Directory.CreateDirectory(ExportDirectoryPath);

            WriteCsv(csvPath, sourceHeights, rowsZ, colsX);
            WriteRawLittleEndianFloat32(rawPath, sourceCanonicalBytes);

            bool csvReadOk = TryReadAndVerifyCsv(
                csvPath, rowsZ, colsX, sourceSha256,
                out long csvReadCount, out string csvReadSha256, out string csvVerifyMessage);

            bool rawReadOk = TryReadAndVerifyRaw(
                rawPath, rowsZ, colsX, sourceSha256,
                out long rawReadCount, out string rawReadSha256, out string rawVerifyMessage);

            string reportText = BuildReport(
                resolution,
                terrainSize,
                rowsZ,
                colsX,
                totalCount,
                minVal,
                maxVal,
                meanVal,
                sourceSha256,
                sceneWasLoaded,
                loadedSceneName,
                foundTerrainInScene,
                terrainDataMatched,
                terrainName,
                terrainWorldPos,
                terrainWorldEulerAngles,
                terrainWorldScale,
                transformWarnings,
                csvPath,
                rawPath,
                reportPath,
                csvReadOk,
                csvReadCount,
                csvReadSha256,
                csvVerifyMessage,
                rawReadOk,
                rawReadCount,
                rawReadSha256,
                rawVerifyMessage);

            File.WriteAllText(reportPath, reportText, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            Debug.Log(
                $"[HeightmapExporter] Експорт завершено. CSV_OK={csvReadOk}, RAW_OK={rawReadOk}, SHA256={sourceSha256}. Звіт: {reportPath}");
        }

        private static bool TryFindLoadedSceneTerrain(
            string targetScenePath,
            TerrainData expectedTerrainData,
            out string loadedSceneName,
            out bool foundTerrainInScene,
            out bool terrainDataMatched,
            out string terrainName,
            out Vector3 terrainWorldPos,
            out Quaternion terrainWorldRotation,
            out Vector3 terrainWorldEulerAngles,
            out Vector3 terrainWorldScale)
        {
            loadedSceneName = string.Empty;
            foundTerrainInScene = false;
            terrainDataMatched = false;
            terrainName = string.Empty;
            terrainWorldPos = Vector3.zero;
            terrainWorldRotation = Quaternion.identity;
            terrainWorldEulerAngles = Vector3.zero;
            terrainWorldScale = Vector3.one;

            int count = SceneManager.sceneCount;
            for (int i = 0; i < count; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded)
                    continue;

                if (string.Equals(scene.path, targetScenePath, StringComparison.OrdinalIgnoreCase))
                {
                    loadedSceneName = scene.name;
                    GameObject[] roots = scene.GetRootGameObjects();
                    for (int r = 0; r < roots.Length; r++)
                    {
                        if (roots[r] == null)
                            continue;

                        Terrain[] terrains = roots[r].GetComponentsInChildren<Terrain>(true);
                        if (terrains == null)
                            continue;

                        for (int tIdx = 0; tIdx < terrains.Length; tIdx++)
                        {
                            Terrain t = terrains[tIdx];
                            if (t == null || t.terrainData != expectedTerrainData)
                                continue;

                            foundTerrainInScene = true;
                            terrainDataMatched = true;
                            terrainName = t.name;
                            terrainWorldPos = t.transform.position;
                            terrainWorldRotation = t.transform.rotation;
                            terrainWorldEulerAngles = t.transform.rotation.eulerAngles;
                            terrainWorldScale = t.transform.lossyScale;
                            return true;
                        }
                    }

                    return true;
                }
            }

            return false;
        }

        private static void WriteCsv(string path, float[,] heights, int rowsZ, int colsX)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            using (var writer = new StreamWriter(path, append: false, encoding: new UTF8Encoding(false)))
            {
                writer.NewLine = "\n";
                for (int zIdx = 0; zIdx < rowsZ; zIdx++)
                {
                    for (int xIdx = 0; xIdx < colsX; xIdx++)
                    {
                        if (xIdx > 0)
                            writer.Write(',');

                        // Round-trip формат "G9" для IEEE 754 float (Single)
                        writer.Write(heights[zIdx, xIdx].ToString("G9", inv));
                    }

                    writer.Write('\n');
                }
            }
        }

        private static void WriteRawLittleEndianFloat32(string path, byte[] littleEndianBytes)
        {
            File.WriteAllBytes(path, littleEndianBytes);
        }

        private static bool TryReadAndVerifyCsv(
            string path,
            int expectedRowsZ,
            int expectedColsX,
            string expectedSha256,
            out long readCount,
            out string actualSha256,
            out string message)
        {
            readCount = 0;
            actualSha256 = string.Empty;

            if (!File.Exists(path))
            {
                message = "CSV файл не знайдено після запису.";
                return false;
            }

            CultureInfo inv = CultureInfo.InvariantCulture;
            float[,] parsed = new float[expectedRowsZ, expectedColsX];
            int rowIndex = 0;

            using (var reader = new StreamReader(path, new UTF8Encoding(false)))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.Length == 0)
                        continue;

                    if (rowIndex >= expectedRowsZ)
                    {
                        message = $"Кількість рядків у CSV перевищує очікувану ({expectedRowsZ}).";
                        return false;
                    }

                    string[] tokens = line.Split(',');
                    if (tokens.Length != expectedColsX)
                    {
                        message = $"Рядок {rowIndex} має {tokens.Length} значень замість {expectedColsX}.";
                        return false;
                    }

                    for (int colIndex = 0; colIndex < expectedColsX; colIndex++)
                    {
                        if (!float.TryParse(tokens[colIndex], NumberStyles.Float, inv, out float val) ||
                            float.IsNaN(val) || float.IsInfinity(val))
                        {
                            message = $"Помилка парсингу числа у рядку {rowIndex}, стовпці {colIndex}.";
                            return false;
                        }

                        parsed[rowIndex, colIndex] = val;
                        readCount++;
                    }

                    rowIndex++;
                }
            }

            if (rowIndex != expectedRowsZ)
            {
                message = $"Зчитано {rowIndex} рядків CSV замість {expectedRowsZ}.";
                return false;
            }

            long expectedTotal = (long)expectedRowsZ * expectedColsX;
            if (readCount != expectedTotal)
            {
                message = $"Зчитано {readCount} значень CSV замість {expectedTotal}.";
                return false;
            }

            byte[] parsedBytes = BuildLittleEndianFloat32Bytes(parsed, expectedRowsZ, expectedColsX);
            actualSha256 = ComputeSha256Hex(parsedBytes);

            bool shaMatch = string.Equals(expectedSha256, actualSha256, StringComparison.OrdinalIgnoreCase);
            message = shaMatch
                ? $"OK: рядків={rowIndex}, стовпців={expectedColsX}, значень={readCount}, SHA-256 збігається."
                : $"MISMATCH: SHA-256 CSV ({actualSha256}) не збігається з вихідним ({expectedSha256}).";

            return shaMatch;
        }

        private static bool TryReadAndVerifyRaw(
            string path,
            int expectedRowsZ,
            int expectedColsX,
            string expectedSha256,
            out long readCount,
            out string actualSha256,
            out string message)
        {
            readCount = 0;
            actualSha256 = string.Empty;

            if (!File.Exists(path))
            {
                message = "RAW файл не знайдено після запису.";
                return false;
            }

            byte[] rawBytes = File.ReadAllBytes(path);
            long expectedTotal = (long)expectedRowsZ * expectedColsX;
            long expectedByteLength = expectedTotal * sizeof(float);

            if (rawBytes.LongLength != expectedByteLength)
            {
                message = $"Розмір RAW {rawBytes.LongLength} байт не відповідає очікуваному {expectedByteLength} байт.";
                return false;
            }

            float[,] parsed = new float[expectedRowsZ, expectedColsX];
            int offset = 0;

            for (int zIdx = 0; zIdx < expectedRowsZ; zIdx++)
            {
                for (int xIdx = 0; xIdx < expectedColsX; xIdx++)
                {
                    float val = ReadFloat32LittleEndian(rawBytes, offset);
                    offset += sizeof(float);

                    if (float.IsNaN(val) || float.IsInfinity(val))
                    {
                        message = $"Некоректне значення float32 у RAW на позиції [{zIdx}, {xIdx}].";
                        return false;
                    }

                    parsed[zIdx, xIdx] = val;
                    readCount++;
                }
            }

            if (readCount != expectedTotal)
            {
                message = $"Зчитано {readCount} значень RAW замість {expectedTotal}.";
                return false;
            }

            byte[] reEncodedLe = BuildLittleEndianFloat32Bytes(parsed, expectedRowsZ, expectedColsX);
            actualSha256 = ComputeSha256Hex(reEncodedLe);

            bool shaMatch = string.Equals(expectedSha256, actualSha256, StringComparison.OrdinalIgnoreCase);
            message = shaMatch
                ? $"OK: байтів={rawBytes.LongLength}, значень={readCount}, SHA-256 збігається."
                : $"MISMATCH: SHA-256 RAW ({actualSha256}) не збігається з вихідним ({expectedSha256}).";

            return shaMatch;
        }

        private static byte[] BuildLittleEndianFloat32Bytes(float[,] heights, int rowsZ, int colsX)
        {
            int totalFloats = rowsZ * colsX;
            byte[] buffer = new byte[totalFloats * sizeof(float)];
            int pos = 0;

            for (int zIdx = 0; zIdx < rowsZ; zIdx++)
            {
                for (int xIdx = 0; xIdx < colsX; xIdx++)
                {
                    WriteFloat32LittleEndian(buffer, pos, heights[zIdx, xIdx]);
                    pos += sizeof(float);
                }
            }

            return buffer;
        }

        private static void WriteFloat32LittleEndian(byte[] dst, int offset, float value)
        {
            byte[] fBytes = BitConverter.GetBytes(value);
            if (!BitConverter.IsLittleEndian)
            {
                Array.Reverse(fBytes);
            }

            dst[offset + 0] = fBytes[0];
            dst[offset + 1] = fBytes[1];
            dst[offset + 2] = fBytes[2];
            dst[offset + 3] = fBytes[3];
        }

        private static float ReadFloat32LittleEndian(byte[] src, int offset)
        {
            byte[] fBytes = new byte[4]
            {
                src[offset + 0],
                src[offset + 1],
                src[offset + 2],
                src[offset + 3]
            };

            if (!BitConverter.IsLittleEndian)
            {
                Array.Reverse(fBytes);
            }

            return BitConverter.ToSingle(fBytes, 0);
        }

        private static string ComputeSha256Hex(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(data);
                var sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }

                return sb.ToString();
            }
        }

        private static string BuildReport(
            int resolution,
            Vector3 terrainSize,
            int rowsZ,
            int colsX,
            long totalCount,
            float minVal,
            float maxVal,
            double meanVal,
            string sourceSha256,
            bool sceneWasLoaded,
            string loadedSceneName,
            bool foundTerrainInScene,
            bool terrainDataMatched,
            string terrainName,
            Vector3 terrainWorldPos,
            Vector3 terrainWorldEulerAngles,
            Vector3 terrainWorldScale,
            List<string> transformWarnings,
            string csvPath,
            string rawPath,
            string reportPath,
            bool csvReadOk,
            long csvReadCount,
            string csvReadSha256,
            string csvVerifyMessage,
            bool rawReadOk,
            long rawReadCount,
            string rawReadSha256,
            string rawVerifyMessage)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();

            sb.AppendLine("=== USIVKA3D READ-ONLY HEIGHTMAP EXPORT REPORT ===");
            sb.AppendLine($"TimestampUTC: {DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", inv)}");
            sb.AppendLine($"UnityVersion: {Application.unityVersion}");
            sb.AppendLine($"TerrainDataPath: {TerrainDataAssetPath}");
            sb.AppendLine($"TargetScenePath: {TargetSceneAssetPath}");
            sb.AppendLine();

            sb.AppendLine("--- TERRAIN PARAMETERS ---");
            sb.AppendLine($"HeightmapResolution: {resolution}x{resolution} (rowsZ={rowsZ}, colsX={colsX})");
            sb.AppendLine($"TerrainData.size: ({terrainSize.x.ToString("G9", inv)}, {terrainSize.y.ToString("G9", inv)}, {terrainSize.z.ToString("G9", inv)})");
            sb.AppendLine($"ExpectedStepMeters: {ExpectedStepMeters.ToString("G9", inv)}");
            sb.AppendLine("StoredValuesType: Normalized Heightmap [0..1] via TerrainData.GetHeights(0, 0, 1025, 1025)");

            if (sceneWasLoaded && foundTerrainInScene && terrainDataMatched)
            {
                sb.AppendLine($"SceneStatus: Loaded (\"{loadedSceneName}\"), MatchingTerrainFound=True (\"{terrainName}\")");
                sb.AppendLine($"TerrainDataAssetMatch: True (Terrain.terrainData == {TerrainDataAssetPath})");
                sb.AppendLine($"ObservedTerrainPosition: ({terrainWorldPos.x.ToString("G9", inv)}, {terrainWorldPos.y.ToString("G9", inv)}, {terrainWorldPos.z.ToString("G9", inv)})");
                sb.AppendLine($"ObservedTerrainRotation: ({terrainWorldEulerAngles.x.ToString("G9", inv)}, {terrainWorldEulerAngles.y.ToString("G9", inv)}, {terrainWorldEulerAngles.z.ToString("G9", inv)})");
                sb.AppendLine($"ObservedTerrainEulerAngles: ({terrainWorldEulerAngles.x.ToString("G9", inv)}, {terrainWorldEulerAngles.y.ToString("G9", inv)}, {terrainWorldEulerAngles.z.ToString("G9", inv)})");
                sb.AppendLine($"ObservedTerrainLossyScale: ({terrainWorldScale.x.ToString("G9", inv)}, {terrainWorldScale.y.ToString("G9", inv)}, {terrainWorldScale.z.ToString("G9", inv)})");

                if (transformWarnings == null || transformWarnings.Count == 0)
                {
                    sb.AppendLine("TransformWarnings: None (Rotation ≈ Quaternion.identity, LossyScale ≈ Vector3.one)");
                }
                else
                {
                    sb.AppendLine($"TransformWarnings ({transformWarnings.Count}):");
                    for (int i = 0; i < transformWarnings.Count; i++)
                    {
                        sb.AppendLine($"  - {transformWarnings[i]}");
                    }
                }
            }
            else if (sceneWasLoaded)
            {
                sb.AppendLine($"SceneStatus: Loaded (\"{loadedSceneName}\"), MatchingTerrainFound=False");
                sb.AppendLine($"TerrainDataAssetMatch: False (у сцені не знайдено Terrain, прив'язаного до {TerrainDataAssetPath})");
                sb.AppendLine("TransformCheck: Відповідний Terrain у завантаженій сцені не знайдено; актуальний Transform цього Terrain під час експорту не зчитано.");
                sb.AppendLine($"ReferenceOnlyPositionFromPriorAudit: {ReferencePositionText}");
                sb.AppendLine($"ReferenceOnlySizeFromPriorAudit: {ReferenceSizeText}");
            }
            else
            {
                sb.AppendLine("SceneStatus: Not loaded during export (scene was not opened/loaded automatically).");
                sb.AppendLine($"TerrainDataAssetMatch: Unchecked (сцена {TargetSceneAssetPath} не завантажена)");
                sb.AppendLine("TransformCheck: Transform не був перевірений під час експорту, оскільки сцена не була відкрита.");
                sb.AppendLine($"ReferenceOnlyPositionFromPriorAudit: {ReferencePositionText}");
                sb.AppendLine($"ReferenceOnlySizeFromPriorAudit: {ReferenceSizeText}");
            }

            sb.AppendLine();
            sb.AppendLine("--- HEIGHTMAP STATISTICS (NORMALIZED) ---");
            sb.AppendLine($"TotalValues: {totalCount.ToString(inv)}");
            sb.AppendLine($"Min: {minVal.ToString("G9", inv)}");
            sb.AppendLine($"Max: {maxVal.ToString("G9", inv)}");
            sb.AppendLine($"Mean: {meanVal.ToString("G9", inv)}");
            sb.AppendLine($"SourceSHA256_Float32_LE_ZX: {sourceSha256}");
            sb.AppendLine();

            sb.AppendLine("--- EXPORTED FILES & FORMAT SPECIFICATION ---");
            sb.AppendLine($"ExportDirectory: {ExportDirectoryPath}");
            sb.AppendLine($"CSVFile: {csvPath}");
            sb.AppendLine("  Format: UTF-8 (no BOM), LF, comma-separated, CultureInfo.InvariantCulture, format \"G9\" (round-trip float32), 1025 rows (zIdx=0..1024) x 1025 cols (xIdx=0..1024), normalized values.");
            sb.AppendLine($"RAWFile: {rawPath}");
            sb.AppendLine("  Format: Binary IEEE 754 float32 (4 bytes/value), Little-endian enforced, row-major order outer zIdx=0..1024 (Z), inner xIdx=0..1024 (X), normalized values.");
            sb.AppendLine($"ReportFile: {reportPath}");
            sb.AppendLine();

            sb.AppendLine("--- RE-READ & INTEGRITY VERIFICATION ---");
            sb.AppendLine($"CSV_Verified: {csvReadOk} | ReadCount={csvReadCount.ToString(inv)} | SHA256={csvReadSha256} | {csvVerifyMessage}");
            sb.AppendLine($"RAW_Verified: {rawReadOk} | ReadCount={rawReadCount.ToString(inv)} | SHA256={rawReadSha256} | {rawVerifyMessage}");

            return sb.ToString();
        }
    }
}