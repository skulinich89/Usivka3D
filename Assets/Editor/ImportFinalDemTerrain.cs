using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Детермінований Editor-імпортер фінального DEM RAW (4097x4097, uint16 Little-Endian)
/// у новий окремий актив Assets/Generated/Terrain_Final_4097.asset.
///
/// Гарантії безпеки (D03A):
/// - Не перезаписує Assets/Generated/Terrain.asset та інші наявні активи.
/// - Не змінює сцену Assets/Scenes/Usivka3D.unity.
/// - Не створює жодних GameObject (включно з preview Terrain).
/// - Не змінює посилання GameRoot.terrain або Supiy_Relief_Modifier.targetTerrain.
/// - Не запускає SupiyTerrainReliefModifier або WorldBuilder.
/// - Не змінює координати жодних об'єктів сцени.
/// </summary>
public static class ImportFinalDemTerrain
{
    private const string LogPrefix = "[ImportFinalDemTerrain]";

    private const string DryRunMenuPath = "Usivka3D/Terrain D03/Dry Run: Verify Final DEM RAW & Source Terrain";
    private const string ImportMenuPath = "Usivka3D/Terrain D03/Import Final DEM 4097x4097 to New TerrainData Asset";

    private const string RawFilePath = @"E:\Usivka3D\DEM_Source\D02_Final_4097\Usivka3D_Final_4097x4097_uint16_LE.raw";
    private const string ExpectedRawSha256 = "41AAA0F114ABECDAA44AA8ECA3CB341D4F9D94535D7271A1034C94312AFEE037";

    private const string SourceTerrainAssetPath = "Assets/Generated/Terrain.asset";
    private const string TargetTerrainAssetPath = "Assets/Generated/Terrain_Final_4097.asset";

    private const int HeightmapResolution = 4097;
    private const long ExpectedRawByteLength = 33570818L; // 4097 * 4097 * 2
    private const int TargetAlphamapResolution = 2048;

    private const int ExpectedTerrainLayerCount = 4;
    private const int ExpectedDetailPrototypeCount = 5;

    private struct CanonicalTerrainLayerSpec
    {
        public int Index;
        public string ExpectedName;
        public string Guid;
        public string ExpectedAssetPath;

        public CanonicalTerrainLayerSpec(int index, string expectedName, string guid, string expectedAssetPath)
        {
            Index = index;
            ExpectedName = expectedName;
            Guid = guid;
            ExpectedAssetPath = expectedAssetPath;
        }
    }

    // Канонічні TerrainLayer за перевіреними GUID (без fallback-пошуку через FindAssets)
    private static readonly CanonicalTerrainLayerSpec[] CanonicalTerrainLayerSpecs =
    {
        new CanonicalTerrainLayerSpec(0, "Grass", "5d2ec430ed6f1f548899027fe52d3fa2", "Assets/Generated/Grass.terrainlayer"),
        new CanonicalTerrainLayerSpec(1, "Path",  "4b6a79d5bc9202046b86470b57a06e0d", "Assets/Generated/Path.terrainlayer"),
        new CanonicalTerrainLayerSpec(2, "Woods", "51ae322d0966c4e4a8dfbcc36e971035", "Assets/Generated/Woods.terrainlayer"),
        new CanonicalTerrainLayerSpec(3, "Sand",  "c395d0af8b4762c41ae4e02c67591268", "Assets/Generated/Sand.terrainlayer")
    };

    private const float TerrainSizeX = 8200f;
    private const float TerrainSizeY = 32f;
    private const float TerrainSizeZ = 8200f;

    private const float TerrainPosX = -4100f;
    private const float TerrainPosY = -12f;
    private const float TerrainPosZ = -4100f;

    private const float AlphamapWeightTolerance = 1e-4f;

    // Очікувані контрольні значення з Usivka3D_Final_4097x4097_metadata.json (D02)
    private const ushort ExpectedSwU16 = 29629;
    private const ushort ExpectedSeU16 = 35969;
    private const ushort ExpectedNwU16 = 31291;
    private const ushort ExpectedNeU16 = 31854;

    private const double ExpectedSwUnityY = 2.467505912870985;
    private const double ExpectedSeUnityY = 5.563256275272757;
    private const double ExpectedNwUnityY = 3.2790417334248882;
    private const double ExpectedNeUnityY = 3.55394827191577;

    private const double ChurchWorldX = 800.0;
    private const double ChurchWorldZ = -350.0;
    private const double ExpectedChurchUnityY = 2.9594528574061716;

    private const double RawVerifyTolerance = 0.0005;
    private const double UnityReadbackTolerance = 0.002;

    private struct RawVerificationResult
    {
        public bool IsValid;
        public string ErrorMessage;
        public string ActualSha256;
        public long ByteLength;
        public ushort SwU16;
        public ushort SeU16;
        public ushort NwU16;
        public ushort NeU16;
        public double SwUnityY;
        public double SeUnityY;
        public double NwUnityY;
        public double NeUnityY;
        public double ChurchBilinearUnityY;
        public double MinUnityY;
        public double MaxUnityY;
        public int ZeroClippedPixels;
        public int MaxClippedPixels;
        public float[,] Heights;
    }

    private struct SourceTerrainInspection
    {
        public bool IsValid;
        public string ErrorMessage;
        public TerrainData SourceData;
        public int HeightmapResolution;
        public Vector3 Size;
        public int DetailPrototypeCount;
        public int DetailResolution;
        public int DetailResolutionPerPatch;
        public int BaseMapResolution;
        public long NonZeroDetailCellsTotal;
    }

    private struct CanonicalTerrainLayersResult
    {
        public bool IsValid;
        public string ErrorMessage;
        public TerrainLayer[] Layers;
        public string[] ResolvedPaths;
        public string[] LayerNames;
    }

