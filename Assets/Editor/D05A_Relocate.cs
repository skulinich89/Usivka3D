// ============================================================================
// D05A_Relocate.cs — Usivka Core Block Relocation Tool (Unity 6.6 / 6000.6.12f1)
// ============================================================================
// SOURCE OF TRUTH:
//   - D05A_Core_Relocation_DryRun.md
//   - D05A_R1_Special_Handling_Reconciliation.md
//   - D05A_R2_Targeted_Reconciliation.md
//   - D05A_R3_Open_Points_Verification.md
//   - D05A-S1 user decisions (198 moved + 136 NPC waypoints, 9 excluded,
//     Farm/Paddock dynamic Y = min(T_i) + 0.30f - 0.01f, 40 Needs-Review)
//
// SAFETY GUARANTEES:
//   1. Default mode is DRY-RUN (strictly read-only, logs CSV only).
//   2. EXECUTE mode requires EditorUtility.DisplayDialog confirmation, uses ONE
//      Undo group, and NEVER calls SaveScene or SaveAssets (user saves manually).
//   3. NEVER invokes WorldBuilder, NavMesh bake, AutoConfigureAndApply(), and
//      NEVER modifies Prefabs, ScriptableObjects, Meshes, or TerrainData.
//   4. Idempotency guard: aborts unless Village/Church (GO:1126039104) is still
//      at (30, 0, -11) within 0.01 u.
//   5. Strict GO ID resolution via GlobalObjectId.GetGlobalObjectIdSlow(go).targetObjectId
//      requiring exact match of all 207 inventory GameObjects (198 moved + 9 excluded).
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Sloboda.Game;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static class D05A_Relocate
{
    private const string LogPrefix = "[D05A_Relocate]";

    private const string MenuDryRun = "Usivka3D/D05A Relocation/1. Dry Run: Preview Core Relocation (Default, Read-Only)";
    private const string MenuExecute = "Usivka3D/D05A Relocation/2. EXECUTE: Relocate Usivka Core (198 Objects + 136 NPC Points, Undo, No Save)";
    private const string MenuSelectReview = "Usivka3D/D05A Relocation/3. Select Needs-Review Objects (40 Objects, Read-Only)";

    private const string ExpectedScenePath = "Assets/Scenes/Usivka3D.unity";
    private const string ExpectedTerrainAssetPath = "Assets/Generated/Terrain_Final_4097.asset";
    private const string ExternalLogDir = @"E:\Usivka3D\D05A_Logs";

    private const float DeltaX = 770.0f;
    private const float DeltaZ = -339.0f;

    private const float TerrainMinBound = -4100.0f;
    private const float TerrainMaxBound = 4100.0f;
    private static readonly Vector3 ExpectedTerrainPos = new Vector3(-4100.0f, -12.0f, -4100.0f);
    private static readonly Vector3 ExpectedTerrainSize = new Vector3(8200.0f, 32.0f, 8200.0f);
    private const int ExpectedTerrainHeightmapRes = 4097;
    private const ulong ExpectedTerrainGoId = 1742740867UL;

    private const ulong ChurchGoId = 1126039104UL;
    private static readonly Vector3 ExpectedChurchOldPos = new Vector3(30.0f, 0.0f, -11.0f);
    private const float IdempotencyTolerance = 0.01f;

    private const ulong PaddockGoId = 100809266UL;
    private const float PaddockBottomLocalY = -0.300f;
    private const float PaddockBottomLocalYTol = 0.001f;
    private const float PaddockSafetyEmbed = 0.010f;
    private const int ExpectedPaddockBottomVertCount = 924;

    private const ulong PlayerGoId = 1026542058UL;
    private const ulong PlayerCameraGoId = 1413563968UL;
    private const ulong OmelkoGoId = 1615300703UL;

    private const int ExpectedTotalInventoryCount = 207;
    private const int ExpectedMoveCount = 198;
    private const int ExpectedExcludedCount = 9;
    private const int ExpectedNeedsReviewCount = 40;
    private const int ExpectedCoreNpcPointsCount = 136; // 28 VillagerView.spots + 108 Stroller.stops
    private const float DemDeviationWarningThreshold = 0.02f;
    private const float PostCheckTolerance = 0.0005f;

    private enum MoveMode
    {
        MoveGround,
        MoveOffset,
        MovePaddockDynamic,
        Exclude
    }

    private readonly struct InventorySpec
    {
        public readonly ulong GoId;
        public readonly string ExpectedPath;
        public readonly string Group;
        public readonly MoveMode Mode;
        public readonly float YOffset;
        public readonly float RefDemY;
        public readonly bool NeedsReview;
        public readonly string Note;

        public InventorySpec(ulong goId, string expectedPath, string group, MoveMode mode, float yOffset, float refDemY, bool needsReview, string note)
        {
            GoId = goId;
            ExpectedPath = expectedPath;
            Group = group;
            Mode = mode;
            YOffset = yOffset;
            RefDemY = refDemY;
            NeedsReview = needsReview;
            Note = note;
        }
    }

    // Explicit exclusion list (9 objects: 7 Omelko homestead + 2 Pier lighting)
    private static readonly HashSet<ulong> ExplicitExcludedGoIds = new HashSet<ulong>
    {
        // 7 Omelko homestead (5 Fence + Cabin + Omelko)
        663953127UL,
        837973995UL,
        974028402UL,
        1333252274UL,
        1849730883UL,
        214609549UL,   // Village/Cabin
        1615300703UL,  // People/Omelko (with its 4 spots[])
        // 2 Pier lighting (kept with Village/Pier until Supiy hydrology)
        254767935UL,   // Village/Lamp (pier)
        1759905104UL,  // Village/LampPost (pier)
    };

    // Complete 207-object D05A inventory (198 moved + 9 excluded)
    private static readonly InventorySpec[] Inventory =
    {
        new InventorySpec(1040278342UL, "Village/BellTower", "139_READY", MoveMode.MoveGround, 0.00f, 2.9121f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(98858467UL, "Village/BushFlowers", "139_READY", MoveMode.MoveOffset, -0.05f, 4.1752f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(429619751UL, "Village/BushFlowers", "139_READY", MoveMode.MoveOffset, -0.05f, 2.6251f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(821187980UL, "Village/BushFlowers", "139_READY", MoveMode.MoveOffset, -0.05f, 1.5583f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(970836194UL, "Village/BushFlowers", "139_READY", MoveMode.MoveOffset, -0.05f, 2.3131f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(1477796481UL, "Village/BushFlowers", "139_READY", MoveMode.MoveOffset, -0.05f, 2.5423f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(1505287028UL, "Village/BushFlowers", "139_READY", MoveMode.MoveOffset, -0.05f, 2.8103f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(1540822486UL, "Village/BushFlowers", "139_READY", MoveMode.MoveOffset, -0.05f, 2.5480f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(1687414991UL, "Village/BushFlowers", "139_READY", MoveMode.MoveOffset, -0.05f, 3.0986f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(2047377490UL, "Village/BushFlowers", "139_READY", MoveMode.MoveOffset, -0.05f, 3.6150f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(214609549UL, "Village/Cabin", "7_OMELKO_EXCLUDED", MoveMode.Exclude, 0.00f, 1.0581f, false, "Excluded: Omelko homestead (deferred to D05B)"),
        new InventorySpec(1126039104UL, "Village/Church", "139_READY", MoveMode.MoveGround, 0.00f, 2.9592f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(8687853UL, "Village/Fence", "20_FENCE_RAIL", MoveMode.MoveGround, 0.00f, 2.3662f, true, "Sloped rigid segment (dY=0.79u); Editor review"),
        new InventorySpec(115108587UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 2.9950f, true, "Short fence/rail with slope>5deg (dY=0.336u); Needs-Review"),
        new InventorySpec(130781938UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 2.7905f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(162341285UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 2.8781f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(276130334UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 3.0068f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(291402470UL, "Village/Fence", "20_FENCE_RAIL", MoveMode.MoveGround, 0.00f, 2.8727f, true, "Sloped rigid segment (dY=0.72u); Editor review"),
        new InventorySpec(309328530UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 2.9645f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(324837622UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 3.0326f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(383164214UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 4.1592f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(516783535UL, "Village/Fence", "20_FENCE_RAIL", MoveMode.MoveGround, 0.00f, 2.9058f, true, "Sloped rigid segment (dY=1.41u); Editor review"),
        new InventorySpec(531854026UL, "Village/Fence", "20_FENCE_RAIL", MoveMode.MoveGround, 0.00f, 1.9528f, true, "Sloped rigid segment (dY=0.82u); Editor review"),
        new InventorySpec(647587500UL, "Village/Fence", "20_FENCE_RAIL", MoveMode.MoveGround, 0.00f, 2.0962f, true, "Sloped rigid segment (dY=0.55u); Editor review"),
        new InventorySpec(663953127UL, "Village/Fence", "7_OMELKO_EXCLUDED", MoveMode.Exclude, 0.00f, 1.0862f, false, "Excluded: Omelko homestead (deferred to D05B)"),
        new InventorySpec(837973995UL, "Village/Fence", "7_OMELKO_EXCLUDED", MoveMode.Exclude, 0.00f, 1.4374f, false, "Excluded: Omelko homestead (deferred to D05B)"),
        new InventorySpec(879889614UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 2.9682f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(883818965UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 2.7734f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(929586792UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 2.0008f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(962514129UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 3.2701f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(974028402UL, "Village/Fence", "7_OMELKO_EXCLUDED", MoveMode.Exclude, 0.00f, 1.1628f, false, "Excluded: Omelko homestead (deferred to D05B)"),
        new InventorySpec(1113656641UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 1.5590f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1188608230UL, "Village/Fence", "20_FENCE_RAIL", MoveMode.MoveGround, 0.00f, 2.0921f, true, "Sloped rigid segment (dY=0.92u); Editor review"),
        new InventorySpec(1245898193UL, "Village/Fence", "20_FENCE_RAIL", MoveMode.MoveGround, 0.00f, 3.7198f, true, "Sloped rigid segment (dY=0.60u); Editor review"),
        new InventorySpec(1278876375UL, "Village/Fence", "20_FENCE_RAIL", MoveMode.MoveGround, 0.00f, 2.5482f, true, "Sloped rigid segment (dY=0.58u); Editor review"),
        new InventorySpec(1292206438UL, "Village/Fence", "20_FENCE_RAIL", MoveMode.MoveGround, 0.00f, 2.0962f, true, "Sloped rigid segment (dY=0.84u); Editor review"),
        new InventorySpec(1311605121UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 3.0753f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1322547553UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 3.2701f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1333252274UL, "Village/Fence", "7_OMELKO_EXCLUDED", MoveMode.Exclude, 0.00f, 1.2401f, false, "Excluded: Omelko homestead (deferred to D05B)"),
        new InventorySpec(1336212344UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 1.5422f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1375165426UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 2.0921f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1404255649UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 2.5366f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1404731334UL, "Village/Fence", "20_FENCE_RAIL", MoveMode.MoveGround, 0.00f, 3.0056f, true, "Sloped rigid segment (dY=1.02u); Editor review"),
        new InventorySpec(1474367234UL, "Village/Fence", "20_FENCE_RAIL", MoveMode.MoveGround, 0.00f, 3.0236f, true, "Sloped rigid segment (dY=1.89u); Editor review"),
        new InventorySpec(1489497084UL, "Village/Fence", "20_FENCE_RAIL", MoveMode.MoveGround, 0.00f, 2.9804f, true, "Sloped rigid segment (dY=0.53u); Editor review"),
        new InventorySpec(1518431474UL, "Village/Fence", "20_FENCE_RAIL", MoveMode.MoveGround, 0.00f, 3.1903f, true, "Sloped rigid segment (dY=0.59u); Editor review"),
        new InventorySpec(1520995974UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 3.1903f, true, "Short fence/rail with slope>5deg (dY=0.429u); Needs-Review"),
        new InventorySpec(1523829369UL, "Village/Fence", "20_FENCE_RAIL", MoveMode.MoveGround, 0.00f, 2.7905f, true, "Sloped rigid segment (dY=0.59u); Editor review"),
        new InventorySpec(1544239603UL, "Village/Fence", "20_FENCE_RAIL", MoveMode.MoveGround, 0.00f, 2.8727f, true, "Sloped rigid segment (dY=1.43u); Editor review"),
        new InventorySpec(1676195381UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 2.2929f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1782575528UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 3.4677f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1812052641UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 2.5366f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1849730883UL, "Village/Fence", "7_OMELKO_EXCLUDED", MoveMode.Exclude, 0.00f, 1.2401f, false, "Excluded: Omelko homestead (deferred to D05B)"),
        new InventorySpec(1888620696UL, "Village/Fence", "20_FENCE_RAIL", MoveMode.MoveGround, 0.00f, 3.2833f, true, "Sloped rigid segment (dY=0.64u); Editor review"),
        new InventorySpec(1902880988UL, "Village/Fence", "20_FENCE_RAIL", MoveMode.MoveGround, 0.00f, 2.4445f, true, "Sloped rigid segment (dY=0.55u); Editor review"),
        new InventorySpec(1962871283UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 2.8781f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(2099345293UL, "Village/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 2.5388f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(89033570UL, "Village/FoodStall", "12_SLOPED_STRUCT", MoveMode.MoveGround, 0.00f, 3.2712f, true, "Sloped structure/field (dY=0.55u); Editor review"),
        new InventorySpec(322413379UL, "Village/Granary", "139_READY", MoveMode.MoveGround, 0.00f, 2.0875f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1388582478UL, "Village/Hata Баба Вівдя", "12_SLOPED_STRUCT", MoveMode.MoveGround, 0.00f, 2.1741f, true, "Sloped structure/field (dY=1.18u); Editor review"),
        new InventorySpec(318736641UL, "Village/Hata Коваль Тарас", "139_READY", MoveMode.MoveGround, 0.00f, 2.7279f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(494701297UL, "Village/Hata Пан Ярема", "12_SLOPED_STRUCT", MoveMode.MoveGround, 0.00f, 2.9327f, true, "Sloped structure/field (dY=0.70u); Editor review"),
        new InventorySpec(62757759UL, "Village/Hata Пастух Грицько", "12_SLOPED_STRUCT", MoveMode.MoveGround, 0.00f, 3.7940f, true, "Sloped structure/field (dY=0.87u); Editor review"),
        new InventorySpec(463600985UL, "Village/Hata Сотник Богун", "139_READY", MoveMode.MoveGround, 0.00f, 2.9695f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(533911501UL, "Village/Hata Фермерка Ярина", "139_READY", MoveMode.MoveGround, 0.00f, 2.1417f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(104651771UL, "Village/Lamp", "6_LAMP", MoveMode.MoveOffset, 2.60f, 2.6358f, false, "WorldBuilder Lamp offset +2.60m"),
        new InventorySpec(254767935UL, "Village/Lamp", "2_PIER_EXCLUDED", MoveMode.Exclude, 0.00f, 2.4336f, false, "Excluded: Pier lighting (kept with Pier until Supiy hydrology)"),
        new InventorySpec(471413311UL, "Village/Lamp", "6_LAMP", MoveMode.MoveOffset, 2.60f, 3.0036f, false, "WorldBuilder Lamp offset +2.60m"),
        new InventorySpec(615203853UL, "Village/Lamp", "6_LAMP", MoveMode.MoveOffset, 2.60f, 1.8843f, false, "WorldBuilder Lamp offset +2.60m"),
        new InventorySpec(720020616UL, "Village/Lamp", "6_LAMP", MoveMode.MoveOffset, 2.60f, 2.8214f, false, "WorldBuilder Lamp offset +2.60m"),
        new InventorySpec(1036215861UL, "Village/Lamp", "6_LAMP", MoveMode.MoveOffset, 2.40f, 3.6146f, false, "WorldBuilder Lamp offset +2.40m"),
        new InventorySpec(2030960164UL, "Village/Lamp", "6_LAMP", MoveMode.MoveOffset, 2.60f, 3.0902f, false, "WorldBuilder Lamp offset +2.60m"),
        new InventorySpec(420355581UL, "Village/LampPost", "139_READY", MoveMode.MoveGround, 0.00f, 3.0999f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1588105961UL, "Village/LampPost", "139_READY", MoveMode.MoveGround, 0.00f, 2.7949f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1663566902UL, "Village/LampPost", "139_READY", MoveMode.MoveGround, 0.00f, 2.9770f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1759905104UL, "Village/LampPost", "2_PIER_EXCLUDED", MoveMode.Exclude, 0.00f, 2.4303f, false, "Excluded: Pier lighting (kept with Pier until Supiy hydrology)"),
        new InventorySpec(2018075603UL, "Village/LampPost", "139_READY", MoveMode.MoveGround, 0.00f, 2.7849f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(2043795481UL, "Village/LampPost", "139_READY", MoveMode.MoveGround, 0.00f, 1.8077f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(505619558UL, "Village/PlayerHouse", "12_SLOPED_STRUCT", MoveMode.MoveGround, 0.00f, 3.5923f, true, "Sloped structure/field (dY=1.81u); Editor review"),
        new InventorySpec(1159803932UL, "Village/SmithStall", "12_SLOPED_STRUCT", MoveMode.MoveGround, 0.00f, 3.0833f, true, "Sloped structure/field (dY=1.24u); Editor review"),
        new InventorySpec(7778437UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 1.5975f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(109282152UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 2.8387f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(162199569UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 3.6317f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(295222674UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 3.3310f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(298641817UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 3.7543f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(302948999UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 2.0247f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(322182688UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 2.1906f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(413259099UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 3.4855f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(456010148UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 2.4146f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(470379115UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 3.8075f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(516141143UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 2.1585f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(527399327UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 2.9818f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(730122642UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 1.8622f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(748163084UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 1.6602f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(748267314UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 2.3627f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(767286958UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 1.9254f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(787104581UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 1.7916f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(951553596UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 3.3327f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1001980030UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 3.0858f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1044359501UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 3.0576f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1136663665UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 2.8419f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1146323001UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 3.0373f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1195064822UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 2.7069f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1202893236UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 2.0884f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1232350065UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 2.9329f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1303808525UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 3.2778f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1328332310UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 3.2956f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1376620079UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 1.8437f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1380880101UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 1.5273f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1460164556UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 2.5612f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1463707885UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 3.3245f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1471469584UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 2.6875f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1562577942UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 1.7116f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1602107791UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 2.7667f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1641416514UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 3.3069f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1647390254UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 1.8703f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1757081388UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 2.9011f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1825741426UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 2.5694f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1859610937UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 3.5598f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1944697611UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 1.8236f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1947340782UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 2.8703f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(2016958132UL, "Village/Sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 2.8956f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1651072325UL, "Village/WeaponRack", "139_READY", MoveMode.MoveGround, 0.00f, 3.0091f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1047384910UL, "Village/Well", "139_READY", MoveMode.MoveGround, 0.00f, 2.6053f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1090887771UL, "Village/Вишня", "139_READY", MoveMode.MoveOffset, -0.05f, 2.2595f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(1452090453UL, "Village/Вишня садова", "139_READY", MoveMode.MoveOffset, -0.05f, 1.9844f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(549210993UL, "Village/Груша", "139_READY", MoveMode.MoveOffset, -0.05f, 2.0642f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(1127649191UL, "Village/Груша духмяна", "139_READY", MoveMode.MoveOffset, -0.05f, 1.8914f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(1766389344UL, "Village/Груша садова", "139_READY", MoveMode.MoveOffset, -0.05f, 3.3055f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(380762557UL, "Village/Кущ малини", "139_READY", MoveMode.MoveOffset, -0.05f, 2.3466f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(1844852900UL, "Village/Кущ малини", "139_READY", MoveMode.MoveOffset, -0.05f, 3.0638f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(52318623UL, "Village/Слива", "139_READY", MoveMode.MoveOffset, -0.05f, 0.7233f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(498215624UL, "Village/Слива садова", "139_READY", MoveMode.MoveOffset, -0.05f, 2.4343f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(372953193UL, "Village/Червона порічка", "139_READY", MoveMode.MoveOffset, -0.05f, 2.7128f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(353166078UL, "Village/Чорна смородина", "139_READY", MoveMode.MoveOffset, -0.05f, 2.8845f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(1161183175UL, "Village/Чорна смородина", "139_READY", MoveMode.MoveOffset, -0.05f, 2.4912f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(2022009569UL, "Village/Яблуня", "139_READY", MoveMode.MoveOffset, -0.05f, 2.2165f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(1682679195UL, "Village/Яблуня медова", "139_READY", MoveMode.MoveOffset, -0.05f, 1.6135f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(405909626UL, "Village/Яблуня садова", "139_READY", MoveMode.MoveOffset, -0.05f, 4.0869f, false, "Fruit tree / bush sink -0.05m"),
        new InventorySpec(1994727359UL, "Farm/CheesePress", "139_READY", MoveMode.MoveGround, 0.00f, 2.3984f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1743820787UL, "Farm/Compost", "139_READY", MoveMode.MoveGround, 0.00f, 2.5976f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(5187432UL, "Farm/Coop", "12_SLOPED_STRUCT", MoveMode.MoveGround, 0.00f, 3.0095f, true, "Sloped structure/field (dY=1.04u); Editor review"),
        new InventorySpec(2098434735UL, "Farm/Cowshed", "12_SLOPED_STRUCT", MoveMode.MoveGround, 0.00f, 2.9548f, true, "Sloped structure/field (dY=0.79u); Editor review"),
        new InventorySpec(1384419609UL, "Farm/Dryer", "12_SLOPED_STRUCT", MoveMode.MoveGround, 0.00f, 2.1640f, true, "Sloped structure/field (dY=0.95u); Editor review"),
        new InventorySpec(1765590397UL, "Farm/Dryer", "139_READY", MoveMode.MoveGround, 0.00f, 3.4489f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1846422923UL, "Farm/Dryer", "139_READY", MoveMode.MoveGround, 0.00f, 3.2997f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(2129680429UL, "Farm/Dryer", "139_READY", MoveMode.MoveGround, 0.00f, 2.7715f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(351510898UL, "Farm/Feeder", "139_READY", MoveMode.MoveGround, 0.00f, 3.1544f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1270666671UL, "Farm/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 3.7939f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1477377514UL, "Farm/Fence", "139_READY", MoveMode.MoveGround, 0.00f, 2.8352f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1519064632UL, "Farm/Fence", "20_FENCE_RAIL", MoveMode.MoveGround, 0.00f, 2.7981f, true, "Sloped rigid segment (dY=0.74u); Editor review"),
        new InventorySpec(1852831402UL, "Farm/Field_alfalfa", "2_FIELDS_EXTRA", MoveMode.MoveGround, 0.00f, 2.1515f, true, "Flat field mesh (dY=0.95u); Editor review"),
        new InventorySpec(1594065334UL, "Farm/Field_barley", "2_FIELDS_EXTRA", MoveMode.MoveGround, 0.00f, 2.0498f, true, "Flat field mesh (dY=0.82u); Editor review"),
        new InventorySpec(1102500479UL, "Farm/Field_hemp", "139_READY", MoveMode.MoveGround, 0.00f, 2.0763f, true, "Field mesh (Field_hemp); included in Needs-Review selection"),
        new InventorySpec(2104697656UL, "Farm/Field_millet", "139_READY", MoveMode.MoveGround, 0.00f, 1.9745f, true, "Field mesh (Field_millet); included in Needs-Review selection"),
        new InventorySpec(1166293682UL, "Farm/Field_oats", "12_SLOPED_STRUCT", MoveMode.MoveGround, 0.00f, 2.8719f, true, "Sloped structure/field (dY=1.66u); Editor review"),
        new InventorySpec(1978403716UL, "Farm/Field_poppy", "139_READY", MoveMode.MoveGround, 0.00f, 1.8575f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1137524123UL, "Farm/Field_sunflower", "139_READY", MoveMode.MoveGround, 0.00f, 1.7203f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1642909543UL, "Farm/Field_wheat", "12_SLOPED_STRUCT", MoveMode.MoveGround, 0.00f, 3.7041f, true, "Sloped structure/field (dY=2.00u); Editor review"),
        new InventorySpec(251703038UL, "Farm/GrassPatch", "139_READY", MoveMode.MoveGround, 0.00f, 2.0784f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(377038427UL, "Farm/GrassPatch", "139_READY", MoveMode.MoveGround, 0.00f, 2.2810f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(413165404UL, "Farm/GrassPatch", "139_READY", MoveMode.MoveGround, 0.00f, 1.6776f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(477227450UL, "Farm/GrassPatch", "139_READY", MoveMode.MoveGround, 0.00f, 2.3019f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(502208181UL, "Farm/GrassPatch", "139_READY", MoveMode.MoveGround, 0.00f, 1.6161f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(520987666UL, "Farm/GrassPatch", "139_READY", MoveMode.MoveGround, 0.00f, 1.4595f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(608374098UL, "Farm/GrassPatch", "139_READY", MoveMode.MoveGround, 0.00f, 3.2134f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(739977284UL, "Farm/GrassPatch", "139_READY", MoveMode.MoveGround, 0.00f, 2.5363f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1044589025UL, "Farm/GrassPatch", "139_READY", MoveMode.MoveGround, 0.00f, 1.2647f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1340488010UL, "Farm/GrassPatch", "139_READY", MoveMode.MoveGround, 0.00f, 2.6427f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1590754671UL, "Farm/GrassPatch", "139_READY", MoveMode.MoveGround, 0.00f, 2.2563f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1616134609UL, "Farm/GrassPatch", "139_READY", MoveMode.MoveGround, 0.00f, 1.8119f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1713607049UL, "Farm/GrassPatch", "139_READY", MoveMode.MoveGround, 0.00f, 2.0384f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1782675509UL, "Farm/GrassPatch", "139_READY", MoveMode.MoveGround, 0.00f, 1.4544f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1828157769UL, "Farm/GrassPatch", "139_READY", MoveMode.MoveGround, 0.00f, 1.4497f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1910941914UL, "Farm/GrassPatch", "139_READY", MoveMode.MoveGround, 0.00f, 1.5534f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1960822607UL, "Farm/GrassPatch", "139_READY", MoveMode.MoveGround, 0.00f, 1.5851f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(200381336UL, "Farm/HayBarn", "12_SLOPED_STRUCT", MoveMode.MoveGround, 0.00f, 2.6200f, true, "Sloped structure/field (dY=0.87u); Editor review"),
        new InventorySpec(1747273895UL, "Farm/Hives", "139_READY", MoveMode.MoveGround, 0.00f, 1.7363f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(809271730UL, "Farm/Loom", "139_READY", MoveMode.MoveGround, 0.00f, 2.6145f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1489297010UL, "Farm/MilkBarrel", "139_READY", MoveMode.MoveGround, 0.00f, 2.4925f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(974930824UL, "Farm/Mill", "139_READY", MoveMode.MoveGround, 0.00f, 1.7825f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(100809266UL, "Farm/Paddock", "1_PADDOCK", MoveMode.MovePaddockDynamic, 0.00f, 2.6599f, true, "Dynamic Y = min(SampleHeight_bottom924) + 0.30 - 0.01"),
        new InventorySpec(1042570328UL, "Farm/Rail", "139_READY", MoveMode.MoveGround, 0.00f, 3.1032f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1089282720UL, "Farm/Rail", "139_READY", MoveMode.MoveGround, 0.00f, 2.6722f, true, "Short fence/rail with slope>5deg (dY=0.081u); Needs-Review"),
        new InventorySpec(1217925490UL, "Farm/Rail", "20_FENCE_RAIL", MoveMode.MoveGround, 0.00f, 3.2127f, true, "Sloped rigid segment (dY=0.67u); Editor review"),
        new InventorySpec(1413628581UL, "Farm/Rail", "20_FENCE_RAIL", MoveMode.MoveGround, 0.00f, 2.8986f, true, "Sloped rigid segment (dY=0.53u); Editor review"),
        new InventorySpec(1462321957UL, "Farm/Rail", "139_READY", MoveMode.MoveGround, 0.00f, 3.1537f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1494795988UL, "Farm/Rail", "139_READY", MoveMode.MoveGround, 0.00f, 2.7250f, false, "Standard DEM_Y(pivot)"),
        new InventorySpec(1583285324UL, "People/Bohun", "13_NPC_CORE", MoveMode.MoveGround, 0.00f, 3.0648f, false, "Sync spots[]/stops[] shift; Bake NavMesh in later stage"),
        new InventorySpec(145226064UL, "People/CowBrown", "4_COWBROWN", MoveMode.MoveGround, 0.00f, 3.1516f, false, "CowView.pen & SampleHeight update in next code stage"),
        new InventorySpec(246624821UL, "People/CowBrown", "4_COWBROWN", MoveMode.MoveGround, 0.00f, 3.2828f, false, "CowView.pen & SampleHeight update in next code stage"),
        new InventorySpec(700489002UL, "People/CowBrown", "4_COWBROWN", MoveMode.MoveGround, 0.00f, 3.1589f, false, "CowView.pen & SampleHeight update in next code stage"),
        new InventorySpec(2039462278UL, "People/CowBrown", "4_COWBROWN", MoveMode.MoveGround, 0.00f, 3.2649f, false, "CowView.pen & SampleHeight update in next code stage"),
        new InventorySpec(877666170UL, "People/Hrytsko", "13_NPC_CORE", MoveMode.MoveGround, 0.00f, 2.7325f, false, "Sync spots[]/stops[] shift; Bake NavMesh in later stage"),
        new InventorySpec(1615300703UL, "People/Omelko", "7_OMELKO_EXCLUDED", MoveMode.Exclude, 0.00f, 1.0899f, false, "Excluded: Omelko homestead (deferred to D05B)"),
        new InventorySpec(245832930UL, "People/Onufriy", "13_NPC_CORE", MoveMode.MoveGround, 0.00f, 2.9354f, false, "Sync spots[]/stops[] shift; Bake NavMesh in later stage"),
        new InventorySpec(1623086737UL, "People/Taras", "13_NPC_CORE", MoveMode.MoveGround, 0.00f, 3.1738f, false, "Sync spots[]/stops[] shift; Bake NavMesh in later stage"),
        new InventorySpec(2099411052UL, "People/Villager0", "13_NPC_CORE", MoveMode.MoveGround, 0.00f, 2.6599f, false, "Sync spots[]/stops[] shift; Bake NavMesh in later stage"),
        new InventorySpec(177391851UL, "People/Villager1", "13_NPC_CORE", MoveMode.MoveGround, 0.00f, 1.4120f, false, "Sync spots[]/stops[] shift; Bake NavMesh in later stage"),
        new InventorySpec(364588503UL, "People/Villager2", "13_NPC_CORE", MoveMode.MoveGround, 0.00f, 1.9907f, false, "Sync spots[]/stops[] shift; Bake NavMesh in later stage"),
        new InventorySpec(1982740855UL, "People/Villager3", "13_NPC_CORE", MoveMode.MoveGround, 0.00f, 2.5105f, false, "Sync spots[]/stops[] shift; Bake NavMesh in later stage"),
        new InventorySpec(1070074817UL, "People/Villager4", "13_NPC_CORE", MoveMode.MoveGround, 0.00f, 2.6325f, false, "Sync spots[]/stops[] shift; Bake NavMesh in later stage"),
        new InventorySpec(1005292299UL, "People/Villager5", "13_NPC_CORE", MoveMode.MoveGround, 0.00f, 1.1078f, false, "Sync spots[]/stops[] shift; Bake NavMesh in later stage"),
        new InventorySpec(1668731118UL, "People/Vivdia", "13_NPC_CORE", MoveMode.MoveGround, 0.00f, 3.6196f, false, "Sync spots[]/stops[] shift; Bake NavMesh in later stage"),
        new InventorySpec(1121361763UL, "People/Yarema", "13_NPC_CORE", MoveMode.MoveGround, 0.00f, 2.4040f, false, "Sync spots[]/stops[] shift; Bake NavMesh in later stage"),
        new InventorySpec(1011380335UL, "People/Yaryna", "13_NPC_CORE", MoveMode.MoveGround, 0.00f, 3.4503f, false, "Sync spots[]/stops[] shift; Bake NavMesh in later stage"),
        new InventorySpec(1026542058UL, "Player", "1_PLAYER", MoveMode.MoveOffset, 0.10f, 1.2968f, false, "CharacterController +0.10m clearance; Camera child untouched"),
    };

    private sealed class PaddockEval
    {
        public bool Valid;
        public string Error;
        public int BottomVertexCount;
        public float MinTerrainY;
        public float MaxTerrainY;
        public float ComputedY;
        public int FloatingVertexCount;
        public float MaxPenetration;
    }

    private sealed class NpcWaypointPlan
    {
        public ulong GoId;
        public string HierarchyPath;
        public Component TargetComponent;
        public string ComponentTypeName;
        public string PropertyName;
        public int Index;
        public Vector3 OldPos;
        public Vector3 NewPos;
        public float SampleDemY;
    }

    private sealed class ObjectPlan
    {
        public InventorySpec Spec;
        public GameObject Go;
        public Vector3 OldPos;
        public Quaternion OldRot;
        public Vector3 OldScale;
        public Vector3 NewPos;
        public float SampleDemY;
        public float DemDelta;
        public bool DemWarning;
        public string RuntimeNote;
    }

    private sealed class PlanContext
    {
        public bool Passed;
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> Warnings = new List<string>();
        public Scene ActiveScene;
        public Terrain Terrain;
        public readonly Dictionary<ulong, GameObject> Resolved = new Dictionary<ulong, GameObject>();
        public readonly List<ObjectPlan> ObjectPlans = new List<ObjectPlan>();
        public readonly List<NpcWaypointPlan> WaypointPlans = new List<NpcWaypointPlan>();
        public PaddockEval Paddock;
        public Transform PlayerCameraTransform;
        public Vector3 PlayerCameraLocalPosBefore;
        public readonly List<Vector3> OmelkoSpotsBefore = new List<Vector3>();
        public VillagerView OmelkoVillagerView;
    }

    // ========================================================================
    // MENU 1: DRY-RUN (DEFAULT, STRICTLY READ-ONLY)
    // ========================================================================
    [MenuItem(MenuDryRun, false, 300)]
    public static void RunDryRun()
    {
        PlanContext ctx = BuildAndValidatePlan(requireIdempotencyAtOldCoords: true);
        if (!ctx.Passed)
        {
            LogFailure("DRY-RUN ABORTED (PRE-CHECK FAIL)", ctx);
            return;
        }

        string csvPath = WriteCsvLog("DryRun", ctx);
        LogSuccess("DRY-RUN COMPLETE (NO SCENE CHANGES MADE)", ctx, csvPath);
    }

    // ========================================================================
    // MENU 2: EXECUTE (CONFIRMATION + SINGLE UNDO GROUP + NO AUTO-SAVE)
    // ========================================================================
    [MenuItem(MenuExecute, false, 301)]
    public static void RunExecute()
    {
        PlanContext ctx = BuildAndValidatePlan(requireIdempotencyAtOldCoords: true);
        if (!ctx.Passed)
        {
            LogFailure("EXECUTE ABORTED BEFORE ANY CHANGES (PRE-CHECK FAIL)", ctx);
            return;
        }

        string msg = string.Format(
            CultureInfo.InvariantCulture,
            "Перенести ядро Усівки (D05A) у відкритій сцені Assets/Scenes/Usivka3D.unity?\n\n" +
            "- Буде перенесено: {0} об'єктів (ΔX=+770, ΔZ=-339, Rotation/Scale без змін)\n" +
            "- Синхронно оновлено: {1} серіалізованих точок NPC (spots[]/stops[])\n" +
            "- Залишено на старих координатах: {2} виключених об'єктів (7 Омелько + 2 причальні)\n" +
            "- Farm/Paddock: Y = {3:+0.000;-0.000} (minT={4:+0.000;-0.000}, висячих верш.={5}, макс. занур.={6:0.000}м)\n" +
            "- Попереджень DEM (>0.02 u): {7}\n\n" +
            "Усі зміни будуть об'єднані в ОДНУ групу Undo (Ctrl+Z).\n" +
            "Сцена НЕ буде збережена автоматично — збережіть вручну після огляду.",
            ExpectedMoveCount,
            ctx.WaypointPlans.Count,
            ExpectedExcludedCount,
            ctx.Paddock.ComputedY,
            ctx.Paddock.MinTerrainY,
            ctx.Paddock.FloatingVertexCount,
            ctx.Paddock.MaxPenetration,
            ctx.Warnings.Count);

        bool confirmed = EditorUtility.DisplayDialog(
            "D05A — Підтвердження перенесення ядра Усівки",
            msg,
            "Виконати перенесення (без SaveScene)",
            "Скасувати");

        if (!confirmed)
        {
            Debug.Log($"{LogPrefix} EXECUTE скасовано користувачем. Жодних змін не внесено.");
            return;
        }

        // Single Undo group for all 198 transforms + 136 NPC waypoints
        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("D05A Relocate Usivka Core (198 Objects + 136 NPC Points)");

        bool ok = false;
        try
        {
            // 1. Move 198 root objects (Transform.position only; Rotation/Scale and child locals untouched)
            for (int i = 0; i < ctx.ObjectPlans.Count; i++)
            {
                ObjectPlan op = ctx.ObjectPlans[i];
                if (op.Spec.Mode == MoveMode.Exclude)
                {
                    continue;
                }

                Transform t = op.Go.transform;
                Undo.RecordObject(t, "D05A Relocate Transform");
                t.position = op.NewPos;
                EditorUtility.SetDirty(t);
            }

            // 2. Synchronously shift 136 serialized NPC waypoints (28 VillagerView.spots + 108 Stroller.stops)
            var groupedWaypoints = new Dictionary<Component, List<NpcWaypointPlan>>();
            for (int i = 0; i < ctx.WaypointPlans.Count; i++)
            {
                NpcWaypointPlan wp = ctx.WaypointPlans[i];
                if (!groupedWaypoints.TryGetValue(wp.TargetComponent, out List<NpcWaypointPlan> list))
                {
                    list = new List<NpcWaypointPlan>();
                    groupedWaypoints[wp.TargetComponent] = list;
                }
                list.Add(wp);
            }

            foreach (KeyValuePair<Component, List<NpcWaypointPlan>> kvp in groupedWaypoints)
            {
                Component comp = kvp.Key;
                List<NpcWaypointPlan> list = kvp.Value;
                Undo.RecordObject(comp, "D05A Relocate NPC Waypoints");
                SerializedObject so = new SerializedObject(comp);
                SerializedProperty arr = so.FindProperty(list[0].PropertyName);
                for (int i = 0; i < list.Count; i++)
                {
                    NpcWaypointPlan wp = list[i];
                    SerializedProperty elem = arr.GetArrayElementAtIndex(wp.Index);
                    elem.vector3Value = wp.NewPos;
                }
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(comp);
            }

            ok = true;
        }
        catch (Exception ex)
        {
            Undo.RevertAllDownToGroup(undoGroup);
            Debug.LogError($"{LogPrefix} EXECUTE ПЕРЕРВАНО ВИНЯТКОМ, ЗМІНИ ВІДКОТЕНО: {ex}");
            return;
        }
        finally
        {
            if (ok) Undo.CollapseUndoOperations(undoGroup);
        }

        // Post-execution verification (strict read-only checks on in-memory scene state)
        List<string> postErrors = RunPostExecutionChecks(ctx);
        string csvPath = WriteCsvLog("Execute", ctx);

        if (postErrors.Count > 0)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"=== {LogPrefix} EXECUTE POST-CHECK FAIL ===");
            sb.AppendLine("Використайте Edit -> Undo (Ctrl+Z), щоб миттєво відкотити всю групу змін!");
            for (int i = 0; i < postErrors.Count; i++)
            {
                sb.AppendLine($"  [POST-FAIL] {postErrors[i]}");
            }
            sb.AppendLine($"CSV лог: {csvPath}");
            Debug.LogError(sb.ToString());
            return;
        }

        LogSuccess("EXECUTE COMPLETE (POST-CHECKS PASS | SCENE NOT SAVED — INSPECT & SAVE MANUALLY)", ctx, csvPath);
    }

    // ========================================================================
    // MENU 3: SELECT NEEDS-REVIEW OBJECTS (40 OBJECTS, STRICTLY READ-ONLY)
    // ========================================================================
    [MenuItem(MenuSelectReview, false, 302)]
    public static void SelectNeedsReviewObjects()
    {
        if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogError($"{LogPrefix} Зупинено: Editor перебуває у Play Mode.");
            return;
        }

        Scene activeScene = SceneManager.GetActiveScene();
        if (!activeScene.IsValid() || !string.Equals(activeScene.path, ExpectedScenePath, StringComparison.Ordinal))
        {
            Debug.LogError($"{LogPrefix} Очікується активна сцена '{ExpectedScenePath}', поточна: '{activeScene.path}'.");
            return;
        }

        var errors = new List<string>();
        Dictionary<ulong, GameObject> resolved = ResolveAllInventoryObjects(activeScene, errors);
        if (errors.Count > 0)
        {
            Debug.LogError($"{LogPrefix} Select Needs-Review перервано через помилки зіставлення GO ID:\n  " + string.Join("\n  ", errors));
            return;
        }

        var selected = new List<Object>(ExpectedNeedsReviewCount);
        var sb = new StringBuilder();
        sb.AppendLine($"=== {LogPrefix} SELECT NEEDS-REVIEW OBJECTS (READ-ONLY) ===");
        for (int i = 0; i < Inventory.Length; i++)
        {
            InventorySpec spec = Inventory[i];
            if (!spec.NeedsReview)
            {
                continue;
            }

            GameObject go = resolved[spec.GoId];
            selected.Add(go);
            sb.AppendLine($"  [{selected.Count,2}] {spec.ExpectedPath} (GO:{spec.GoId}) | {spec.Group} | {spec.Note}");
        }

        if (selected.Count != ExpectedNeedsReviewCount)
        {
            Debug.LogError($"{LogPrefix} Очікувалося {ExpectedNeedsReviewCount} Needs-Review об'єктів, знайдено {selected.Count}.");
            return;
        }

        Selection.objects = selected.ToArray();
        sb.AppendLine($"Виділено рівно {selected.Count} об'єктів. Жодних змін у сцені не внесено.");
        Debug.Log(sb.ToString());
    }

    // ========================================================================
    // PLAN BUILDING & PRE-CHECKS
    // ========================================================================
    private static PlanContext BuildAndValidatePlan(bool requireIdempotencyAtOldCoords)
    {
        var ctx = new PlanContext();

        // 1. Static self-consistency of embedded inventory
        if (Inventory.Length != ExpectedTotalInventoryCount)
        {
            ctx.Errors.Add($"Внутрішня помилка інвентарю: {Inventory.Length} != {ExpectedTotalInventoryCount}.");
            return ctx;
        }

        int specMove = 0, specExcl = 0, specNr = 0;
        for (int i = 0; i < Inventory.Length; i++)
        {
            InventorySpec s = Inventory[i];
            bool inExclSet = ExplicitExcludedGoIds.Contains(s.GoId);
            if (s.Mode == MoveMode.Exclude)
            {
                specExcl++;
                if (!inExclSet) ctx.Errors.Add($"GO:{s.GoId} має MoveMode.Exclude, але відсутній у ExplicitExcludedGoIds.");
            }
            else
            {
                specMove++;
                if (inExclSet) ctx.Errors.Add($"GO:{s.GoId} є в ExplicitExcludedGoIds, але має режим {s.Mode}.");
            }
            if (s.NeedsReview) specNr++;
        }

        if (specMove != ExpectedMoveCount || specExcl != ExpectedExcludedCount || specNr != ExpectedNeedsReviewCount || ExplicitExcludedGoIds.Count != ExpectedExcludedCount)
        {
            ctx.Errors.Add($"Помилка лічильників інвентарю: move={specMove} (очік. {ExpectedMoveCount}), excl={specExcl} (очік. {ExpectedExcludedCount}), review={specNr} (очік. {ExpectedNeedsReviewCount}).");
            return ctx;
        }

        // 2. Editor state & active scene
        if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
        {
            ctx.Errors.Add("Editor перебуває у Play Mode. Зупиніть Play Mode перед запуском D05A.");
            return ctx;
        }

        ctx.ActiveScene = SceneManager.GetActiveScene();
        if (!ctx.ActiveScene.IsValid() || !string.Equals(ctx.ActiveScene.path, ExpectedScenePath, StringComparison.Ordinal))
        {
            ctx.Errors.Add($"Активна сцена '{ctx.ActiveScene.path}', очікується '{ExpectedScenePath}'.");
            return ctx;
        }

        // 3. Terrain verification (position, size, asset, resolution, GO ID)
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
        if (!ApproxVec3(ctx.Terrain.transform.position, ExpectedTerrainPos, 0.01f))
        {
            ctx.Errors.Add($"Terrain.position = {FmtVec3(ctx.Terrain.transform.position)}, очікується {FmtVec3(ExpectedTerrainPos)}.");
        }
        if (!ApproxVec3(ctx.Terrain.terrainData.size, ExpectedTerrainSize, 0.01f))
        {
            ctx.Errors.Add($"TerrainData.size = {FmtVec3(ctx.Terrain.terrainData.size)}, очікується {FmtVec3(ExpectedTerrainSize)}.");
        }
        if (ctx.Terrain.terrainData.heightmapResolution != ExpectedTerrainHeightmapRes)
        {
            ctx.Errors.Add($"TerrainData.heightmapResolution = {ctx.Terrain.terrainData.heightmapResolution}, очікується {ExpectedTerrainHeightmapRes}.");
        }

        // 4. Verify parent containers Village / Farm / People have identity Transform
        VerifyIdentityRootContainer(ctx.ActiveScene, "Village", ctx.Errors);
        VerifyIdentityRootContainer(ctx.ActiveScene, "Farm", ctx.Errors);
        VerifyIdentityRootContainer(ctx.ActiveScene, "People", ctx.Errors);

        // 5. Resolve all 207 inventory GameObjects by GlobalObjectId.targetObjectId
        Dictionary<ulong, GameObject> resolved = ResolveAllInventoryObjects(ctx.ActiveScene, ctx.Errors);
        foreach (KeyValuePair<ulong, GameObject> kvp in resolved)
        {
            ctx.Resolved[kvp.Key] = kvp.Value;
        }

        if (ctx.Errors.Count > 0)
        {
            return ctx;
        }

        // 6. Idempotency check: Village/Church must still be at (30, 0, -11) within 0.01
        GameObject churchGo = ctx.Resolved[ChurchGoId];
        if (requireIdempotencyAtOldCoords && !ApproxVec3(churchGo.transform.position, ExpectedChurchOldPos, IdempotencyTolerance))
        {
            ctx.Errors.Add(
                $"ПЕРЕВІРКА ІДЕМПОТЕНТНОСТІ НЕ ПРОЙДЕНА: Village/Church (GO:{ChurchGoId}) зараз у {FmtVec3(churchGo.transform.position)}, " +
                $"очікувалося {FmtVec3(ExpectedChurchOldPos)} (±{IdempotencyTolerance}). Ймовірно, перенесення вже було виконано — повторний зсув заблоковано.");
            return ctx;
        }

        // 7. Capture Player/Camera child & Omelko spots[] snapshots for post-check
        GameObject playerGo = ctx.Resolved[PlayerGoId];
        Transform camChild = FindChildByGoId(playerGo.transform, PlayerCameraGoId);
        if (camChild == null)
        {
            ctx.Errors.Add($"Не знайдено дочірній об'єкт Player/Camera (GO:{PlayerCameraGoId}) під Player.");
            return ctx;
        }
        ctx.PlayerCameraTransform = camChild;
        ctx.PlayerCameraLocalPosBefore = camChild.localPosition;

        GameObject omelkoGo = ctx.Resolved[OmelkoGoId];
        ctx.OmelkoVillagerView = omelkoGo.GetComponent<VillagerView>();
        if (ctx.OmelkoVillagerView == null)
        {
            ctx.Errors.Add($"На People/Omelko (GO:{OmelkoGoId}) не знайдено компонент VillagerView.");
            return ctx;
        }
        ReadVector3Array(ctx.OmelkoVillagerView, "spots", ctx.OmelkoSpotsBefore);

        // 8. Evaluate Farm/Paddock dynamic Y via Terrain.SampleHeight across all 924 bottom vertices
        GameObject paddockGo = ctx.Resolved[PaddockGoId];
        ctx.Paddock = EvaluatePaddockDynamicY(paddockGo, ctx.Terrain);
        if (!ctx.Paddock.Valid)
        {
            ctx.Errors.Add($"Farm/Paddock (GO:{PaddockGoId}) помилка розрахунку Y: {ctx.Paddock.Error}");
            return ctx;
        }

        // 9. Build exact relocation plan for all 207 objects + 136 core NPC waypoints
        for (int i = 0; i < Inventory.Length; i++)
        {
            InventorySpec spec = Inventory[i];
            GameObject go = ctx.Resolved[spec.GoId];
            Vector3 oldPos = go.transform.position;
            Quaternion oldRot = go.transform.rotation;
            Vector3 oldScale = go.transform.localScale;

            var op = new ObjectPlan
            {
                Spec = spec,
                Go = go,
                OldPos = oldPos,
                OldRot = oldRot,
                OldScale = oldScale,
                RuntimeNote = spec.Note
            };

            if (spec.Mode == MoveMode.Exclude)
            {
                op.NewPos = oldPos;
                op.SampleDemY = SampleWorldHeight(ctx.Terrain, oldPos.x, oldPos.z);
                op.DemDelta = 0.0f;
                op.DemWarning = false;
                ctx.ObjectPlans.Add(op);
                continue;
            }

            float nx = oldPos.x + DeltaX;
            float nz = oldPos.z + DeltaZ;
            if (!IsInsideTerrainBounds(nx, nz))
            {
                ctx.Errors.Add($"Цільова позиція {spec.ExpectedPath} (GO:{spec.GoId}) поза межами Terrain: ({nx:F2}, {nz:F2}).");
                continue;
            }

            float sampleDemY = SampleWorldHeight(ctx.Terrain, nx, nz);
            op.SampleDemY = sampleDemY;
            op.DemDelta = sampleDemY - spec.RefDemY;
            if (Mathf.Abs(op.DemDelta) > DemDeviationWarningThreshold)
            {
                op.DemWarning = true;
                string w = string.Format(
                    CultureInfo.InvariantCulture,
                    "DEM_DEVIATION > 0.02u: {0} (GO:{1}) SampleHeight={2:+0.0000;-0.0000} vs RefDEM={3:+0.0000;-0.0000} (delta={4:+0.0000;-0.0000})",
                    spec.ExpectedPath, spec.GoId, sampleDemY, spec.RefDemY, op.DemDelta);
                ctx.Warnings.Add(w);
                op.RuntimeNote = op.RuntimeNote + " | " + w;
            }

            float ny;
            if (spec.Mode == MoveMode.MovePaddockDynamic)
            {
                ny = ctx.Paddock.ComputedY;
                op.RuntimeNote = string.Format(
                    CultureInfo.InvariantCulture,
                    "Dynamic Paddock Y={0:+0.0000;-0.0000} (minT={1:+0.0000;-0.0000}, maxT={2:+0.0000;-0.0000}, floating={3}/{4}, maxPen={5:0.0000}m)",
                    ctx.Paddock.ComputedY, ctx.Paddock.MinTerrainY, ctx.Paddock.MaxTerrainY,
                    ctx.Paddock.FloatingVertexCount, ctx.Paddock.BottomVertexCount, ctx.Paddock.MaxPenetration);
            }
            else if (spec.Mode == MoveMode.MoveOffset)
            {
                ny = sampleDemY + spec.YOffset;
            }
            else
            {
                ny = sampleDemY;
            }

            op.NewPos = new Vector3(nx, ny, nz);
            ctx.ObjectPlans.Add(op);

            // Collect serialized waypoints for the 13 core NPCs
            if (string.Equals(spec.Group, "13_NPC_CORE", StringComparison.Ordinal))
            {
                CollectNpcWaypoints(go, spec, ctx.Terrain, ctx.WaypointPlans, ctx.Errors);
            }
        }

        if (ctx.WaypointPlans.Count != ExpectedCoreNpcPointsCount)
        {
            ctx.Errors.Add($"Очікувалося рівно {ExpectedCoreNpcPointsCount} точок NPC ядра (28 spots + 108 stops), знайдено {ctx.WaypointPlans.Count}.");
        }

        ctx.Passed = ctx.Errors.Count == 0;
        return ctx;
    }

    private static Dictionary<ulong, GameObject> ResolveAllInventoryObjects(Scene scene, List<string> errors)
    {
        var expectedById = new Dictionary<ulong, InventorySpec>(Inventory.Length);
        for (int i = 0; i < Inventory.Length; i++)
        {
            if (expectedById.ContainsKey(Inventory[i].GoId))
            {
                errors.Add($"Дубль GO ID в таблиці інвентарю: {Inventory[i].GoId}.");
            }
            else
            {
                expectedById[Inventory[i].GoId] = Inventory[i];
            }
        }

        // Fast pass: inspect Village, Farm, People direct children + root Player first;
        // if any expected ID is not yet found, scan all scene GameObjects recursively.
        var resolved = new Dictionary<ulong, GameObject>(Inventory.Length);
        GameObject[] roots = scene.GetRootGameObjects();

        for (int r = 0; r < roots.Length; r++)
        {
            GameObject root = roots[r];
            if (root == null) continue;
            string rn = root.name;
            if (rn == "Player")
            {
                TryRegisterCandidate(root, expectedById, resolved, errors);
            }
            else if (rn == "Village" || rn == "Farm" || rn == "People")
            {
                Transform pt = root.transform;
                for (int c = 0; c < pt.childCount; c++)
                {
                    TryRegisterCandidate(pt.GetChild(c).gameObject, expectedById, resolved, errors);
                }
            }
        }

        if (resolved.Count < expectedById.Count)
        {
            for (int r = 0; r < roots.Length; r++)
            {
                ScanSubtreeForExpectedIds(roots[r].transform, expectedById, resolved, errors);
            }
        }

        if (resolved.Count != ExpectedTotalInventoryCount)
        {
            int missing = 0;
            for (int i = 0; i < Inventory.Length; i++)
            {
                if (!resolved.ContainsKey(Inventory[i].GoId))
                {
                    missing++;
                    if (missing <= 15)
                    {
                        errors.Add($"Не знайдено об'єкт інвентарю: {Inventory[i].ExpectedPath} (GO:{Inventory[i].GoId}).");
                    }
                }
            }
            errors.Add($"Знайдено {resolved.Count} із {ExpectedTotalInventoryCount} обов'язкових об'єктів інвентарю (відсутніх: {missing}).");
        }

        return resolved;
    }

    private static void ScanSubtreeForExpectedIds(Transform t, Dictionary<ulong, InventorySpec> expectedById, Dictionary<ulong, GameObject> resolved, List<string> errors)
    {
        if (t == null) return;
        TryRegisterCandidate(t.gameObject, expectedById, resolved, errors);
        for (int i = 0; i < t.childCount; i++)
        {
            ScanSubtreeForExpectedIds(t.GetChild(i), expectedById, resolved, errors);
        }
    }

    private static void TryRegisterCandidate(GameObject go, Dictionary<ulong, InventorySpec> expectedById, Dictionary<ulong, GameObject> resolved, List<string> errors)
    {
        ulong id = GlobalObjectId.GetGlobalObjectIdSlow(go).targetObjectId;
        if (!expectedById.TryGetValue(id, out InventorySpec spec))
        {
            return;
        }

        if (resolved.TryGetValue(id, out GameObject existing))
        {
            if (existing != go)
            {
                errors.Add($"Виявлено дубльований targetObjectId {id} на '{GetHierarchyPath(go.transform)}' та '{GetHierarchyPath(existing.transform)}'.");
            }
            return;
        }

        string actualPath = GetHierarchyPath(go.transform);
        if (!string.Equals(actualPath, spec.ExpectedPath, StringComparison.Ordinal))
        {
            errors.Add($"Невідповідність ієрархії для GO:{id}: фактично '{actualPath}', очікувалося '{spec.ExpectedPath}'.");
            return;
        }

        resolved[id] = go;
    }

    private static PaddockEval EvaluatePaddockDynamicY(GameObject paddockGo, Terrain terrain)
    {
        var eval = new PaddockEval();
        MeshFilter mf = paddockGo.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null)
        {
            eval.Error = "MeshFilter або sharedMesh відсутній на Farm/Paddock.";
            return eval;
        }

        Mesh mesh = mf.sharedMesh;
        if (!mesh.isReadable)
        {
            eval.Error = "Меш Farm/Paddock має isReadable == false; неможливо прочитати вершини.";
            return eval;
        }

        Vector3[] verts = mesh.vertices;
        var bottomSamples = new List<float>(ExpectedPaddockBottomVertCount);
        float minT = float.PositiveInfinity;
        float maxT = float.NegativeInfinity;

        for (int i = 0; i < verts.Length; i++)
        {
            Vector3 lv = verts[i];
            if (Mathf.Abs(lv.y - PaddockBottomLocalY) > PaddockBottomLocalYTol)
            {
                continue;
            }

            // World XZ AFTER (+DeltaX, -DeltaZ) shift
            Vector3 curWorld = paddockGo.transform.TransformPoint(lv);
            float wx = curWorld.x + DeltaX;
            float wz = curWorld.z + DeltaZ;
            if (!IsInsideTerrainBounds(wx, wz))
            {
                eval.Error = $"Нижня вершина Farm/Paddock [{i}] поза межами Terrain: ({wx:F2}, {wz:F2}).";
                return eval;
            }

            float t = SampleWorldHeight(terrain, wx, wz);
            bottomSamples.Add(t);
            if (t < minT) minT = t;
            if (t > maxT) maxT = t;
        }

        if (bottomSamples.Count != ExpectedPaddockBottomVertCount)
        {
            eval.Error = $"Знайдено {bottomSamples.Count} нижніх вершин (localY≈-0.300), очікувалося рівно {ExpectedPaddockBottomVertCount}.";
            return eval;
        }

        // Exact D05A-S1 formula: Y = min(T_i) + 0.30 - 0.01
        float computedY = minT + 0.30f - PaddockSafetyEmbed;
        float meshBottomWorldY = computedY + PaddockBottomLocalY;

        int floating = 0;
        float maxPen = 0.0f;
        for (int i = 0; i < bottomSamples.Count; i++)
        {
            float diff = meshBottomWorldY - bottomSamples[i];
            if (diff > 0.0001f)
            {
                floating++;
            }
            float pen = bottomSamples[i] - meshBottomWorldY;
            if (pen > maxPen)
            {
                maxPen = pen;
            }
        }

        eval.Valid = true;
        eval.BottomVertexCount = bottomSamples.Count;
        eval.MinTerrainY = minT;
        eval.MaxTerrainY = maxT;
        eval.ComputedY = computedY;
        eval.FloatingVertexCount = floating;
        eval.MaxPenetration = maxPen;
        return eval;
    }

    private static void CollectNpcWaypoints(GameObject go, InventorySpec spec, Terrain terrain, List<NpcWaypointPlan> outList, List<string> errors)
    {
        VillagerView vv = go.GetComponent<VillagerView>();
        Stroller st = go.GetComponent<Stroller>();
        if (vv == null && st == null)
        {
            errors.Add($"NPC {spec.ExpectedPath} (GO:{spec.GoId}) не має ні VillagerView, ні Stroller.");
            return;
        }

        if (vv != null)
        {
            CollectWaypointArray(vv, "VillagerView", "spots", spec, terrain, outList, errors);
        }
        if (st != null)
        {
            CollectWaypointArray(st, "Stroller", "stops", spec, terrain, outList, errors);
        }
    }

    private static void CollectWaypointArray(Component comp, string compName, string propName, InventorySpec spec, Terrain terrain, List<NpcWaypointPlan> outList, List<string> errors)
    {
        SerializedObject so = new SerializedObject(comp);
        SerializedProperty arr = so.FindProperty(propName);
        if (arr == null || !arr.isArray)
        {
            errors.Add($"Не знайдено серіалізований масив '{propName}' на {compName} ({spec.ExpectedPath}).");
            return;
        }

        for (int i = 0; i < arr.arraySize; i++)
        {
            Vector3 oldPt = arr.GetArrayElementAtIndex(i).vector3Value;
            float nx = oldPt.x + DeltaX;
            float nz = oldPt.z + DeltaZ;
            if (!IsInsideTerrainBounds(nx, nz))
            {
                errors.Add($"Точка NPC {spec.ExpectedPath}.{propName}[{i}] поза межами Terrain: ({nx:F2}, {nz:F2}).");
                continue;
            }

            float ny = SampleWorldHeight(terrain, nx, nz);
            outList.Add(new NpcWaypointPlan
            {
                GoId = spec.GoId,
                HierarchyPath = spec.ExpectedPath,
                TargetComponent = comp,
                ComponentTypeName = compName,
                PropertyName = propName,
                Index = i,
                OldPos = oldPt,
                NewPos = new Vector3(nx, ny, nz),
                SampleDemY = ny
            });
        }
    }

    private static List<string> RunPostExecutionChecks(PlanContext ctx)
    {
        var postErrors = new List<string>();

        // 1. Verify all 9 excluded objects remained untouched at old positions
        for (int i = 0; i < ctx.ObjectPlans.Count; i++)
        {
            ObjectPlan op = ctx.ObjectPlans[i];
            if (op.Spec.Mode == MoveMode.Exclude)
            {
                if (!ApproxVec3(op.Go.transform.position, op.OldPos, PostCheckTolerance))
                {
                    postErrors.Add($"Виключений об'єкт {op.Spec.ExpectedPath} (GO:{op.Spec.GoId}) змінив позицію: {FmtVec3(op.OldPos)} -> {FmtVec3(op.Go.transform.position)}.");
                }
            }
            else
            {
                if (!ApproxVec3(op.Go.transform.position, op.NewPos, PostCheckTolerance))
                {
                    postErrors.Add($"Перенесений об'єкт {op.Spec.ExpectedPath} (GO:{op.Spec.GoId}) має позицію {FmtVec3(op.Go.transform.position)}, очікувалося {FmtVec3(op.NewPos)}.");
                }
                if (Quaternion.Angle(op.Go.transform.rotation, op.OldRot) > 0.001f)
                {
                    postErrors.Add($"Rotation змінився на {op.Spec.ExpectedPath} (GO:{op.Spec.GoId}).");
                }
                if (!ApproxVec3(op.Go.transform.localScale, op.OldScale, PostCheckTolerance))
                {
                    postErrors.Add($"Scale змінився на {op.Spec.ExpectedPath} (GO:{op.Spec.GoId}).");
                }
            }
        }

        // 2. Verify Player/Camera child localPosition unchanged
        if (!ApproxVec3(ctx.PlayerCameraTransform.localPosition, ctx.PlayerCameraLocalPosBefore, PostCheckTolerance))
        {
            postErrors.Add($"Player/Camera localPosition змінився: {FmtVec3(ctx.PlayerCameraLocalPosBefore)} -> {FmtVec3(ctx.PlayerCameraTransform.localPosition)}.");
        }

        // 3. Verify People/Omelko spots[] remained untouched
        var omelkoAfter = new List<Vector3>();
        ReadVector3Array(ctx.OmelkoVillagerView, "spots", omelkoAfter);
        if (omelkoAfter.Count != ctx.OmelkoSpotsBefore.Count)
        {
            postErrors.Add($"People/Omelko spots[] змінив розмір: {ctx.OmelkoSpotsBefore.Count} -> {omelkoAfter.Count}.");
        }
        else
        {
            for (int i = 0; i < omelkoAfter.Count; i++)
            {
                if (!ApproxVec3(omelkoAfter[i], ctx.OmelkoSpotsBefore[i], PostCheckTolerance))
                {
                    postErrors.Add($"People/Omelko spots[{i}] змінився: {FmtVec3(ctx.OmelkoSpotsBefore[i])} -> {FmtVec3(omelkoAfter[i])}.");
                }
            }
        }

        for (int i = 0; i < ctx.WaypointPlans.Count; i++)
        {
            NpcWaypointPlan wp = ctx.WaypointPlans[i];
            var so = new SerializedObject(wp.TargetComponent);
            Vector3 now = so.FindProperty(wp.PropertyName).GetArrayElementAtIndex(wp.Index).vector3Value;
            if (!ApproxVec3(now, wp.NewPos, PostCheckTolerance))
            {
                postErrors.Add($"Точка NPC {wp.HierarchyPath}.{wp.PropertyName}[{wp.Index}] не оновилась: {FmtVec3(now)} замість {FmtVec3(wp.NewPos)}.");
            }
        }

        return postErrors;
    }

    // ========================================================================
    // CSV LOGGING (OUTSIDE PROJECT: E:\Usivka3D\D05A_Logs\)
    // ========================================================================
    private static string WriteCsvLog(string modeTag, PlanContext ctx)
    {
        Directory.CreateDirectory(ExternalLogDir);
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        string filePath = Path.Combine(ExternalLogDir, $"D05A_{modeTag}_{stamp}.csv");

        var sb = new StringBuilder();
        sb.AppendLine("RowType,GoId,HierarchyPath,Group,ComponentField,OldX,OldY,OldZ,NewX,NewY,NewZ,RefDemY,SampleDemY,DemDelta,NeedsReview,Action,Note");

        for (int i = 0; i < ctx.ObjectPlans.Count; i++)
        {
            ObjectPlan op = ctx.ObjectPlans[i];
            string action = op.Spec.Mode == MoveMode.Exclude
                ? "EXCLUDED_UNCHANGED"
                : (modeTag == "Execute" ? "MOVED" : "DRY_RUN_PREVIEW");

            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "OBJECT,{0},{1},{2},Transform.position,{3:F4},{4:F4},{5:F4},{6:F4},{7:F4},{8:F4},{9:F4},{10:F4},{11:F4},{12},{13},{14}",
                op.Spec.GoId,
                CsvEscape(op.Spec.ExpectedPath),
                CsvEscape(op.Spec.Group),
                op.OldPos.x, op.OldPos.y, op.OldPos.z,
                op.NewPos.x, op.NewPos.y, op.NewPos.z,
                op.Spec.RefDemY, op.SampleDemY, op.DemDelta,
                op.Spec.NeedsReview ? "TRUE" : "FALSE",
                action,
                CsvEscape(op.RuntimeNote)));
        }

        for (int i = 0; i < ctx.WaypointPlans.Count; i++)
        {
            NpcWaypointPlan wp = ctx.WaypointPlans[i];
            string action = modeTag == "Execute" ? "WAYPOINT_MOVED" : "DRY_RUN_WAYPOINT";
            string field = $"{wp.ComponentTypeName}.{wp.PropertyName}[{wp.Index}]";

            sb.AppendLine(string.Format(
                CultureInfo.InvariantCulture,
                "NPC_WAYPOINT,{0},{1},13_NPC_CORE,{2},{3:F4},{4:F4},{5:F4},{6:F4},{7:F4},{8:F4},,{9:F4},,FALSE,{10},Synced NPC waypoint (no Bake NavMesh)",
                wp.GoId,
                CsvEscape(wp.HierarchyPath),
                CsvEscape(field),
                wp.OldPos.x, wp.OldPos.y, wp.OldPos.z,
                wp.NewPos.x, wp.NewPos.y, wp.NewPos.z,
                wp.SampleDemY,
                action));
        }

        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return filePath;
    }

    // ========================================================================
    // CONSOLE LOGGING & HELPERS
    // ========================================================================
    private static void LogSuccess(string title, PlanContext ctx, string csvPath)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== {LogPrefix} {title} ===");
        sb.AppendLine($"Сцена: {ctx.ActiveScene.path} | Terrain: {ctx.Terrain.name} (GO:{ExpectedTerrainGoId}, pos={FmtVec3(ctx.Terrain.transform.position)}, size={FmtVec3(ctx.Terrain.terrainData.size)})");
        sb.AppendLine($"Інвентар: {ctx.ObjectPlans.Count} об'єктів ({ExpectedMoveCount} переноситься, {ExpectedExcludedCount} виключено, {ExpectedNeedsReviewCount} Needs-Review)");
        sb.AppendLine($"NPC точки: {ctx.WaypointPlans.Count} (28 VillagerView.spots[] + 108 Stroller.stops[]; People/Omelko 4 spots[] не змінюються)");
        sb.AppendLine(string.Format(
            CultureInfo.InvariantCulture,
            "Farm/Paddock (GO:{0}): bottomVerts={1}, minT={2:+0.0000;-0.0000}, maxT={3:+0.0000;-0.0000}, Y={4:+0.0000;-0.0000}, floatingVerts={5}, maxPenetration={6:0.0000}m",
            PaddockGoId, ctx.Paddock.BottomVertexCount, ctx.Paddock.MinTerrainY, ctx.Paddock.MaxTerrainY,
            ctx.Paddock.ComputedY, ctx.Paddock.FloatingVertexCount, ctx.Paddock.MaxPenetration));
        sb.AppendLine($"Відхилення SampleHeight vs RefDEM (> 0.02 u): {ctx.Warnings.Count}");
        for (int i = 0; i < ctx.Warnings.Count; i++)
        {
            sb.AppendLine($"  [WARN] {ctx.Warnings[i]}");
        }
        sb.AppendLine($"CSV лог: {csvPath}");
        sb.AppendLine("==========================================================");

        if (ctx.Warnings.Count > 0)
            Debug.LogWarning(sb.ToString());
        else
            Debug.Log(sb.ToString());
    }

    private static void LogFailure(string title, PlanContext ctx)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== {LogPrefix} {title} ===");
        for (int i = 0; i < ctx.Errors.Count; i++)
        {
            sb.AppendLine($"  [FAIL] {ctx.Errors[i]}");
        }
        sb.AppendLine("==========================================================");
        Debug.LogError(sb.ToString());
    }

    private static void VerifyIdentityRootContainer(Scene scene, string rootName, List<string> errors)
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
        if (!ApproxVec3(found.transform.position, Vector3.zero, 0.001f) ||
            Quaternion.Angle(found.transform.rotation, Quaternion.identity) > 0.001f ||
            !ApproxVec3(found.transform.localScale, Vector3.one, 0.001f))
        {
            errors.Add($"Кореневий контейнер '{rootName}' не має identity Transform (0,0,0)/(0,0,0)/(1,1,1).");
        }
    }

    private static Transform FindChildByGoId(Transform parent, ulong targetGoId)
    {
        for (int i = 0; i < parent.childCount; i++)
        {
            Transform child = parent.GetChild(i);
            if (GlobalObjectId.GetGlobalObjectIdSlow(child.gameObject).targetObjectId == targetGoId)
            {
                return child;
            }
        }
        return null;
    }

    private static void ReadVector3Array(Component comp, string propName, List<Vector3> outList)
    {
        outList.Clear();
        SerializedObject so = new SerializedObject(comp);
        SerializedProperty arr = so.FindProperty(propName);
        if (arr == null || !arr.isArray) return;
        for (int i = 0; i < arr.arraySize; i++)
        {
            outList.Add(arr.GetArrayElementAtIndex(i).vector3Value);
        }
    }

    private static float SampleWorldHeight(Terrain terrain, float worldX, float worldZ)
    {
        return terrain.SampleHeight(new Vector3(worldX, 0.0f, worldZ)) + terrain.transform.position.y;
    }

    private static bool IsInsideTerrainBounds(float wx, float wz)
    {
        return wx >= TerrainMinBound && wx <= TerrainMaxBound && wz >= TerrainMinBound && wz <= TerrainMaxBound;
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