    [MenuItem(DryRunMenuPath, false, 100)]
    public static void DryRunVerify()
    {
        if (Application.isPlaying)
        {
            Debug.LogWarning($"{LogPrefix} Вийдіть із режиму Play перед запуском перевірки.");
            return;
        }

        bool targetExists = TargetAssetAlreadyExists(out string targetDiskPath);
        CanonicalTerrainLayersResult canonicalLayers = ResolveCanonicalTerrainLayers();
        SourceTerrainInspection source = InspectSourceTerrainData();
        RawVerificationResult raw = ReadAndVerifyRaw(loadFullMatrix: false);

        var sb = new StringBuilder();
        sb.AppendLine($"=== {LogPrefix} DRY RUN: ПЕРЕВІРКА БЕЗ СТВОРЕННЯ АКТИВІВ І БЕЗ ЗМІН СЦЕНИ ===");
        sb.AppendLine($"Цільовий актив: {TargetTerrainAssetPath} | Вже існує: {(targetExists ? "ТАК (імпорт буде заблоковано без перезапису)" : "НІ (готово до створення)")}");
        sb.AppendLine($"Повний шлях цільового активу: {targetDiskPath}");
        sb.AppendLine();

        sb.AppendLine("--- 1. Перевірка вхідного RAW ---");
        sb.AppendLine($"Шлях RAW: {RawFilePath}");
        sb.AppendLine($"BitConverter.IsLittleEndian: {BitConverter.IsLittleEndian}");
        if (!raw.IsValid)
        {
            sb.AppendLine($"СТАТУС RAW: ПОМИЛКА — {raw.ErrorMessage}");
        }
        else
        {
            sb.AppendLine($"СТАТУС RAW: OK | Розмір: {raw.ByteLength:N0} байт | SHA-256: {raw.ActualSha256}");
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "Кути (row_z=0 Південь, col_x=0 Захід, без Flip): SW={0} ({1:+0.0000;-0.0000}), SE={2} ({3:+0.0000;-0.0000}), NW={4} ({5:+0.0000;-0.0000}), NE={6} ({7:+0.0000;-0.0000})",
                raw.SwU16, raw.SwUnityY, raw.SeU16, raw.SeUnityY, raw.NwU16, raw.NwUnityY, raw.NeU16, raw.NeUnityY));
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "Церква Усівки (X={0:F1}, Z={1:F1}): UnityY={2:+0.0000;-0.0000} (очікувано {3:+0.0000;-0.0000}, Δ={4:+0.000000;-0.000000})",
                ChurchWorldX, ChurchWorldZ, raw.ChurchBilinearUnityY, ExpectedChurchUnityY, raw.ChurchBilinearUnityY - ExpectedChurchUnityY));
            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "Діапазон матриці 4097x4097: minY={0:+0.0000;-0.0000}, maxY={1:+0.0000;-0.0000}, clipped(u16==0)={2}, clipped(u16==65535)={3}",
                raw.MinUnityY, raw.MaxUnityY, raw.ZeroClippedPixels, raw.MaxClippedPixels));
        }

        sb.AppendLine();
        sb.AppendLine("--- 2. Перевірка канонічних TerrainLayer за GUID (AssetDatabase) ---");
        if (!canonicalLayers.IsValid)
        {
            sb.AppendLine($"СТАТУС TERRAIN LAYERS: ПОМИЛКА — {canonicalLayers.ErrorMessage}");
        }
        else
        {
            sb.AppendLine($"СТАТУС TERRAIN LAYERS: OK | Кількість: {canonicalLayers.Layers.Length} (очікувано {ExpectedTerrainLayerCount})");
            for (int i = 0; i < canonicalLayers.Layers.Length; i++)
            {
                sb.AppendLine($"  [{i}] {canonicalLayers.LayerNames[i]} | GUID={CanonicalTerrainLayerSpecs[i].Guid} | Path={canonicalLayers.ResolvedPaths[i]}");
            }
            sb.AppendLine($"Alphamap нового активу: буде створено чистий {TargetAlphamapResolution}x{TargetAlphamapResolution}x{ExpectedTerrainLayerCount} " +
                          $"(шар [0] '{canonicalLayers.LayerNames[0]}' = 1.0, шари [1..3] = 0.0; старий alphamap НЕ копіюється).");
        }

        sb.AppendLine();
        sb.AppendLine("--- 3. Перевірка джерела Detail/Metadata (Assets/Generated/Terrain.asset, read-only) ---");
        if (!source.IsValid)
        {
            sb.AppendLine($"СТАТУС ДЖЕРЕЛА: ПОМИЛКА — {source.ErrorMessage}");
        }
        else
        {
            sb.AppendLine($"СТАТУС ДЖЕРЕЛА: OK | HeightmapRes={source.HeightmapResolution}, Size={source.Size}");
            sb.AppendLine($"DetailPrototypes={source.DetailPrototypeCount} (очікувано {ExpectedDetailPrototypeCount}), " +
                          $"DetailRes={source.DetailResolution} (perPatch={source.DetailResolutionPerPatch}), " +
                          $"BaseMapRes={source.BaseMapResolution}");
            if (source.NonZeroDetailCellsTotal > 0)
            {
                sb.AppendLine($"[УВАГА] У старому Terrain.asset знайдено {source.NonZeroDetailCellsTotal:N0} ненульових клітинок detail-розподілу. " +
                              $"Імпортер переносить 5 detailPrototypes та detailResolution, але НЕ копіює старі карти розсіювання detail-трави через зміну світових меж.");
            }
        }

        sb.AppendLine("=========================================================================");

        if (!raw.IsValid || !canonicalLayers.IsValid || !source.IsValid)
        {
            Debug.LogError(sb.ToString());
        }
        else
        {
            Debug.Log(sb.ToString());
        }
    }

    [MenuItem(ImportMenuPath, false, 101)]
    public static void ImportToNewTerrainDataAsset()
    {
        if (Application.isPlaying)
        {
            Debug.LogError($"{LogPrefix} Перервано: вийдіть із режиму Play перед імпортом TerrainData.");
            return;
        }

        // 1. Захист від перезапису цільового активу (перевірка ДО читання RAW)
        if (TargetAssetAlreadyExists(out string targetDiskPath))
        {
            Debug.LogError(
                $"{LogPrefix} Перервано для безпеки: актив '{TargetTerrainAssetPath}' вже існує ({targetDiskPath}). " +
                $"Перезапис заборонено. Видаліть або перемістіть файл вручну, якщо потрібен повторний імпорт."
            );
            return;
        }

        // 2. Перевірка каталогу Assets/Generated
        string targetDirDisk = Path.GetDirectoryName(targetDiskPath);
        if (string.IsNullOrEmpty(targetDirDisk) || !Directory.Exists(targetDirDisk))
        {
            Debug.LogError($"{LogPrefix} Перервано: каталог призначення не існує: '{targetDirDisk}'.");
            return;
        }

        // 3. Незалежне завантаження 4 канонічних TerrainLayer за GUID
        CanonicalTerrainLayersResult canonicalLayers = ResolveCanonicalTerrainLayers();
        if (!canonicalLayers.IsValid)
        {
            Debug.LogError($"{LogPrefix} Перервано через помилку завантаження канонічних TerrainLayer: {canonicalLayers.ErrorMessage}");
            return;
        }

        // 4. Перевірка старого Terrain.asset (тільки читання: detailPrototypes, detailResolution, baseMapResolution)
        SourceTerrainInspection source = InspectSourceTerrainData();
        if (!source.IsValid)
        {
            Debug.LogError($"{LogPrefix} Перервано через помилку джерела '{SourceTerrainAssetPath}': {source.ErrorMessage}");
            return;
        }

        // 5. Перевірка та декодування RAW (розмір 33 570 818 байт, SHA-256, Little-Endian, 4 кути, церква)
        RawVerificationResult raw = ReadAndVerifyRaw(loadFullMatrix: true);
        if (!raw.IsValid)
        {
            Debug.LogError($"{LogPrefix} Перервано через помилку перевірки RAW: {raw.ErrorMessage}");
            return;
        }

        // 6. Створення нового TerrainData у пам'яті (старий Terrain.asset не змінюється!)
        TerrainData newTerrainData = null;
        bool assetCreated = false;

        try
        {
            newTerrainData = new TerrainData
            {
                name = "Terrain_Final_4097"
            };

            // КРИТИЧНО: heightmapResolution встановлюється ДО size
            newTerrainData.heightmapResolution = HeightmapResolution;
            newTerrainData.size = new Vector3(TerrainSizeX, TerrainSizeY, TerrainSizeZ);

            if (newTerrainData.heightmapResolution != HeightmapResolution ||
                !ApproximatelyEqual(newTerrainData.size, new Vector3(TerrainSizeX, TerrainSizeY, TerrainSizeZ)))
            {
                throw new InvalidOperationException(
                    $"Unity не застосувала очікувані параметри TerrainData: " +
                    $"heightmapResolution={newTerrainData.heightmapResolution} (очікувано {HeightmapResolution}), " +
                    $"size={newTerrainData.size} (очікувано ({TerrainSizeX}, {TerrainSizeY}, {TerrainSizeZ}))."
                );
            }

            // Запис висотної матриці heights[row_z, col_x] без жодного Flip
            newTerrainData.SetHeights(0, 0, raw.Heights);

            // Призначення 4 канонічних Terrain Layers у визначеному порядку (завантажених за GUID, без зміни цих активів)
            TerrainLayer[] copiedLayers = new TerrainLayer[ExpectedTerrainLayerCount];
            Array.Copy(canonicalLayers.Layers, copiedLayers, ExpectedTerrainLayerCount);
            newTerrainData.terrainLayers = copiedLayers;

            // Копіювання baseMapResolution із джерела без вигадування параметрів
            if (source.BaseMapResolution > 0)
            {
                newTerrainData.baseMapResolution = source.BaseMapResolution;
            }

            // Встановлення alphamapResolution = 2048 та чиста ініціалізація alphamap (2048x2048x4: шар 0 = 1.0, шари 1..3 = 0.0)
            newTerrainData.alphamapResolution = TargetAlphamapResolution;
            if (newTerrainData.alphamapResolution != TargetAlphamapResolution)
            {
                throw new InvalidOperationException(
                    $"Unity не застосувала alphamapResolution={TargetAlphamapResolution} (фактично {newTerrainData.alphamapResolution})."
                );
            }

            InitializeCleanGrassAlphamap(newTerrainData);

            // Перенесення 5 Detail Prototypes та налаштувань detail із джерела (без вигадування параметрів)
            if (source.DetailResolution > 0 && source.DetailResolutionPerPatch > 0)
            {
                newTerrainData.SetDetailResolution(source.DetailResolution, source.DetailResolutionPerPatch);
            }

            DetailPrototype[] srcDetails = source.SourceData.detailPrototypes;
            DetailPrototype[] copiedDetails = new DetailPrototype[ExpectedDetailPrototypeCount];
            Array.Copy(srcDetails, copiedDetails, ExpectedDetailPrototypeCount);
            newTerrainData.detailPrototypes = copiedDetails;

            newTerrainData.wavingGrassStrength = source.SourceData.wavingGrassStrength;
            newTerrainData.wavingGrassAmount = source.SourceData.wavingGrassAmount;
            newTerrainData.wavingGrassSpeed = source.SourceData.wavingGrassSpeed;
            newTerrainData.wavingGrassTint = source.SourceData.wavingGrassTint;

            if (source.NonZeroDetailCellsTotal > 0)
            {
                Debug.LogWarning(
                    $"{LogPrefix} У джерелі '{SourceTerrainAssetPath}' виявлено {source.NonZeroDetailCellsTotal:N0} ненульових клітинок detail-розсіювання. " +
                    $"Перенесено 5 detailPrototypes та detailResolution ({source.DetailResolution}/{source.DetailResolutionPerPatch}), " +
                    $"але самі карти щільності detail-трави НЕ переносилися, оскільки їхня прив'язка відповідає старим межам Terrain і потребуватиме нового розсіву/перенесення."
                );
            }

            // Повторна фінальна перевірка перед записом активу (гарантія відсутності перезапису)
            if (TargetAssetAlreadyExists(out _))
            {
                throw new InvalidOperationException(
                    $"Актив '{TargetTerrainAssetPath}' з'явився під час підготовки імпорту. Запис скасовано без перезапису."
                );
            }

            AssetDatabase.CreateAsset(newTerrainData, TargetTerrainAssetPath);
            assetCreated = true;
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }
        catch (Exception ex)
        {
            if (newTerrainData != null && !assetCreated)
            {
                Object.DestroyImmediate(newTerrainData);
            }

            if (assetCreated)
            {
                Debug.LogError(
                    $"{LogPrefix} ПОМИЛКА ПІСЛЯ CreateAsset: актив '{TargetTerrainAssetPath}' ({targetDiskPath}) міг бути створений частково. " +
                    $"Статус: PARTIAL / FAILED. Актив НЕ видалявся автоматично; старий '{SourceTerrainAssetPath}' НЕ змінювався. " +
                    $"Прийміть окреме рішення щодо перевірки або видалення файлу. Деталі: {ex.Message}\n{ex.StackTrace}"
                );
            }
            else
            {
                Debug.LogError(
                    $"{LogPrefix} Помилка під час підготовки '{TargetTerrainAssetPath}' (актив НЕ створювався, старий '{SourceTerrainAssetPath}' НЕ змінювався): " +
                    $"{ex.Message}\n{ex.StackTrace}"
                );
            }
            return;
        }

        // 7. Пост-перевірка збереженого активу через повторне завантаження (БЕЗ створення GameObject у сцені!)
        VerifySavedTerrainDataAsset(raw, canonicalLayers, targetDiskPath);
    }

    private static bool TargetAssetAlreadyExists(out string targetDiskPath)
    {
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        targetDiskPath = Path.GetFullPath(Path.Combine(projectRoot, TargetTerrainAssetPath));

        bool existsOnDisk = File.Exists(targetDiskPath);
        bool existsInDatabase = AssetDatabase.LoadAssetAtPath<Object>(TargetTerrainAssetPath) != null;
        return existsOnDisk || existsInDatabase;
    }

    private static CanonicalTerrainLayersResult ResolveCanonicalTerrainLayers()
    {
        var result = new CanonicalTerrainLayersResult();

        if (CanonicalTerrainLayerSpecs.Length != ExpectedTerrainLayerCount)
        {
            result.IsValid = false;
            result.ErrorMessage =
                $"Некоректна кількість канонічних специфікацій TerrainLayer: {CanonicalTerrainLayerSpecs.Length} (очікувано {ExpectedTerrainLayerCount}).";
            return result;
        }

        TerrainLayer[] layers = new TerrainLayer[ExpectedTerrainLayerCount];
        string[] resolvedPaths = new string[ExpectedTerrainLayerCount];
        string[] layerNames = new string[ExpectedTerrainLayerCount];

        for (int i = 0; i < ExpectedTerrainLayerCount; i++)
        {
            CanonicalTerrainLayerSpec spec = CanonicalTerrainLayerSpecs[i];
            if (spec.Index != i)
            {
                result.IsValid = false;
                result.ErrorMessage =
                    $"Невідповідність індексу специфікації TerrainLayer: позиція {i}, spec.Index={spec.Index} ('{spec.ExpectedName}').";
                return result;
            }

            string assetPath = AssetDatabase.GUIDToAssetPath(spec.Guid);
            if (string.IsNullOrWhiteSpace(assetPath))
            {
                result.IsValid = false;
                result.ErrorMessage =
                    $"TerrainLayer[{i}] ('{spec.ExpectedName}', GUID={spec.Guid}): AssetDatabase.GUIDToAssetPath повернув порожній шлях.";
                return result;
            }

            string normalizedPath = assetPath.Replace('\\', '/');
            if (!string.Equals(normalizedPath, spec.ExpectedAssetPath, StringComparison.OrdinalIgnoreCase))
            {
                result.IsValid = false;
                result.ErrorMessage =
                    $"TerrainLayer[{i}] ('{spec.ExpectedName}', GUID={spec.Guid}): невідповідність шляху — фактично '{normalizedPath}', очікувалося '{spec.ExpectedAssetPath}'.";
                return result;
            }

            TerrainLayer layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(assetPath);
            if (layer == null)
            {
                result.IsValid = false;
                result.ErrorMessage =
                    $"TerrainLayer[{i}] ('{spec.ExpectedName}', GUID={spec.Guid}, path='{assetPath}'): не вдалося завантажити актив як TerrainLayer.";
                return result;
            }

            if (!string.Equals(layer.name, spec.ExpectedName, StringComparison.Ordinal))
            {
                result.IsValid = false;
                result.ErrorMessage =
                    $"TerrainLayer[{i}] (GUID={spec.Guid}, path='{assetPath}'): невідповідність назви — фактично '{layer.name}', очікувалося '{spec.ExpectedName}'.";
                return result;
            }

            layers[i] = layer;
            resolvedPaths[i] = normalizedPath;
            layerNames[i] = layer.name;
        }

        result.Layers = layers;
        result.ResolvedPaths = resolvedPaths;
        result.LayerNames = layerNames;
        result.IsValid = true;
        return result;
    }

    private static SourceTerrainInspection InspectSourceTerrainData()
    {
        var info = new SourceTerrainInspection();

        TerrainData src = AssetDatabase.LoadAssetAtPath<TerrainData>(SourceTerrainAssetPath);
        if (src == null)
        {
            info.IsValid = false;
            info.ErrorMessage = $"Не вдалося завантажити '{SourceTerrainAssetPath}'.";
            return info;
        }

        info.SourceData = src;
        info.HeightmapResolution = src.heightmapResolution;
        info.Size = src.size;
        info.BaseMapResolution = src.baseMapResolution;
        info.DetailResolution = src.detailResolution;
        info.DetailResolutionPerPatch = src.detailResolutionPerPatch;

        DetailPrototype[] details = src.detailPrototypes;
        info.DetailPrototypeCount = details != null ? details.Length : 0;
        if (info.DetailPrototypeCount != ExpectedDetailPrototypeCount)
        {
            info.IsValid = false;
            info.ErrorMessage =
                $"Очікувалося рівно {ExpectedDetailPrototypeCount} Detail Prototypes у '{SourceTerrainAssetPath}', знайдено {info.DetailPrototypeCount}.";
            return info;
        }

        // Read-only підрахунок ненульових клітинок detail-розсіювання у джерелі (щоб чесно повідомити про їх статус)
        long nonZeroDetails = 0;
        if (src.detailResolution > 0 && info.DetailPrototypeCount > 0)
        {
            int dW = src.detailWidth;
            int dH = src.detailHeight;
            if (dW > 0 && dH > 0)
            {
                for (int layer = 0; layer < info.DetailPrototypeCount; layer++)
                {
                    int[,] map = src.GetDetailLayer(0, 0, dW, dH, layer);
                    for (int y = 0; y < dH; y++)
                    {
                        for (int x = 0; x < dW; x++)
                        {
                            if (map[y, x] > 0)
                            {
                                nonZeroDetails++;
                            }
                        }
                    }
                }
            }
        }

        info.NonZeroDetailCellsTotal = nonZeroDetails;
        info.IsValid = true;
        return info;
    }

    private static RawVerificationResult ReadAndVerifyRaw(bool loadFullMatrix)
    {
        var result = new RawVerificationResult();

        if (!BitConverter.IsLittleEndian)
        {
            result.IsValid = false;
            result.ErrorMessage = "Поточна платформа не є Little-Endian (BitConverter.IsLittleEndian == false).";
            return result;
        }

        if (!File.Exists(RawFilePath))
        {
            result.IsValid = false;
            result.ErrorMessage = $"Вхідний файл RAW не знайдено: '{RawFilePath}'.";
            return result;
        }

        FileInfo fileInfo = new FileInfo(RawFilePath);
        result.ByteLength = fileInfo.Length;
        if (fileInfo.Length != ExpectedRawByteLength)
        {
            result.IsValid = false;
            result.ErrorMessage =
                $"Невірна довжина RAW: фактично {fileInfo.Length} байт, очікувалося рівно {ExpectedRawByteLength} байт (4097x4097x2).";
            return result;
        }

        byte[] rawBytes = File.ReadAllBytes(RawFilePath);
        if (rawBytes.Length != ExpectedRawByteLength)
        {
            result.IsValid = false;
            result.ErrorMessage =
                $"Зчитано {rawBytes.Length} байт замість очікуваних {ExpectedRawByteLength} байт.";
            return result;
        }

        // Перевірка SHA-256
        using (SHA256 sha = SHA256.Create())
        {
            byte[] hashBytes = sha.ComputeHash(rawBytes);
            result.ActualSha256 = BitConverter.ToString(hashBytes).Replace("-", string.Empty).ToUpperInvariant();
        }

        if (!string.Equals(result.ActualSha256, ExpectedRawSha256, StringComparison.OrdinalIgnoreCase))
        {
            result.IsValid = false;
            result.ErrorMessage =
                $"SHA-256 RAW не збігається! Фактично: {result.ActualSha256}, очікувано: {ExpectedRawSha256}.";
            return result;
        }

        // Перевірка Little-Endian декодування на 4 кутах (row_z=0 Південь, col_x=0 Захід, без Flip)
        result.SwU16 = ReadUInt16LE(rawBytes, 0, 0);
        result.SeU16 = ReadUInt16LE(rawBytes, 0, HeightmapResolution - 1);
        result.NwU16 = ReadUInt16LE(rawBytes, HeightmapResolution - 1, 0);
        result.NeU16 = ReadUInt16LE(rawBytes, HeightmapResolution - 1, HeightmapResolution - 1);

        // Крос-перевірка BitConverter.ToUInt16 проти явного побайтового Little-Endian зчитування
        ushort swBitConv = BitConverter.ToUInt16(rawBytes, 0);
        if (swBitConv != result.SwU16)
        {
            result.IsValid = false;
            result.ErrorMessage =
                $"Розбіжність Little-Endian декодування на SW: BitConverter={swBitConv}, byte-order={result.SwU16}.";
            return result;
        }

        if (result.SwU16 != ExpectedSwU16 ||
            result.SeU16 != ExpectedSeU16 ||
            result.NwU16 != ExpectedNwU16 ||
            result.NeU16 != ExpectedNeU16)
        {
            result.IsValid = false;
            result.ErrorMessage =
                $"Невідповідність u16 на кутах (можлива помилка порядку байтів або Flip): " +
                $"SW={result.SwU16} (очік. {ExpectedSwU16}), SE={result.SeU16} (очік. {ExpectedSeU16}), " +
                $"NW={result.NwU16} (очік. {ExpectedNwU16}), NE={result.NeU16} (очік. {ExpectedNeU16}).";
            return result;
        }

        result.SwUnityY = DecodeUnityY(result.SwU16);
        result.SeUnityY = DecodeUnityY(result.SeU16);
        result.NwUnityY = DecodeUnityY(result.NwU16);
        result.NeUnityY = DecodeUnityY(result.NeU16);

        if (Math.Abs(result.SwUnityY - ExpectedSwUnityY) > RawVerifyTolerance ||
            Math.Abs(result.SeUnityY - ExpectedSeUnityY) > RawVerifyTolerance ||
            Math.Abs(result.NwUnityY - ExpectedNwUnityY) > RawVerifyTolerance ||
            Math.Abs(result.NeUnityY - ExpectedNeUnityY) > RawVerifyTolerance)
        {
            result.IsValid = false;
            result.ErrorMessage = string.Format(
                CultureInfo.InvariantCulture,
                "Висоти кутів вийшли за допуск {0}: SW={1:F6}, SE={2:F6}, NW={3:F6}, NE={4:F6}.",
                RawVerifyTolerance, result.SwUnityY, result.SeUnityY, result.NwUnityY, result.NeUnityY);
            return result;
        }

        // Повне декодування матриці heights[row_z, col_x] та перевірка min/max/clipping
        float[,] heights = loadFullMatrix ? new float[HeightmapResolution, HeightmapResolution] : null;
        double minY = double.PositiveInfinity;
        double maxY = double.NegativeInfinity;
        int zeroClipped = 0;
        int maxClipped = 0;

        const float invMaxU16 = 1.0f / 65535.0f;
        int offset = 0;
        for (int rowZ = 0; rowZ < HeightmapResolution; rowZ++)
        {
            for (int colX = 0; colX < HeightmapResolution; colX++)
            {
                ushort u16 = (ushort)(rawBytes[offset] | (rawBytes[offset + 1] << 8));
                offset += 2;

                if (u16 == 0) zeroClipped++;
                if (u16 == 65535) maxClipped++;

                double unityY = DecodeUnityY(u16);
                if (unityY < minY) minY = unityY;
                if (unityY > maxY) maxY = unityY;

                if (heights != null)
                {
                    float norm = u16 * invMaxU16;
                    if (float.IsNaN(norm) || float.IsInfinity(norm))
                    {
                        result.IsValid = false;
                        result.ErrorMessage = $"Виявлено NaN/Infinity у вузлі [row_z={rowZ}, col_x={colX}].";
                        return result;
                    }
                    heights[rowZ, colX] = norm;
                }
            }
        }

        result.MinUnityY = minY;
        result.MaxUnityY = maxY;
        result.ZeroClippedPixels = zeroClipped;
        result.MaxClippedPixels = maxClipped;
        result.Heights = heights;

        if (zeroClipped > 0 || maxClipped > 0)
        {
            result.IsValid = false;
            result.ErrorMessage =
                $"Виявлено обрізані пікселі діапазону 90-170 м: u16==0 ({zeroClipped}), u16==65535 ({maxClipped}).";
            return result;
        }

        // Контрольна точка церкви Усівки (+800, -350) білінійною інтерполяцією по RAW
        result.ChurchBilinearUnityY = SampleBilinearUnityY(rawBytes, ChurchWorldX, ChurchWorldZ);
        if (Math.Abs(result.ChurchBilinearUnityY - ExpectedChurchUnityY) > RawVerifyTolerance)
        {
            result.IsValid = false;
            result.ErrorMessage = string.Format(
                CultureInfo.InvariantCulture,
                "Контрольна точка церкви (+800, -350) у RAW не збігається: фактично UnityY={0:F6}, очікувано {1:F6} (допуск {2}).",
                result.ChurchBilinearUnityY, ExpectedChurchUnityY, RawVerifyTolerance);
            return result;
        }

        result.IsValid = true;
        return result;
    }

    private static void InitializeCleanGrassAlphamap(TerrainData target)
    {
        float[,,] cleanAlpha = new float[TargetAlphamapResolution, TargetAlphamapResolution, ExpectedTerrainLayerCount];

        int invalidSumCells = 0;
        for (int y = 0; y < TargetAlphamapResolution; y++)
        {
            for (int x = 0; x < TargetAlphamapResolution; x++)
            {
                cleanAlpha[y, x, 0] = 1.0f;
                cleanAlpha[y, x, 1] = 0.0f;
                cleanAlpha[y, x, 2] = 0.0f;
                cleanAlpha[y, x, 3] = 0.0f;

                float sum =
                    cleanAlpha[y, x, 0] +
                    cleanAlpha[y, x, 1] +
                    cleanAlpha[y, x, 2] +
                    cleanAlpha[y, x, 3];

                if (Mathf.Abs(sum - 1.0f) > AlphamapWeightTolerance)
                {
                    invalidSumCells++;
                }
            }
        }

        if (invalidSumCells > 0)
        {
            throw new InvalidOperationException(
                $"Помилка ініціалізації alphamap: у {invalidSumCells} клітинках сума ваг 4 каналів відрізняється від 1.0."
            );
        }

        target.SetAlphamaps(0, 0, cleanAlpha);
    }

    private static void VerifySavedTerrainDataAsset(
        RawVerificationResult raw,
        CanonicalTerrainLayersResult canonicalLayers,
        string targetDiskPath)
    {
        TerrainData saved = AssetDatabase.LoadAssetAtPath<TerrainData>(TargetTerrainAssetPath);
        if (saved == null)
        {
            Debug.LogError(
                $"{LogPrefix} ПОСТ-ПЕРЕВІРКА FAIL: не вдалося повторно завантажити '{TargetTerrainAssetPath}' ({targetDiskPath}) через AssetDatabase. " +
                $"Статус активу: НЕ ЗАВАНТАЖЕНО / МОЖЛИВО ЧАСТКОВО СТВОРЕНО (файл на диску: {File.Exists(targetDiskPath)}). " +
                $"Актив НЕ видалявся автоматично; старий '{SourceTerrainAssetPath}' НЕ змінювався."
            );
            return;
        }

        var failedChecks = new List<string>();

        // 1. Heightmap resolution та size
        if (saved.heightmapResolution != HeightmapResolution)
        {
            failedChecks.Add($"heightmapResolution={saved.heightmapResolution} (очікувано {HeightmapResolution})");
        }

        Vector3 expectedSize = new Vector3(TerrainSizeX, TerrainSizeY, TerrainSizeZ);
        if (!ApproximatelyEqual(saved.size, expectedSize))
        {
            failedChecks.Add($"size={saved.size} (очікувано {expectedSize})");
        }

        // 2. Terrain Layers (кількість 4, точний порядок, посилання та очікувані назви за канонічними GUID)
        TerrainLayer[] savedLayers = saved.terrainLayers;
        TerrainLayer[] expectedLayers = canonicalLayers.Layers;
        if (savedLayers == null || savedLayers.Length != ExpectedTerrainLayerCount)
        {
            failedChecks.Add($"terrainLayers.Length={savedLayers?.Length ?? 0} (очікувано {ExpectedTerrainLayerCount})");
        }
        else
        {
            for (int i = 0; i < ExpectedTerrainLayerCount; i++)
            {
                if (savedLayers[i] == null ||
                    savedLayers[i] != expectedLayers[i] ||
                    !string.Equals(savedLayers[i].name, CanonicalTerrainLayerSpecs[i].ExpectedName, StringComparison.Ordinal))
                {
                    failedChecks.Add(
                        $"terrainLayers[{i}]='{(savedLayers[i] != null ? savedLayers[i].name : "null")}' " +
                        $"(очікувано '{CanonicalTerrainLayerSpecs[i].ExpectedName}', GUID={CanonicalTerrainLayerSpecs[i].Guid})");
                }
            }
        }

        // 3. Detail Prototypes (кількість 5)
        DetailPrototype[] savedDetails = saved.detailPrototypes;
        if (savedDetails == null || savedDetails.Length != ExpectedDetailPrototypeCount)
        {
            failedChecks.Add($"detailPrototypes.Length={savedDetails?.Length ?? 0} (очікувано {ExpectedDetailPrototypeCount})");
        }

        // 4. Alphamap (2048x2048x4, шар 0 = 1.0, шари 1..3 = 0.0, сума = 1.0 у кожній клітинці)
        long alphamapBadCells = 0;
        float alphamapMaxSumError = 0f;
        if (saved.alphamapResolution != TargetAlphamapResolution ||
            saved.alphamapWidth != TargetAlphamapResolution ||
            saved.alphamapHeight != TargetAlphamapResolution ||
            saved.alphamapLayers != ExpectedTerrainLayerCount)
        {
            failedChecks.Add(
                $"alphamap розмір={saved.alphamapWidth}x{saved.alphamapHeight}x{saved.alphamapLayers} " +
                $"(res={saved.alphamapResolution}, очікувано {TargetAlphamapResolution}x{TargetAlphamapResolution}x{ExpectedTerrainLayerCount})");
        }
        else
        {
            float[,,] readAlpha = saved.GetAlphamaps(0, 0, TargetAlphamapResolution, TargetAlphamapResolution);
            for (int y = 0; y < TargetAlphamapResolution; y++)
            {
                for (int x = 0; x < TargetAlphamapResolution; x++)
                {
                    float w0 = readAlpha[y, x, 0];
                    float w1 = readAlpha[y, x, 1];
                    float w2 = readAlpha[y, x, 2];
                    float w3 = readAlpha[y, x, 3];
                    float sumErr = Mathf.Abs((w0 + w1 + w2 + w3) - 1.0f);
                    if (sumErr > alphamapMaxSumError)
                    {
                        alphamapMaxSumError = sumErr;
                    }

                    if (Mathf.Abs(w0 - 1.0f) > AlphamapWeightTolerance ||
                        Mathf.Abs(w1) > AlphamapWeightTolerance ||
                        Mathf.Abs(w2) > AlphamapWeightTolerance ||
                        Mathf.Abs(w3) > AlphamapWeightTolerance ||
                        sumErr > AlphamapWeightTolerance)
                    {
                        alphamapBadCells++;
                    }
                }
            }

            if (alphamapBadCells > 0)
            {
                failedChecks.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "alphamap readback: {0} клітинок із відхиленням від [1,0,0,0] / sum=1.0 (maxSumErr={1:0.000000}, допуск {2:0.000000})",
                    alphamapBadCells, alphamapMaxSumError, AlphamapWeightTolerance));
            }
        }

        // 5. Контрольні точки висот (у TerrainData.GetHeight(x, y): x=col_x Захід->Схід, y=row_z Південь->Північ)
        double swReadY = TerrainPosY + saved.GetHeight(0, 0);
        double seReadY = TerrainPosY + saved.GetHeight(HeightmapResolution - 1, 0);
        double nwReadY = TerrainPosY + saved.GetHeight(0, HeightmapResolution - 1);
        double neReadY = TerrainPosY + saved.GetHeight(HeightmapResolution - 1, HeightmapResolution - 1);

        float churchNormX = (float)((ChurchWorldX - TerrainPosX) / TerrainSizeX);
        float churchNormZ = (float)((ChurchWorldZ - TerrainPosZ) / TerrainSizeZ);
        double churchReadY = TerrainPosY + saved.GetInterpolatedHeight(churchNormX, churchNormZ);

        double swErr = Math.Abs(swReadY - ExpectedSwUnityY);
        double seErr = Math.Abs(seReadY - ExpectedSeUnityY);
        double nwErr = Math.Abs(nwReadY - ExpectedNwUnityY);
        double neErr = Math.Abs(neReadY - ExpectedNeUnityY);
        double churchErr = Math.Abs(churchReadY - ExpectedChurchUnityY);

        if (swErr > UnityReadbackTolerance)
        {
            failedChecks.Add(string.Format(CultureInfo.InvariantCulture, "SW readback |err|={0:0.000000} > {1}", swErr, UnityReadbackTolerance));
        }
        if (seErr > UnityReadbackTolerance)
        {
            failedChecks.Add(string.Format(CultureInfo.InvariantCulture, "SE readback |err|={0:0.000000} > {1}", seErr, UnityReadbackTolerance));
        }
        if (nwErr > UnityReadbackTolerance)
        {
            failedChecks.Add(string.Format(CultureInfo.InvariantCulture, "NW readback |err|={0:0.000000} > {1}", nwErr, UnityReadbackTolerance));
        }
        if (neErr > UnityReadbackTolerance)
        {
            failedChecks.Add(string.Format(CultureInfo.InvariantCulture, "NE readback |err|={0:0.000000} > {1}", neErr, UnityReadbackTolerance));
        }
        if (churchErr > UnityReadbackTolerance)
        {
            failedChecks.Add(string.Format(CultureInfo.InvariantCulture, "Церква (+800,-350) readback |err|={0:0.000000} > {1}", churchErr, UnityReadbackTolerance));
        }

        bool allPass = failedChecks.Count == 0;

        var sb = new StringBuilder();
        sb.AppendLine($"=== {LogPrefix} РЕЗУЛЬТАТ ІМПОРТУ '{TargetTerrainAssetPath}' ===");
        sb.AppendLine($"Статус пост-перевірки: {(allPass ? "PASS" : "FAIL")}");
        sb.AppendLine($"Шлях активу: {TargetTerrainAssetPath} ({targetDiskPath})");
        sb.AppendLine($"HeightmapResolution={saved.heightmapResolution}, Size={saved.size}, Alphamap={saved.alphamapWidth}x{saved.alphamapHeight}x{saved.alphamapLayers}");
        sb.AppendLine($"TerrainLayers={savedLayers?.Length ?? 0} [{string.Join(", ", canonicalLayers.LayerNames)}], DetailPrototypes={savedDetails?.Length ?? 0}, " +
                      $"DetailRes={saved.detailResolution} (perPatch={saved.detailResolutionPerPatch}), BaseMapRes={saved.baseMapResolution}");
        sb.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "Alphamap ініціалізація: чистий [1.0, 0.0, 0.0, 0.0] (старий alphamap НЕ копіювався), badCells={0}, maxSumErr={1:0.000000}",
            alphamapBadCells, alphamapMaxSumError));
        sb.AppendLine($"RAW SHA-256: {raw.ActualSha256} | Розмір RAW: {raw.ByteLength:N0} байт");
        sb.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "Readback SW (-4100,-4100): {0:+0.0000;-0.0000} (очік. {1:+0.0000;-0.0000}, |err|={2:0.000000})",
            swReadY, ExpectedSwUnityY, swErr));
        sb.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "Readback SE (+4100,-4100): {0:+0.0000;-0.0000} (очік. {1:+0.0000;-0.0000}, |err|={2:0.000000})",
            seReadY, ExpectedSeUnityY, seErr));
        sb.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "Readback NW (-4100,+4100): {0:+0.0000;-0.0000} (очік. {1:+0.0000;-0.0000}, |err|={2:0.000000})",
            nwReadY, ExpectedNwUnityY, nwErr));
        sb.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "Readback NE (+4100,+4100): {0:+0.0000;-0.0000} (очік. {1:+0.0000;-0.0000}, |err|={2:0.000000})",
            neReadY, ExpectedNeUnityY, neErr));
        sb.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "Readback Церква (+800,-350): {0:+0.0000;-0.0000} (очік. {1:+0.0000;-0.0000}, |err|={2:0.000000})",
            churchReadY, ExpectedChurchUnityY, churchErr));

        if (!allPass)
        {
            sb.AppendLine("--- ПЕРЕЛІК НЕВДАЛИХ ПЕРЕВІРОК ---");
            for (int i = 0; i < failedChecks.Count; i++)
            {
                sb.AppendLine($"  {i + 1}. {failedChecks[i]}");
            }
            sb.AppendLine(
                $"СТАТУС АКТИВУ: СТВОРЕНО З ПОМИЛКАМИ ПОСТ-ПЕРЕВІРКИ (FAIL). " +
                $"Актив '{TargetTerrainAssetPath}' ({targetDiskPath}) залишено без автоматичного видалення для аналізу й окремого рішення щодо відновлення.");
        }

        sb.AppendLine($"Старий '{SourceTerrainAssetPath}' та сцена Usivka3D.unity НЕ змінювалися; GameObject Terrain НЕ створювався.");
        sb.AppendLine("=================================================================");

        if (allPass)
        {
            Debug.Log(sb.ToString());
        }
        else
        {
            Debug.LogError(sb.ToString());
        }
    }

    private static ushort ReadUInt16LE(byte[] rawBytes, int rowZ, int colX)
    {
        int byteOffset = (rowZ * HeightmapResolution + colX) * 2;
        return (ushort)(rawBytes[byteOffset] | (rawBytes[byteOffset + 1] << 8));
    }

    private static double DecodeUnityY(ushort u16)
    {
        return TerrainPosY + (u16 / 65535.0) * TerrainSizeY;
    }

    private static double SampleBilinearUnityY(byte[] rawBytes, double worldX, double worldZ)
    {
        double fx = ((worldX - TerrainPosX) / TerrainSizeX) * (HeightmapResolution - 1);
        double fz = ((worldZ - TerrainPosZ) / TerrainSizeZ) * (HeightmapResolution - 1);

        if (fx < 0.0) fx = 0.0;
        if (fx > HeightmapResolution - 1) fx = HeightmapResolution - 1;
        if (fz < 0.0) fz = 0.0;
        if (fz > HeightmapResolution - 1) fz = HeightmapResolution - 1;

        int x0 = (int)Math.Floor(fx);
        int z0 = (int)Math.Floor(fz);
        int x1 = Math.Min(x0 + 1, HeightmapResolution - 1);
        int z1 = Math.Min(z0 + 1, HeightmapResolution - 1);

        double tx = fx - x0;
        double tz = fz - z0;

        double y00 = DecodeUnityY(ReadUInt16LE(rawBytes, z0, x0));
        double y01 = DecodeUnityY(ReadUInt16LE(rawBytes, z0, x1));
        double y10 = DecodeUnityY(ReadUInt16LE(rawBytes, z1, x0));
        double y11 = DecodeUnityY(ReadUInt16LE(rawBytes, z1, x1));

        double y0 = y00 * (1.0 - tx) + y01 * tx;
        double y1 = y10 * (1.0 - tx) + y11 * tx;
        return y0 * (1.0 - tz) + y1 * tz;
    }

    private static bool ApproximatelyEqual(Vector3 a, Vector3 b)
    {
        return Mathf.Abs(a.x - b.x) <= 0.001f &&
               Mathf.Abs(a.y - b.y) <= 0.001f &&
               Mathf.Abs(a.z - b.z) <= 0.001f;
    }
}
