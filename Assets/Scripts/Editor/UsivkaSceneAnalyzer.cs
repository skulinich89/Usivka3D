using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Usivka3D.Audit
{
    public class UsivkaSceneAnalyzer : EditorWindow
    {
        private enum ObjectCategory
        {
            Buildings,
            Roads,
            Infrastructure,
            Vegetation,
            Water,
            Other
        }

        private struct BoundsAccumulator
        {
            public bool HasValue;
            public Bounds Value;

            public void Add(Bounds bounds)
            {
                if (!HasValue)
                {
                    Value = bounds;
                    HasValue = true;
                }
                else
                {
                    Value.Encapsulate(bounds);
                }
            }
        }

        private class CategoryAudit
        {
            public int RendererCount;
            public BoundsAccumulator Bounds;
        }

        private class ObjectAuditEntry
        {
            public string Name;
            public string HierarchyPath;
            public string Category;
            public int RendererCount;
            public Bounds Bounds;
        }

        private class RootObjectAudit
        {
            public string Name;
            public bool ActiveSelf;
            public bool ActiveInHierarchy;
            public int DescendantCount;
            public string LayerName;
            public string Tag;
            public StaticEditorFlags StaticFlags;
        }

        private class RoadSignalEntry
        {
            public string EvidenceKind;
            public string Source;
            public string Confidence;
            public string Name;
            public string Detail;
            public string DedupeKey;
        }

        private class MissingScriptEntry
        {
            public string HierarchyPath;
            public int MissingCount;
        }

        private class ComponentTypeStats
        {
            public int InstanceCount;
            public int GameObjectCount;

            // Для Behaviour-компонентів (Camera, AudioListener, AudioSource, Animator, MonoBehaviour):
            public int EnabledCount;
            public int DisabledCount;
            public int ActiveInHierarchyCount;
            public int InactiveInHierarchyCount;

            // Для Collider:
            public int TriggerCount;
            public int NonTriggerCount;
            public readonly Dictionary<string, int> ColliderSubtypes =
                new Dictionary<string, int>();

            // Для Light:
            public readonly Dictionary<string, int> LightTypeCounts =
                new Dictionary<string, int>();
            public readonly Dictionary<string, int> LightEnabledCounts =
                new Dictionary<string, int>();
            public readonly Dictionary<string, int> LightActiveInHierarchyCounts =
                new Dictionary<string, int>();
        }

        private class SceneAudit
        {
            public string Name;
            public string Path;
            public ulong Handle;

            public int GameObjectCount;
            public int ActiveSelfCount;
            public int InactiveSelfCount;
            public int ActiveInHierarchyCount;
            public int InactiveInHierarchyCount;

            public int RendererCount;
            public int TerrainCount;

            public BoundsAccumulator SceneBounds;
            public BoundsAccumulator TerrainBounds;
            public BoundsAccumulator BuildingsBounds;
            public BoundsAccumulator InfrastructureBounds;
            public BoundsAccumulator CharactersBounds;
            public BoundsAccumulator OtherCleanBounds;

            public int CharactersRendererCount;
            public int OtherCleanRendererCount;

            public int TotalMissingScripts;
            public int ActiveCamerasInHierarchy;
            public int ActiveAudioListenersInHierarchy;

            public readonly List<MissingScriptEntry> MissingScriptEntries =
                new List<MissingScriptEntry>();

            public readonly ComponentTypeStats ColliderStats = new ComponentTypeStats();
            public readonly ComponentTypeStats LightStats = new ComponentTypeStats();
            public readonly ComponentTypeStats CameraStats = new ComponentTypeStats();
            public readonly ComponentTypeStats AudioListenerStats = new ComponentTypeStats();
            public readonly ComponentTypeStats AudioSourceStats = new ComponentTypeStats();
            public readonly ComponentTypeStats AnimatorStats = new ComponentTypeStats();
            public readonly ComponentTypeStats AnimationStats = new ComponentTypeStats();
            public readonly ComponentTypeStats RigidbodyStats = new ComponentTypeStats();
            public readonly ComponentTypeStats CharacterControllerStats = new ComponentTypeStats();
            public readonly ComponentTypeStats ParticleSystemStats = new ComponentTypeStats();
            public readonly ComponentTypeStats MonoBehaviourStats = new ComponentTypeStats();

            public readonly List<RootObjectAudit> RootObjects =
                new List<RootObjectAudit>();

            public readonly Dictionary<string, int> LayerCounts =
                new Dictionary<string, int>();

            public readonly Dictionary<string, int> TagCounts =
                new Dictionary<string, int>();

            public readonly Dictionary<StaticEditorFlags, int> StaticFlagCounts =
                new Dictionary<StaticEditorFlags, int>();

            public readonly Dictionary<ObjectCategory, CategoryAudit>
                Categories = new Dictionary<ObjectCategory, CategoryAudit>();

            public readonly List<string> TerrainReports =
                new List<string>();

            public readonly List<string> TerrainDetailedReports =
                new List<string>();

            public readonly List<string> Warnings =
                new List<string>();

            public readonly List<ObjectAuditEntry> OtherObjects =
                new List<ObjectAuditEntry>();

            public readonly List<ObjectAuditEntry> WaterBodies =
                new List<ObjectAuditEntry>();

            public readonly List<ObjectAuditEntry> WaterStructures =
                new List<ObjectAuditEntry>();

            public readonly List<RoadSignalEntry> WaterPotentialMatches =
                new List<RoadSignalEntry>();

            public readonly List<ObjectAuditEntry> RoadCandidates =
                new List<ObjectAuditEntry>();

            public readonly List<RoadSignalEntry> RoadSignals =
                new List<RoadSignalEntry>();

            private readonly HashSet<string> _seenRoadSignalKeys =
                new HashSet<string>();

            private readonly HashSet<string> _seenWaterPotentialKeys =
                new HashSet<string>();

            private readonly HashSet<string> _seenRoadCandidatePaths =
                new HashSet<string>();

            public SceneAudit()
            {
                foreach (ObjectCategory category in
                         Enum.GetValues(typeof(ObjectCategory)))
                {
                    Categories[category] = new CategoryAudit();
                }
            }

            public void AddRoadSignal(RoadSignalEntry signal)
            {
                if (signal == null)
                    return;

                if (!string.IsNullOrEmpty(signal.DedupeKey) &&
                    !_seenRoadSignalKeys.Add(signal.DedupeKey))
                {
                    return;
                }

                RoadSignals.Add(signal);
            }

            public void AddWaterPotentialMatch(RoadSignalEntry match)
            {
                if (match == null)
                    return;

                if (!string.IsNullOrEmpty(match.DedupeKey) &&
                    !_seenWaterPotentialKeys.Add(match.DedupeKey))
                {
                    return;
                }

                WaterPotentialMatches.Add(match);
            }

            public void AddRoadCandidate(ObjectAuditEntry entry)
            {
                if (entry == null)
                    return;

                if (!string.IsNullOrEmpty(entry.HierarchyPath) &&
                    !_seenRoadCandidatePaths.Add(entry.HierarchyPath))
                {
                    return;
                }

                RoadCandidates.Add(entry);
            }
        }

        private Vector2 scrollPosition;
        private string report = string.Empty;
        private bool hasReport;

        private const float RotationTolerance = 0.01f;
        private const float ScaleTolerance = 0.001f;
        private const float LargeMeshSpanThreshold = 80f;
        private const int LargeMeshVertexThreshold = 15000;
        private const float LayerUsagePresenceThreshold = 0.01f;

        private static readonly string[] RoadKeywords =
        {
            "road", "roads", "street", "path", "track",
            "asphalt", "pavement", "sidewalk", "highway",
            "lane", "spline", "gravel", "dirtroad", "dirt_road",
            "cobble", "cobblestone", "trail",
            "дорог", "вулиц", "шлях", "тротуар",
            "асфальт", "проїзд", "колія", "траса",
            "грунтов", "бруків", "стеж"
        };

        private static readonly string[] WaterBodyKeywords =
        {
            "river", "stream", "creek", "pond", "lake",
            "canal", "reservoir", "waterbody", "water_body",
            "річка", "річки", "річці", "річку", "річкою",
            "струм", "ставок", "став", "озеро", "озера",
            "канал", "водойма", "водойми"
        };

        private static readonly string[] WaterStructureKeywords =
        {
            "pier", "dock", "jetty", "well", "spring",
            "пірс", "причал", "криниця", "криниці", "джерело"
        };

        private static readonly string[] WaterGenericKeywords =
        {
            "water", "вода", "води", "воді", "воду"
        };

        private static readonly string[] CharacterKeywords =
        {
            "people", "villager", "yaryna", "taras", "vivdia",
            "hrytsko", "omelko", "onufriy", "yarema", "bohun",
            "bandit", "ataman", "player", "cow", "hare",
            "fox", "wolf", "bird", "skybird", "characterarmature",
            "люд", "селян", "персонаж", "коров", "заєц",
            "лис", "вовк", "птах", "гравець"
        };

        [MenuItem("Tools/Usivka3D/Аналіз завантажених сцен")]
        private static void OpenWindow()
        {
            UsivkaSceneAnalyzer window =
                GetWindow<UsivkaSceneAnalyzer>(
                    "Usivka Scene Analyzer");

            window.minSize = new Vector2(720, 500);
            window.Show();
        }

        private void OnGUI()
        {
            EditorGUILayout.Space(8);

            EditorGUILayout.LabelField(
                "Usivka3D — Scene Analyzer",
                EditorStyles.boldLabel);

            EditorGUILayout.HelpBox(
                "Пасивний аудит завантажених сцен. " +
                "Сцени, GameObject, компоненти та Assets " +
                "не змінюються.",
                MessageType.Info);

            EditorGUILayout.Space(5);

            if (GUILayout.Button(
                    "Запустити аудит",
                    GUILayout.Height(32)))
            {
                RunAudit();
            }

            using (new EditorGUI.DisabledScope(!hasReport))
            {
                if (GUILayout.Button("Копіювати звіт"))
                {
                    EditorGUIUtility.systemCopyBuffer = report;

                    Debug.Log(
                        "[UsivkaSceneAnalyzer] Звіт скопійовано.");
                }
            }

            EditorGUILayout.Space(8);

            if (!hasReport)
            {
                EditorGUILayout.HelpBox(
                    "Аудит ще не запускався.",
                    MessageType.None);

                return;
            }

            scrollPosition = EditorGUILayout.BeginScrollView(
                scrollPosition);

            EditorGUILayout.TextArea(
                report,
                GUILayout.ExpandHeight(true));

            EditorGUILayout.EndScrollView();
        }

        private void RunAudit()
        {
            StringBuilder output = new StringBuilder();

            output.AppendLine(
                "=== ЗВІТ ПАСИВНОГО АУДИТУ USIVKA3D ===");

            output.AppendLine(
                "Дата: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));

            output.AppendLine(
                "Unity: " + Application.unityVersion);

            output.AppendLine();

            int loadedSceneCount = 0;
            int totalGameObjects = 0;
            int totalRenderers = 0;
            int totalTerrains = 0;

            int sceneCount = SceneManager.sceneCount;

            output.AppendLine(
                "Завантажених сцен у SceneManager: " + sceneCount);

            output.AppendLine();

            for (int i = 0; i < sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);

                if (!scene.IsValid() || !scene.isLoaded)
                    continue;

                loadedSceneCount++;

                SceneAudit audit = AuditScene(scene);

                totalGameObjects += audit.GameObjectCount;
                totalRenderers += audit.RendererCount;
                totalTerrains += audit.TerrainCount;

                AppendSceneReport(output, audit);
            }

            output.AppendLine();
            output.AppendLine("=== ЗАГАЛЬНИЙ ПІДСУМОК ===");

            output.AppendLine(
                "Перевірено завантажених сцен: " + loadedSceneCount);

            output.AppendLine(
                "GameObject у перевірених ієрархіях: " +
                totalGameObjects);

            output.AppendLine(
                "Renderer компонентів: " + totalRenderers);

            output.AppendLine(
                "Terrain компонентів: " + totalTerrains);

            if (loadedSceneCount == 0)
            {
                output.AppendLine();
                output.AppendLine(
                    "ПОПЕРЕДЖЕННЯ: немає завантажених сцен для аудиту.");
            }

            report = output.ToString();
            hasReport = true;

            Repaint();

            Debug.Log(
                "[UsivkaSceneAnalyzer] Аудит завершено.\n" +
                "Сцен: " + loadedSceneCount +
                ", GameObject: " + totalGameObjects +
                ", Renderer: " + totalRenderers +
                ", Terrain: " + totalTerrains);
        }

        private SceneAudit AuditScene(Scene scene)
        {
            SceneAudit audit = new SceneAudit
            {
                Name = scene.name,
                Path = scene.path,
                Handle = scene.handle.GetRawData()
            };

            GameObject[] roots = scene.GetRootGameObjects();

            for (int rootIndex = 0;
                 rootIndex < roots.Length;
                 rootIndex++)
            {
                GameObject root = roots[rootIndex];

                if (root == null)
                    continue;

                Transform[] rootTransforms =
                    root.GetComponentsInChildren<Transform>(true);

                int descendantCount =
                    rootTransforms.Length > 0
                        ? rootTransforms.Length - 1
                        : 0;

                string rootLayerName =
                    LayerMask.LayerToName(root.layer);

                if (string.IsNullOrEmpty(rootLayerName))
                    rootLayerName = "Layer(" + root.layer + ")";

                StaticEditorFlags rootStaticFlags =
                    GameObjectUtility.GetStaticEditorFlags(root);

                audit.RootObjects.Add(new RootObjectAudit
                {
                    Name = root.name,
                    ActiveSelf = root.activeSelf,
                    ActiveInHierarchy = root.activeInHierarchy,
                    DescendantCount = descendantCount,
                    LayerName = rootLayerName,
                    Tag = root.tag,
                    StaticFlags = rootStaticFlags
                });

                for (int transformIndex = 0;
                     transformIndex < rootTransforms.Length;
                     transformIndex++)
                {
                    Transform current = rootTransforms[transformIndex];

                    if (current == null)
                        continue;

                    GameObject go = current.gameObject;

                    audit.GameObjectCount++;

                    if (go.activeSelf)
                        audit.ActiveSelfCount++;
                    else
                        audit.InactiveSelfCount++;

                    if (go.activeInHierarchy)
                        audit.ActiveInHierarchyCount++;
                    else
                        audit.InactiveInHierarchyCount++;

                    string layerName =
                        LayerMask.LayerToName(go.layer);

                    if (string.IsNullOrEmpty(layerName))
                        layerName = "Layer(" + go.layer + ")";

                    IncrementCount(audit.LayerCounts, layerName);
                    IncrementCount(audit.TagCounts, go.tag);

                    StaticEditorFlags staticFlags =
                        GameObjectUtility.GetStaticEditorFlags(go);

                    IncrementCount(audit.StaticFlagCounts, staticFlags);

                    AuditTerrain(current, audit);
                    AuditRenderers(current, audit);
                    AuditComponentsAndMissingScripts(go, current, audit);
                }
            }

            return audit;
        }

        private void AuditComponentsAndMissingScripts(
            GameObject go,
            Transform current,
            SceneAudit audit)
        {
            if (go == null)
                return;

            int missingCount =
                GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(go);

            if (missingCount > 0)
            {
                audit.TotalMissingScripts += missingCount;
                audit.MissingScriptEntries.Add(new MissingScriptEntry
                {
                    HierarchyPath = GetHierarchyPath(current),
                    MissingCount = missingCount
                });
            }

            Component[] components = go.GetComponents<Component>();
            if (components == null || components.Length == 0)
                return;

            bool objActiveInHierarchy = go.activeInHierarchy;

            bool seenCollider = false;
            bool seenLight = false;
            bool seenCamera = false;
            bool seenAudioListener = false;
            bool seenAudioSource = false;
            bool seenAnimator = false;
            bool seenAnimation = false;
            bool seenRigidbody = false;
            bool seenCharacterController = false;
            bool seenParticleSystem = false;
            bool seenMonoBehaviour = false;

            for (int i = 0; i < components.Length; i++)
            {
                Component comp = components[i];

                // Обов'язково пропускаємо null (зокрема Missing Script або знищені посилання)
                if (comp == null)
                    continue;

                if (comp is Collider col)
                {
                    audit.ColliderStats.InstanceCount++;
                    if (!seenCollider)
                    {
                        audit.ColliderStats.GameObjectCount++;
                        seenCollider = true;
                    }

                    if (col.isTrigger)
                        audit.ColliderStats.TriggerCount++;
                    else
                        audit.ColliderStats.NonTriggerCount++;

                    string subtype = col.GetType().Name;
                    IncrementCount(audit.ColliderStats.ColliderSubtypes, subtype);

                    RecordBehaviourStats(
                        audit.ColliderStats,
                        col.enabled,
                        objActiveInHierarchy);
                }
                else if (comp is Light lightComp)
                {
                    audit.LightStats.InstanceCount++;
                    if (!seenLight)
                    {
                        audit.LightStats.GameObjectCount++;
                        seenLight = true;
                    }

                    string lightTypeName = lightComp.type.ToString();
                    IncrementCount(audit.LightStats.LightTypeCounts, lightTypeName);

                    bool isEnabled = lightComp.enabled;
                    if (isEnabled)
                        IncrementCount(audit.LightStats.LightEnabledCounts, lightTypeName);

                    if (isEnabled && objActiveInHierarchy)
                        IncrementCount(audit.LightStats.LightActiveInHierarchyCounts, lightTypeName);

                    RecordBehaviourStats(
                        audit.LightStats,
                        isEnabled,
                        objActiveInHierarchy);
                }
                else if (comp is Camera camComp)
                {
                    audit.CameraStats.InstanceCount++;
                    if (!seenCamera)
                    {
                        audit.CameraStats.GameObjectCount++;
                        seenCamera = true;
                    }

                    bool isEnabled = camComp.enabled;
                    if (isEnabled && objActiveInHierarchy)
                        audit.ActiveCamerasInHierarchy++;

                    RecordBehaviourStats(
                        audit.CameraStats,
                        isEnabled,
                        objActiveInHierarchy);
                }
                else if (comp is AudioListener listenerComp)
                {
                    audit.AudioListenerStats.InstanceCount++;
                    if (!seenAudioListener)
                    {
                        audit.AudioListenerStats.GameObjectCount++;
                        seenAudioListener = true;
                    }

                    bool isEnabled = listenerComp.enabled;
                    if (isEnabled && objActiveInHierarchy)
                        audit.ActiveAudioListenersInHierarchy++;

                    RecordBehaviourStats(
                        audit.AudioListenerStats,
                        isEnabled,
                        objActiveInHierarchy);
                }
                else if (comp is AudioSource audioSourceComp)
                {
                    audit.AudioSourceStats.InstanceCount++;
                    if (!seenAudioSource)
                    {
                        audit.AudioSourceStats.GameObjectCount++;
                        seenAudioSource = true;
                    }

                    RecordBehaviourStats(
                        audit.AudioSourceStats,
                        audioSourceComp.enabled,
                        objActiveInHierarchy);
                }
                else if (comp is Animator animatorComp)
                {
                    audit.AnimatorStats.InstanceCount++;
                    if (!seenAnimator)
                    {
                        audit.AnimatorStats.GameObjectCount++;
                        seenAnimator = true;
                    }

                    RecordBehaviourStats(
                        audit.AnimatorStats,
                        animatorComp.enabled,
                        objActiveInHierarchy);
                }
                else if (comp is Animation animationComp)
                {
                    audit.AnimationStats.InstanceCount++;
                    if (!seenAnimation)
                    {
                        audit.AnimationStats.GameObjectCount++;
                        seenAnimation = true;
                    }

                    RecordBehaviourStats(
                        audit.AnimationStats,
                        animationComp.enabled,
                        objActiveInHierarchy);
                }
                else if (comp is Rigidbody)
                {
                    audit.RigidbodyStats.InstanceCount++;
                    if (!seenRigidbody)
                    {
                        audit.RigidbodyStats.GameObjectCount++;
                        seenRigidbody = true;
                    }

                    RecordNonBehaviourStats(audit.RigidbodyStats, objActiveInHierarchy);
                }
                else if (comp is CharacterController)
                {
                    audit.CharacterControllerStats.InstanceCount++;
                    if (!seenCharacterController)
                    {
                        audit.CharacterControllerStats.GameObjectCount++;
                        seenCharacterController = true;
                    }

                    RecordNonBehaviourStats(audit.CharacterControllerStats, objActiveInHierarchy);
                }
                else if (comp is ParticleSystem)
                {
                    audit.ParticleSystemStats.InstanceCount++;
                    if (!seenParticleSystem)
                    {
                        audit.ParticleSystemStats.GameObjectCount++;
                        seenParticleSystem = true;
                    }

                    RecordNonBehaviourStats(audit.ParticleSystemStats, objActiveInHierarchy);
                }
                else if (comp is MonoBehaviour mbComp)
                {
                    audit.MonoBehaviourStats.InstanceCount++;
                    if (!seenMonoBehaviour)
                    {
                        audit.MonoBehaviourStats.GameObjectCount++;
                        seenMonoBehaviour = true;
                    }

                    RecordBehaviourStats(
                        audit.MonoBehaviourStats,
                        mbComp.enabled,
                        objActiveInHierarchy);
                }
            }
        }

        private void RecordBehaviourStats(
            ComponentTypeStats stats,
            bool enabledFlag,
            bool activeInHierarchy)
        {
            if (enabledFlag)
                stats.EnabledCount++;
            else
                stats.DisabledCount++;

            if (activeInHierarchy)
                stats.ActiveInHierarchyCount++;
            else
                stats.InactiveInHierarchyCount++;
        }

        private void RecordNonBehaviourStats(
            ComponentTypeStats stats,
            bool activeInHierarchy)
        {
            if (activeInHierarchy)
                stats.ActiveInHierarchyCount++;
            else
                stats.InactiveInHierarchyCount++;
        }

        private void IncrementCount<TKey>(
            Dictionary<TKey, int> map,
            TKey key)
        {
            if (map.TryGetValue(key, out int count))
                map[key] = count + 1;
            else
                map[key] = 1;
        }

        private void AuditTerrain(
            Transform terrainTransform,
            SceneAudit audit)
        {
            Terrain terrain =
                terrainTransform.GetComponent<Terrain>();

            if (terrain == null)
                return;

            audit.TerrainCount++;

            TerrainData data = terrain.terrainData;

            StringBuilder terrainReport = new StringBuilder();

            terrainReport.AppendLine(
                "Terrain: \"" + terrain.name + "\"");

            terrainReport.AppendLine(
                "  Position: " +
                FormatVector(terrain.transform.position));

            terrainReport.AppendLine(
                "  Rotation: " +
                FormatVector(terrain.transform.rotation.eulerAngles));

            terrainReport.AppendLine(
                "  LossyScale: " +
                FormatVector(terrain.transform.lossyScale));

            if (data == null)
            {
                audit.Warnings.Add(
                    "Terrain '" + terrain.name +
                    "' не має призначеного TerrainData. " +
                    "Bounds не обчислено.");

                terrainReport.AppendLine(
                    "  TerrainData: ВІДСУТНІЙ");

                audit.TerrainReports.Add(
                    terrainReport.ToString());

                return;
            }

            Vector3 terrainSize = data.size;

            terrainReport.AppendLine(
                "  TerrainData Size: " +
                FormatVector(terrainSize));

            terrainReport.AppendLine(
                "  Heightmap Resolution: " +
                data.heightmapResolution);

            terrainReport.AppendLine(
                "  Alphamap Resolution: " +
                data.alphamapResolution);

            terrainReport.AppendLine(
                "  Base Map Resolution: " +
                data.baseMapResolution);

            terrainReport.AppendLine(
                "  Detail Resolution: " +
                data.detailResolution);

            int layerCount = data.terrainLayers != null
                ? data.terrainLayers.Length
                : 0;

            terrainReport.AppendLine(
                "  Terrain Layers: " + layerCount);

            terrainReport.AppendLine(
                "  Tree Instances: " +
                data.treeInstanceCount);

            terrainReport.AppendLine(
                "  Tree Prototypes: " +
                (data.treePrototypes != null
                    ? data.treePrototypes.Length.ToString()
                    : "0"));

            terrainReport.AppendLine(
                "  Detail Prototypes: " +
                (data.detailPrototypes != null
                    ? data.detailPrototypes.Length.ToString()
                    : "0"));

            AuditTerrainLayersForRoads(terrain, data, audit);

            if (Quaternion.Angle(
                    terrain.transform.rotation,
                    Quaternion.identity) > RotationTolerance)
            {
                audit.Warnings.Add(
                    "Terrain '" + terrain.name +
                    "' має Rotation: " +
                    FormatVector(terrain.transform.rotation.eulerAngles) +
                    ". Перевірити коректність трансформації Terrain.");
            }

            Vector3 scale = terrain.transform.lossyScale;

            if (Mathf.Abs(scale.x - 1f) > ScaleTolerance ||
                Mathf.Abs(scale.y - 1f) > ScaleTolerance ||
                Mathf.Abs(scale.z - 1f) > ScaleTolerance)
            {
                audit.Warnings.Add(
                    "Terrain '" + terrain.name +
                    "' має LossyScale: " +
                    FormatVector(scale) +
                    ". Перевірити масштаб Terrain.");
            }

            Bounds terrainBounds =
                CalculateTerrainWorldBounds(
                    terrain.transform,
                    terrainSize);

            terrainReport.AppendLine(
                "  World Bounds Center: " +
                FormatVector(terrainBounds.center));

            terrainReport.AppendLine(
                "  World Bounds Size: " +
                FormatVector(terrainBounds.size));

            terrainReport.AppendLine(
                "  World Bounds Min: " +
                FormatVector(terrainBounds.min));

            terrainReport.AppendLine(
                "  World Bounds Max: " +
                FormatVector(terrainBounds.max));

            audit.SceneBounds.Add(terrainBounds);
            audit.TerrainBounds.Add(terrainBounds);

            audit.TerrainReports.Add(
                terrainReport.ToString());

            AppendDetailedTerrainAudit(terrain, data, terrainReport, audit);
        }

        private void AppendDetailedTerrainAudit(
            Terrain terrain,
            TerrainData data,
            StringBuilder baseReport,
            SceneAudit audit)
        {
            StringBuilder detailSb = new StringBuilder();
            detailSb.Append(baseReport);

            detailSb.AppendLine(
                "  Material Template: " +
                (terrain.materialTemplate != null
                    ? terrain.materialTemplate.name
                    : "None"));

            detailSb.AppendLine(
                "  Draw Heightmap: " + terrain.drawHeightmap +
                ", Draw Instanced: " + terrain.drawInstanced +
                ", Pixel Error: " + terrain.heightmapPixelError);

            detailSb.AppendLine(
                "  Distances -> Basemap: " + terrain.basemapDistance +
                ", Detail: " + terrain.detailObjectDistance +
                ", DetailDensity: " + terrain.detailObjectDensity +
                ", Tree: " + terrain.treeDistance);

            TerrainLayer[] layers = data.terrainLayers;
            int layerCount = layers != null ? layers.Length : 0;

            float[] layerMaxWeights = layerCount > 0
                ? ComputeLayerMaxWeights(data, layerCount)
                : Array.Empty<float>();

            detailSb.AppendLine("  Terrain Layers Detail (" + layerCount + "):");

            if (layers == null || layerCount == 0)
            {
                detailSb.AppendLine("    (немає TerrainLayer)");
            }
            else
            {
                for (int i = 0; i < layerCount; i++)
                {
                    TerrainLayer layer = layers[i];
                    if (layer == null)
                    {
                        detailSb.AppendLine($"    [{i}] NULL TerrainLayer");
                        continue;
                    }

                    float maxWeight = i < layerMaxWeights.Length
                        ? layerMaxWeights[i]
                        : 0f;

                    bool used = maxWeight >= LayerUsagePresenceThreshold;

                    string diffuseName = layer.diffuseTexture != null
                        ? layer.diffuseTexture.name
                        : "None";

                    string normalName = layer.normalMapTexture != null
                        ? layer.normalMapTexture.name
                        : "None";

                    string maskName = layer.maskMapTexture != null
                        ? layer.maskMapTexture.name
                        : "None";

                    detailSb.AppendLine(
                        $"    [{i}] Name=\"{layer.name}\" | Used={used} (MaxWeight={maxWeight:F3}) | " +
                        $"TileSize=({layer.tileSize.x:F2}, {layer.tileSize.y:F2}) | " +
                        $"TileOffset=({layer.tileOffset.x:F2}, {layer.tileOffset.y:F2}) | " +
                        $"Diffuse={diffuseName}, Normal={normalName}, Mask={maskName}");
                }
            }

            ComputeHeightmapWorldExtremes(
                terrain,
                data,
                out float minNorm,
                out float maxNorm,
                out Vector3 minWorldPos,
                out Vector3 maxWorldPos,
                out int minSampleCount,
                out int maxSampleCount);

            detailSb.AppendLine(
                $"  Heightmap Full Scan: NormMin={minNorm:F5} ({minSampleCount} точок), " +
                $"NormMax={maxNorm:F5} ({maxSampleCount} точок)");

            detailSb.AppendLine(
                "  World Y Min Point (via TransformPoint): " +
                FormatVector(minWorldPos));

            detailSb.AppendLine(
                "  World Y Max Point (via TransformPoint): " +
                FormatVector(maxWorldPos));

            detailSb.AppendLine(
                BuildTerrainHeightAuditExtra(terrain, data));

            detailSb.AppendLine(
                BuildTerrainSpotAndWindowAudit(terrain, data));

            audit.TerrainDetailedReports.Add(detailSb.ToString());
        }

        private string BuildTerrainHeightAuditExtra(Terrain terrain, TerrainData data)
        {
            var sb = new StringBuilder();
            int res = data.heightmapResolution;
            float[,] hGrid = data.GetHeights(0, 0, res, res);
            Vector3 tPos = terrain.transform.position;
            Vector3 tSize = data.size;

            float ToWorldY(float norm) => tPos.y + norm * tSize.y;

            int total = res * res;
            float[] flat = new float[total];
            double sum = 0;
            int idx = 0, maxIx = 0, maxIz = 0;
            float minN = float.MaxValue, maxN = float.MinValue;

            for (int z = 0; z < res; z++)
                for (int x = 0; x < res; x++)
                {
                    float v = hGrid[z, x];
                    flat[idx++] = v;
                    sum += v;
                    if (v < minN) minN = v;
                    if (v > maxN) { maxN = v; maxIx = x; maxIz = z; }
                }

            Array.Sort(flat);
            float meanN = (float)(sum / total);
            float Pct(double p) => flat[Mathf.Clamp((int)Math.Floor(p * (total - 1)), 0, total - 1)];

            sb.AppendLine("  --- Terrain Heightmap Extended Audit ---");
            sb.AppendLine($"  Mean: norm={meanN:F5}, worldY={ToWorldY(meanN):F2}m");
            foreach (var (lbl, p) in new[] { ("P1", 0.01), ("P5", 0.05), ("P50", 0.50), ("P95", 0.95), ("P99", 0.99) })
            {
                float pv = Pct(p);
                sb.AppendLine($"  {lbl}: norm={pv:F5}, worldY={ToWorldY(pv):F2}m");
            }

            float span = Math.Max(1e-6f, maxN - minN);
            float lowThresh = minN + 0.01f * span;
            float highThresh = maxN - 0.01f * span;
            int bot1 = 0, top1 = 0, nearMin = 0, nearMax = 0;
            for (int i = 0; i < total; i++)
            {
                float v = flat[i];
                if (v <= lowThresh) bot1++;
                if (v >= highThresh) top1++;
                if (Mathf.Abs(v - minN) <= 1e-5f) nearMin++;
                if (Mathf.Abs(v - maxN) <= 1e-5f) nearMax++;
            }
            sb.AppendLine($"  Bottom1%(<=min+1%span): {bot1}, Top1%(>=max-1%span): {top1}, NearMin(<=1e-5): {nearMin}, NearMax(<=1e-5): {nearMax}");

            int[] bins = new int[20];
            for (int i = 0; i < total; i++)
            {
                int b = Mathf.Clamp((int)((flat[i] - minN) / span * 20f), 0, 19);
                bins[b]++;
            }
            for (int b = 0; b < 20; b++)
            {
                float a = minN + span * (b / 20f);
                float c = minN + span * ((b + 1) / 20f);
                sb.AppendLine($"  Bin[{b:00}] norm=[{a:F5}..{c:F5}] worldY=[{ToWorldY(a):F2}..{ToWorldY(c):F2}]: {bins[b]}");
            }

            void SamplePoint(string label, float wx, float wz)
            {
                float u = Mathf.Clamp01((wx - tPos.x) / tSize.x);
                float v = Mathf.Clamp01((wz - tPos.z) / tSize.z);
                float wy = tPos.y + data.GetInterpolatedHeight(u, v);
                Vector3 n = data.GetInterpolatedNormal(u, v).normalized;
                float slope = Vector3.Angle(n, Vector3.up);
                sb.AppendLine($"  {label}: X={wx:F2}, Z={wz:F2}, worldY={wy:F2}m, normal=({n.x:F4}, {n.y:F4}, {n.z:F4}), slope={slope:F2} deg");
            }

            float midX = tPos.x + tSize.x * 0.5f, maxX = tPos.x + tSize.x;
            float midZ = tPos.z + tSize.z * 0.5f, maxZ = tPos.z + tSize.z;
            SamplePoint("Center", midX, midZ);
            SamplePoint("Corner_MinX_MinZ", tPos.x, tPos.z);
            SamplePoint("Corner_MaxX_MinZ", maxX, tPos.z);
            SamplePoint("Corner_MinX_MaxZ", tPos.x, maxZ);
            SamplePoint("Corner_MaxX_MaxZ", maxX, maxZ);
            SamplePoint("Mid_MinZ", midX, tPos.z);
            SamplePoint("Mid_MaxZ", midX, maxZ);
            SamplePoint("Mid_MinX", tPos.x, midZ);
            SamplePoint("Mid_MaxX", maxX, midZ);
            SamplePoint("Spawn", 0f, -16f);
            SamplePoint("Camp", 265f, -272f);
            SamplePoint("PlayerHouse", -18f, -28f);
            SamplePoint("Coop", -8f, 8.5f);
            SamplePoint("Cowshed", -25f, -3f);
            foreach (float rz in new[] { 33f, 40f, 46f, 52f, 59f }) SamplePoint($"River_X110_Z{rz}", 110f, rz);

            foreach (int rad in new[] { 2, 5 })
            {
                int wSize = rad * 2 + 1;
                float wMin = float.MaxValue, wMax = float.MinValue, wSum = 0;
                int wCount = 0;
                Vector3 nSum = Vector3.zero;
                float sSum = 0;
                bool strictPeak = true;

                for (int dz = -rad; dz <= rad; dz++)
                    for (int dx = -rad; dx <= rad; dx++)
                    {
                        int x = maxIx + dx, z = maxIz + dz;
                        if (x < 0 || x >= res || z < 0 || z >= res) continue;
                        float val = hGrid[z, x];
                        wCount++;
                        wSum += val;
                        if (val < wMin) wMin = val;
                        if (val > wMax) wMax = val;
                        if ((dx != 0 || dz != 0) && val >= maxN) strictPeak = false;

                        float u = x / (float)(res - 1);
                        float v = z / (float)(res - 1);
                        Vector3 n = data.GetInterpolatedNormal(u, v).normalized;
                        nSum += n;
                        sSum += Vector3.Angle(n, Vector3.up);
                    }
                Vector3 avgN = wCount > 0 ? (nSum / wCount).normalized : Vector3.up;
                sb.AppendLine($"  MaxWindow_{wSize}x{wSize} (idx={maxIx},{maxIz}): count={wCount}, strictPeak={strictPeak}, " +
                              $"minNorm={wMin:F5}({ToWorldY(wMin):F2}m), maxNorm={wMax:F5}({ToWorldY(wMax):F2}m), " +
                              $"meanNorm={(wSum / Math.Max(1, wCount)):F5}, avgNormal=({avgN.x:F4},{avgN.y:F4},{avgN.z:F4}), avgSlope={(sSum / Math.Max(1, wCount)):F2} deg");
            }

            return sb.ToString();
        }

        private string BuildTerrainSpotAndWindowAudit(Terrain terrain, TerrainData data)
        {
            var sb = new StringBuilder();
            int res = data.heightmapResolution;
            int denom = Math.Max(1, res - 1);
            float[,] hGrid = data.GetHeights(0, 0, res, res);
            Vector3 tPos = terrain.transform.position;
            Vector3 tSize = data.size;

            float NormToLocalY(float norm) => norm * tSize.y;
            float NormToWorldY(float norm) => tPos.y + norm * tSize.y;
            float IdxToWorldX(int ix) => tPos.x + (ix / (float)denom) * tSize.x;
            float IdxToWorldZ(int iz) => tPos.z + (iz / (float)denom) * tSize.z;

            int WorldToNearestIdxX(float wx) =>
                Mathf.Clamp(Mathf.RoundToInt(((wx - tPos.x) / tSize.x) * denom), 0, res - 1);
            int WorldToNearestIdxZ(float wz) =>
                Mathf.Clamp(Mathf.RoundToInt(((wz - tPos.z) / tSize.z) * denom), 0, res - 1);

            sb.AppendLine("  --- Terrain Spot & Window Audit (Read-Only) ---");
            sb.AppendLine(
                $"  GridOrientation: GetHeights[zIdx, xIdx] (first=Z, second=X), res={res}x{res}, " +
                $"stepX={tSize.x / denom:F6}m, stepZ={tSize.z / denom:F6}m");

            void DumpWindow(string tag, int centerIx, int centerIz, int radius, bool dumpRowsCols = false)
            {
                int wSize = radius * 2 + 1;
                float minN = float.MaxValue, maxN = float.MinValue;
                double sumN = 0;
                int count = 0;
                var nodeLines = new List<string>();

                for (int dz = -radius; dz <= radius; dz++)
                {
                    int iz = centerIz + dz;
                    var rowItems = new List<string>();
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        int ix = centerIx + dx;
                        if (ix < 0 || ix >= res || iz < 0 || iz >= res)
                        {
                            rowItems.Add($"({ix},{iz})=OOB");
                            continue;
                        }

                        float nVal = hGrid[iz, ix];
                        float wY = NormToWorldY(nVal);
                        count++;
                        sumN += nVal;
                        if (nVal < minN) minN = nVal;
                        if (nVal > maxN) maxN = nVal;

                        nodeLines.Add(
                            $"      node[z={iz},x={ix}] world=({IdxToWorldX(ix):F2},{IdxToWorldZ(iz):F2}) " +
                            $"norm={nVal:F5} localY={NormToLocalY(nVal):F2}m worldY={wY:F2}m");
                        rowItems.Add($"x{ix}={nVal:F5}({wY:F2}m)");
                    }
                    if (dumpRowsCols)
                    {
                        bool isEdgeRow = (dz == -radius || dz == radius);
                        sb.AppendLine(
                            $"    Row[dz={dz:+0;-0;0}, iz={iz}, z={IdxToWorldZ(iz):F2}, edge={isEdgeRow}]: " +
                            string.Join(" | ", rowItems));
                    }
                }

                float deltaNorm = count > 0 ? (maxN - minN) : 0f;
                float deltaWorldY = NormToWorldY(maxN) - NormToWorldY(minN);
                float meanN = count > 0 ? (float)(sumN / count) : 0f;

                sb.AppendLine(
                    $"  {tag} Win_{wSize}x{wSize} around idx=({centerIx},{centerIz}) " +
                    $"worldCenter=({IdxToWorldX(centerIx):F2},{IdxToWorldZ(centerIz):F2}): " +
                    $"inBounds={count}/{wSize * wSize}, minNorm={minN:F5}({NormToWorldY(minN):F2}m), " +
                    $"maxNorm={maxN:F5}({NormToWorldY(maxN):F2}m), meanNorm={meanN:F5}({NormToWorldY(meanN):F2}m), " +
                    $"spanNorm={deltaNorm:F5}, spanWorldY={deltaWorldY:F3}m");

                foreach (var nl in nodeLines)
                    sb.AppendLine(nl);
            }

            void AuditSpot(string name, float wx, float wz)
            {
                float u = Mathf.Clamp01((wx - tPos.x) / tSize.x);
                float v = Mathf.Clamp01((wz - tPos.z) / tSize.z);
                float interpLocalY = data.GetInterpolatedHeight(u, v);
                float interpNorm = tSize.y > 0f ? (interpLocalY / tSize.y) : 0f;
                float interpWorldY = tPos.y + interpLocalY;
                Vector3 nrm = data.GetInterpolatedNormal(u, v).normalized;
                float slopeDeg = Vector3.Angle(nrm, Vector3.up);

                int nix = WorldToNearestIdxX(wx);
                int niz = WorldToNearestIdxZ(wz);
                float nodeNorm = hGrid[niz, nix];

                sb.AppendLine(
                    $"  Spot \"{name}\": target=({wx:F2},{wz:F2}) u={u:F6} v={v:F6} " +
                    $"interpNorm={interpNorm:F5} interpLocalY={interpLocalY:F3}m interpWorldY={interpWorldY:F3}m " +
                    $"nearestIdx=({nix},{niz}) nearestWorld=({IdxToWorldX(nix):F2},{IdxToWorldZ(niz):F2}) " +
                    $"nearestNorm={nodeNorm:F5} nearestLocalY={NormToLocalY(nodeNorm):F3}m nearestWorldY={NormToWorldY(nodeNorm):F3}m " +
                    $"normal=({nrm.x:F4},{nrm.y:F4},{nrm.z:F4}) slope={slopeDeg:F2}deg");

                DumpWindow($"{name}_3x3", nix, niz, 1, dumpRowsCols: false);
                DumpWindow($"{name}_5x5", nix, niz, 2, dumpRowsCols: false);
            }

            foreach (var (lbl, x, z) in new[]
            {
                ("Spawn", 0f, -16f),
                ("Camp", 265f, -272f),
                ("PlayerHouse", -18f, -28f),
                ("Coop", -8f, 8.5f),
                ("Cowshed", -25f, -3f),
                ("River_110_46", 110f, 46f),
                ("MinPoint_approx", -190.94f, 41.02f),
                ("MaxPoint_approx", 470f, 205.55f),
            })
            {
                AuditSpot(lbl, x, z);
            }

            int maxIx = 0, maxIz = 0;
            float maxN = float.MinValue;
            for (int z = 0; z < res; z++)
                for (int x = 0; x < res; x++)
                {
                    if (hGrid[z, x] > maxN) { maxN = hGrid[z, x]; maxIx = x; maxIz = z; }
                }
            sb.AppendLine(
                $"  ExactMaxNode: idx=({maxIx},{maxIz}) world=({IdxToWorldX(maxIx):F2},{IdxToWorldZ(maxIz):F2}) " +
                $"norm={maxN:F5} localY={NormToLocalY(maxN):F3}m worldY={NormToWorldY(maxN):F3}m");
            DumpWindow("ExactMax_5x5", maxIx, maxIz, 2, dumpRowsCols: true);

            return sb.ToString();
        }

        private void ComputeHeightmapWorldExtremes(
            Terrain terrain,
            TerrainData data,
            out float minNorm,
            out float maxNorm,
            out Vector3 minWorldPos,
            out Vector3 maxWorldPos,
            out int minSampleCount,
            out int maxSampleCount)
        {
            int res = data.heightmapResolution;
            float[,] heights = data.GetHeights(0, 0, res, res);
            Vector3 terrainSize = data.size;
            Transform t = terrain.transform;

            minNorm = float.MaxValue;
            maxNorm = float.MinValue;
            minWorldPos = Vector3.zero;
            maxWorldPos = Vector3.zero;
            minSampleCount = 0;
            maxSampleCount = 0;

            float denom = Mathf.Max(1, res - 1);

            for (int zIdx = 0; zIdx < res; zIdx++)
            {
                float zNorm = zIdx / denom;
                float localZ = zNorm * terrainSize.z;

                for (int xIdx = 0; xIdx < res; xIdx++)
                {
                    float h = heights[zIdx, xIdx];
                    float xNorm = xIdx / denom;
                    float localX = xNorm * terrainSize.x;
                    float localY = h * terrainSize.y;

                    if (h < minNorm)
                    {
                        minNorm = h;
                        minSampleCount = 1;
                        minWorldPos = t.TransformPoint(
                            new Vector3(localX, localY, localZ));
                    }
                    else if (Mathf.Approximately(h, minNorm))
                    {
                        minSampleCount++;
                    }

                    if (h > maxNorm)
                    {
                        maxNorm = h;
                        maxSampleCount = 1;
                        maxWorldPos = t.TransformPoint(
                            new Vector3(localX, localY, localZ));
                    }
                    else if (Mathf.Approximately(h, maxNorm))
                    {
                        maxSampleCount++;
                    }
                }
            }
        }

        private void AuditTerrainLayersForRoads(
            Terrain terrain,
            TerrainData data,
            SceneAudit audit)
        {
            TerrainLayer[] layers = data.terrainLayers;
            if (layers == null || layers.Length == 0)
                return;

            float[] layerMaxWeights =
                ComputeLayerMaxWeights(data, layers.Length);

            for (int i = 0; i < layers.Length; i++)
            {
                TerrainLayer layer = layers[i];
                if (layer == null)
                    continue;

                string layerNameLower =
                    (layer.name ?? string.Empty).ToLowerInvariant();

                bool nameMatchesRoad = ContainsAny(layerNameLower, RoadKeywords);
                float maxWeight = i < layerMaxWeights.Length
                    ? layerMaxWeights[i]
                    : 0f;

                bool isUsedOnTerrain = maxWeight >= LayerUsagePresenceThreshold;

                if (nameMatchesRoad)
                {
                    audit.AddRoadSignal(new RoadSignalEntry
                    {
                        EvidenceKind = isUsedOnTerrain
                            ? "TerrainLayerNameAndUsed"
                            : "TerrainLayerNameOnly",
                        Source = "TerrainLayer",
                        Confidence = isUsedOnTerrain ? "Medium" : "Low",
                        Name = layer.name,
                        Detail = string.Format(
                            "Terrain: {0}, Index: {1}, MaxAlphamapWeight: {2:F3}, TileSize: ({3:F2}, {4:F2})",
                            terrain.name,
                            i,
                            maxWeight,
                            layer.tileSize.x,
                            layer.tileSize.y),
                        DedupeKey =
                            $"TerrainLayer|{terrain.name}|{i}|{layer.name}|{isUsedOnTerrain}"
                    });
                }
            }
        }

        private float[] ComputeLayerMaxWeights(
            TerrainData data,
            int expectedLayerCount)
        {
            float[] maxWeights = new float[expectedLayerCount];

            int alphaWidth = data.alphamapWidth;
            int alphaHeight = data.alphamapHeight;
            int alphaLayers = data.alphamapLayers;

            if (alphaWidth <= 0 || alphaHeight <= 0 || alphaLayers <= 0)
                return maxWeights;

            int countToInspect = Mathf.Min(expectedLayerCount, alphaLayers);
            float[,,] maps = data.GetAlphamaps(0, 0, alphaWidth, alphaHeight);

            for (int y = 0; y < alphaHeight; y++)
            {
                for (int x = 0; x < alphaWidth; x++)
                {
                    for (int l = 0; l < countToInspect; l++)
                    {
                        float w = maps[y, x, l];
                        if (w > maxWeights[l])
                            maxWeights[l] = w;
                    }
                }
            }

            return maxWeights;
        }

        private Bounds CalculateTerrainWorldBounds(
            Transform terrainTransform,
            Vector3 size)
        {
            Vector3[] localCorners = new Vector3[8]
            {
                new Vector3(0f,     0f,     0f),
                new Vector3(size.x, 0f,     0f),
                new Vector3(0f,     size.y, 0f),
                new Vector3(0f,     0f,     size.z),
                new Vector3(size.x, size.y, 0f),
                new Vector3(size.x, 0f,     size.z),
                new Vector3(0f,     size.y, size.z),
                new Vector3(size.x, size.y, size.z)
            };

            Vector3 min = new Vector3(
                float.MaxValue,
                float.MaxValue,
                float.MaxValue);

            Vector3 max = new Vector3(
                float.MinValue,
                float.MinValue,
                float.MinValue);

            for (int i = 0; i < localCorners.Length; i++)
            {
                Vector3 worldPoint =
                    terrainTransform.TransformPoint(localCorners[i]);

                min = Vector3.Min(min, worldPoint);
                max = Vector3.Max(max, worldPoint);
            }

            Bounds result = new Bounds();
            result.SetMinMax(min, max);

            return result;
        }

        private void AuditRenderers(
            Transform current,
            SceneAudit audit)
        {
            // Terrain обліковується окремо.
            if (current.GetComponent<Terrain>() != null)
                return;

            Renderer[] renderers =
                current.GetComponents<Renderer>();

            if (renderers == null || renderers.Length == 0)
                return;

            string hierarchyPath =
                GetHierarchyPath(current);

            ObjectCategory category =
                ClassifyObject(hierarchyPath, renderers, out int waterGroup);

            CategoryAudit categoryAudit =
                audit.Categories[category];

            BoundsAccumulator objectBounds =
                new BoundsAccumulator();

            int validRendererCount = 0;

            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];

                if (renderer == null)
                    continue;

                Bounds bounds = renderer.bounds;

                if (!IsValidBounds(bounds))
                {
                    audit.Warnings.Add(
                        "Некоректні Renderer Bounds: " +
                        hierarchyPath);

                    continue;
                }

                validRendererCount++;

                audit.RendererCount++;
                categoryAudit.RendererCount++;

                audit.SceneBounds.Add(bounds);
                categoryAudit.Bounds.Add(bounds);

                objectBounds.Add(bounds);

                InspectRendererRoadSignals(
                    current,
                    hierarchyPath,
                    renderer,
                    bounds,
                    audit);

                InspectRendererWaterPotentialMatches(
                    hierarchyPath,
                    renderer,
                    audit);
            }

            InspectObjectComponentRoadSignals(
                current,
                hierarchyPath,
                audit);

            if (validRendererCount == 0 ||
                !objectBounds.HasValue)
                return;

            ObjectAuditEntry entry = new ObjectAuditEntry
            {
                Name = current.name,
                HierarchyPath = hierarchyPath,
                Category = category.ToString(),
                RendererCount = validRendererCount,
                Bounds = objectBounds.Value
            };

            if (category == ObjectCategory.Buildings)
            {
                audit.BuildingsBounds.Add(objectBounds.Value);
            }
            else if (category == ObjectCategory.Infrastructure)
            {
                audit.InfrastructureBounds.Add(objectBounds.Value);
            }
            else if (category == ObjectCategory.Water)
            {
                if (waterGroup == 1)
                    audit.WaterBodies.Add(entry);
                else if (waterGroup == 2)
                    audit.WaterStructures.Add(entry);
                else
                    audit.OtherObjects.Add(entry);
            }
            else if (category == ObjectCategory.Other)
            {
                if (IsCharacterOrCreatureObject(current, hierarchyPath))
                {
                    audit.CharactersBounds.Add(objectBounds.Value);
                    audit.CharactersRendererCount += validRendererCount;
                }
                else
                {
                    audit.OtherCleanBounds.Add(objectBounds.Value);
                    audit.OtherCleanRendererCount += validRendererCount;
                }

                audit.OtherObjects.Add(entry);
            }

            if (IsRoadNameCandidate(hierarchyPath))
            {
                audit.AddRoadCandidate(entry);

                audit.AddRoadSignal(new RoadSignalEntry
                {
                    EvidenceKind = "NameMatch",
                    Source = "HierarchyPath",
                    Confidence = "Low",
                    Name = current.name,
                    Detail = "Path: " + hierarchyPath,
                    DedupeKey = "NameMatch|" + hierarchyPath
                });
            }
        }

        private bool IsCharacterOrCreatureObject(
            Transform current,
            string hierarchyPath)
        {
            if (current.GetComponentInParent<Animator>() != null)
                return true;

            return ContainsAny(
                hierarchyPath.ToLowerInvariant(),
                CharacterKeywords);
        }

        private void InspectRendererWaterPotentialMatches(
            string hierarchyPath,
            Renderer renderer,
            SceneAudit audit)
        {
            string pathLower = hierarchyPath.ToLowerInvariant();
            bool isExplicitWaterBodyOrStructure =
                ContainsWaterKeyword(pathLower, WaterBodyKeywords) ||
                ContainsWaterKeyword(pathLower, WaterStructureKeywords);

            if (isExplicitWaterBodyOrStructure)
                return;

            if (ContainsWaterKeyword(pathLower, WaterGenericKeywords))
            {
                audit.AddWaterPotentialMatch(new RoadSignalEntry
                {
                    EvidenceKind = "PotentialWaterNameMatch",
                    Source = "HierarchyPath",
                    Confidence = "Low",
                    Name = renderer.gameObject.name,
                    Detail = "Path: " + hierarchyPath,
                    DedupeKey = "WaterPotPath|" + hierarchyPath
                });
            }

            Material[] mats = renderer.sharedMaterials;
            if (mats == null)
                return;

            for (int m = 0; m < mats.Length; m++)
            {
                Material mat = mats[m];
                if (mat == null)
                    continue;

                string matName = mat.name ?? string.Empty;
                string matLower = matName.ToLowerInvariant();
                if (ContainsWaterKeyword(matLower, WaterBodyKeywords) ||
                    ContainsWaterKeyword(matLower, WaterStructureKeywords) ||
                    ContainsWaterKeyword(matLower, WaterGenericKeywords))
                {
                    audit.AddWaterPotentialMatch(new RoadSignalEntry
                    {
                        EvidenceKind = "PotentialWaterMaterialMatch",
                        Source = "Material",
                        Confidence = "Low",
                        Name = matName,
                        Detail = "Object: " + hierarchyPath,
                        DedupeKey = $"WaterPotMat|{hierarchyPath}|{matName}"
                    });
                }

                string[] propNames = mat.GetTexturePropertyNames();
                if (propNames == null)
                    continue;

                for (int p = 0; p < propNames.Length; p++)
                {
                    Texture tex = mat.GetTexture(propNames[p]);
                    if (tex == null)
                        continue;

                    string texName = tex.name ?? string.Empty;
                    string texLower = texName.ToLowerInvariant();
                    if (ContainsWaterKeyword(texLower, WaterBodyKeywords) ||
                        ContainsWaterKeyword(texLower, WaterStructureKeywords) ||
                        ContainsWaterKeyword(texLower, WaterGenericKeywords))
                    {
                        audit.AddWaterPotentialMatch(new RoadSignalEntry
                        {
                            EvidenceKind = "PotentialWaterTextureMatch",
                            Source = "MaterialTextureProperty",
                            Confidence = "Low",
                            Name = texName,
                            Detail =
                                $"Object: {hierarchyPath}, Mat: {matName}, Prop: {propNames[p]}",
                            DedupeKey =
                                $"WaterPotTex|{hierarchyPath}|{matName}|{propNames[p]}|{texName}"
                        });
                    }
                }
            }
        }

        private void InspectRendererRoadSignals(
            Transform current,
            string hierarchyPath,
            Renderer renderer,
            Bounds bounds,
            SceneAudit audit)
        {
            string pathLower = hierarchyPath.ToLowerInvariant();
            bool pathMatchesRoad = ContainsAny(pathLower, RoadKeywords);

            Material[] sharedMaterials = renderer.sharedMaterials;
            if (sharedMaterials != null)
            {
                for (int m = 0; m < sharedMaterials.Length; m++)
                {
                    Material mat = sharedMaterials[m];
                    if (mat == null)
                        continue;

                    string matName = mat.name ?? string.Empty;
                    bool matMatchesRoad =
                        ContainsAny(matName.ToLowerInvariant(), RoadKeywords);

                    if (matMatchesRoad)
                    {
                        audit.AddRoadSignal(new RoadSignalEntry
                        {
                            EvidenceKind = "MaterialNameMatch",
                            Source = "Material",
                            Confidence = pathMatchesRoad ? "Medium" : "Low",
                            Name = matName,
                            Detail =
                                $"Object: {hierarchyPath}, Shader: {mat.shader?.name ?? "None"}",
                            DedupeKey = $"MatName|{hierarchyPath}|{matName}"
                        });
                    }

                    string[] texPropertyNames = mat.GetTexturePropertyNames();
                    if (texPropertyNames != null)
                    {
                        for (int p = 0; p < texPropertyNames.Length; p++)
                        {
                            string propName = texPropertyNames[p];
                            Texture tex = mat.GetTexture(propName);
                            if (tex == null)
                                continue;

                            string texName = tex.name ?? string.Empty;
                            bool texMatchesRoad =
                                ContainsAny(texName.ToLowerInvariant(), RoadKeywords);

                            if (texMatchesRoad)
                            {
                                audit.AddRoadSignal(new RoadSignalEntry
                                {
                                    EvidenceKind = "MaterialTexturePropertyMatch",
                                    Source = "MaterialTextureProperty",
                                    Confidence = pathMatchesRoad ? "Medium" : "Low",
                                    Name = texName,
                                    Detail =
                                        $"Object: {hierarchyPath}, Mat: {matName}, Prop: {propName}",
                                    DedupeKey =
                                        $"MatTex|{hierarchyPath}|{matName}|{propName}|{texName}"
                                });
                            }
                        }
                    }
                }
            }

            if (renderer is MeshRenderer)
            {
                MeshFilter mf = current.GetComponent<MeshFilter>();
                Mesh mesh = mf != null ? mf.sharedMesh : null;

                float maxHorizontalSpan = Mathf.Max(bounds.size.x, bounds.size.z);
                int vertexCount = mesh != null ? mesh.vertexCount : 0;

                bool isLargeSpan = maxHorizontalSpan >= LargeMeshSpanThreshold;
                bool isHighVertex = vertexCount >= LargeMeshVertexThreshold;

                if (isLargeSpan || isHighVertex)
                {
                    audit.AddRoadSignal(new RoadSignalEntry
                    {
                        EvidenceKind = "LargeOrCombinedMeshCandidate",
                        Source = "MeshFilter",
                        Confidence = pathMatchesRoad ? "Medium" : "Low",
                        Name = mesh != null && !string.IsNullOrEmpty(mesh.name)
                            ? mesh.name
                            : current.name,
                        Detail = string.Format(
                            "Object: {0}, BoundsSize: {1}, Vertices: {2} (потенційний кандидат, не авто-дорога)",
                            hierarchyPath,
                            FormatVector(bounds.size),
                            vertexCount),
                        DedupeKey =
                            $"LargeMesh|{hierarchyPath}|{vertexCount}|{Mathf.RoundToInt(maxHorizontalSpan)}"
                    });
                }
            }
        }

        private void InspectObjectComponentRoadSignals(
            Transform current,
            string hierarchyPath,
            SceneAudit audit)
        {
            if (current.GetComponent<LineRenderer>() != null)
            {
                audit.AddRoadSignal(new RoadSignalEntry
                {
                    EvidenceKind = "ComponentLineRenderer",
                    Source = "Component",
                    Confidence = "Low",
                    Name = current.name,
                    Detail = "LineRenderer на об'єкті: " + hierarchyPath,
                    DedupeKey = "CompLine|" + hierarchyPath
                });
            }

            Component[] components = current.GetComponents<Component>();
            if (components == null)
                return;

            for (int i = 0; i < components.Length; i++)
            {
                Component comp = components[i];
                if (comp == null)
                    continue;

                string typeName = comp.GetType().FullName ?? string.Empty;
                string typeLower = typeName.ToLowerInvariant();

                if (typeLower.Contains("spline") || typeLower.Contains("decal"))
                {
                    audit.AddRoadSignal(new RoadSignalEntry
                    {
                        EvidenceKind = "ComponentSplineOrDecal",
                        Source = "Component",
                        Confidence = "Medium",
                        Name = comp.GetType().Name,
                        Detail = $"Object: {hierarchyPath}, Type: {typeName}",
                        DedupeKey = $"CompSpecial|{hierarchyPath}|{typeName}"
                    });
                }
            }
        }

        private bool IsRoadNameCandidate(string hierarchyPath)
        {
            string value =
                hierarchyPath.ToLowerInvariant();

            return ContainsAny(value, RoadKeywords);
        }

        private bool ContainsWaterKeyword(string value, string[] keywords)
        {
            if (string.IsNullOrEmpty(value) || keywords == null)
                return false;

            for (int i = 0; i < keywords.Length; i++)
            {
                string kw = keywords[i];
                if (string.IsNullOrEmpty(kw))
                    continue;

                int index = 0;
                while ((index = value.IndexOf(kw, index, StringComparison.Ordinal)) >= 0)
                {
                    int end = index + kw.Length;

                    bool leftOk = index == 0 || !char.IsLetterOrDigit(value[index - 1]);
                    bool rightOk = end >= value.Length || !char.IsLetterOrDigit(value[end]);

                    if (leftOk && rightOk)
                        return true;

                    index = end;
                }
            }

            return false;
        }

        private int ClassifyWaterGroup(
            string hierarchyPath,
            Renderer[] renderers)
        {
            string pathLower = hierarchyPath.ToLowerInvariant();

            if (ContainsWaterKeyword(pathLower, WaterBodyKeywords))
                return 1; // Водойми (річка, ставок, озеро тощо)

            if (ContainsWaterKeyword(pathLower, WaterStructureKeywords))
                return 2; // Водні споруди та об'єкти (пірс, криниця тощо)

            if (renderers != null)
            {
                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer r = renderers[i];
                    if (r == null || r.sharedMaterials == null)
                        continue;

                    for (int m = 0; m < r.sharedMaterials.Length; m++)
                    {
                        Material mat = r.sharedMaterials[m];
                        if (mat == null)
                            continue;

                        string matLower = (mat.name ?? string.Empty).ToLowerInvariant();
                        if (ContainsWaterKeyword(matLower, WaterBodyKeywords))
                            return 1;

                        if (ContainsWaterKeyword(matLower, WaterStructureKeywords))
                            return 2;
                    }
                }
            }

            return 0; // Не пряма водойма/водна споруда (потенційні збіги йдуть окремо)
        }

        private ObjectCategory ClassifyObject(
            string hierarchyPath,
            Renderer[] renderers,
            out int waterGroup)
        {
            waterGroup = ClassifyWaterGroup(hierarchyPath, renderers);
            if (waterGroup == 1 || waterGroup == 2)
            {
                return ObjectCategory.Water;
            }

            string value =
                hierarchyPath.ToLowerInvariant();

            if (ContainsAny(value,
                    "bridge", "dam", "utility", "power",
                    "pipeline", "cable", "busstop", "bus_stop",
                    "station", "fence", "lamp",
                    "міст", "дамб", "зупин", "електр",
                    "опор", "огорож", "ліхтар", "знак"))
            {
                return ObjectCategory.Infrastructure;
            }

            if (ContainsAny(value,
                    "road", "street", "path", "track",
                    "highway", "asphalt", "dirtroad",
                    "дорог", "вулиц", "шлях", "траса",
                    "проїзд", "асфальт"))
            {
                return ObjectCategory.Roads;
            }

            if (ContainsAny(value,
                    "tree", "vegetation", "grass", "bush",
                    "plant", "forest", "flower",
                    "дерев", "рослин", "трава",
                    "кущ", "ліс", "квіт"))
            {
                return ObjectCategory.Vegetation;
            }

            if (ContainsAny(value,
                    "building", "house", "home", "shop",
                    "school", "church", "barn", "shed",
                    "farm", "warehouse", "hospital",
                    "буд", "хата", "оселя", "магаз",
                    "школ", "церк", "сарай", "ферм",
                    "садиб", "лікарн"))
            {
                return ObjectCategory.Buildings;
            }

            return ObjectCategory.Other;
        }

        private bool ContainsAny(
            string value,
            params string[] keywords)
        {
            for (int i = 0; i < keywords.Length; i++)
            {
                if (value.Contains(keywords[i]))
                    return true;
            }

            return false;
        }

        private string GetHierarchyPath(Transform current)
        {
            Stack<string> names = new Stack<string>();

            Transform node = current;

            while (node != null)
            {
                names.Push(node.name);
                node = node.parent;
            }

            return string.Join("/", names.ToArray());
        }

        private bool IsValidBounds(Bounds bounds)
        {
            return IsFinite(bounds.center.x) &&
                   IsFinite(bounds.center.y) &&
                   IsFinite(bounds.center.z) &&
                   IsFinite(bounds.size.x) &&
                   IsFinite(bounds.size.y) &&
                   IsFinite(bounds.size.z);
        }

        private bool IsFinite(float value)
        {
            return !float.IsNaN(value) &&
                   !float.IsInfinity(value);
        }

        private string FormatVector(Vector3 value)
        {
            return string.Format(
                "({0:F2}, {1:F2}, {2:F2})",
                value.x,
                value.y,
                value.z);
        }

        private void AppendSceneReport(
            StringBuilder output,
            SceneAudit audit)
        {
            output.AppendLine(
                "==================================================");

            output.AppendLine(
                "SCENE: \"" + audit.Name + "\"");

            output.AppendLine(
                "Scene Handle: " + audit.Handle);

            output.AppendLine(
                "Scene Path: " +
                (string.IsNullOrEmpty(audit.Path)
                    ? "(не збережена)"
                    : audit.Path));

            output.AppendLine(
                "GameObject Count: " +
                audit.GameObjectCount);

            output.AppendLine(
                "Renderer Count: " +
                audit.RendererCount);

            output.AppendLine(
                "Terrain Count: " +
                audit.TerrainCount);

            output.AppendLine();
            output.AppendLine("--- HIERARCHY & FLAGS ---");

            output.AppendLine(
                $"ActiveSelf: {audit.ActiveSelfCount}, InactiveSelf: {audit.InactiveSelfCount}");

            output.AppendLine(
                $"ActiveInHierarchy: {audit.ActiveInHierarchyCount}, InactiveInHierarchy: {audit.InactiveInHierarchyCount}");

            output.AppendLine(
                "Root Objects (" + audit.RootObjects.Count + "):");

            foreach (RootObjectAudit root in audit.RootObjects)
            {
                output.AppendLine(
                    $"  - {root.Name} | Descendants: {root.DescendantCount} | " +
                    $"ActiveSelf: {root.ActiveSelf} | ActiveInHierarchy: {root.ActiveInHierarchy} | " +
                    $"Layer: {root.LayerName} | Tag: {root.Tag} | Static: {root.StaticFlags}");
            }

            output.AppendLine("Layers:");
            foreach (var kvp in audit.LayerCounts)
            {
                output.AppendLine($"  {kvp.Key}: {kvp.Value}");
            }

            output.AppendLine("Tags:");
            foreach (var kvp in audit.TagCounts)
            {
                output.AppendLine($"  {kvp.Key}: {kvp.Value}");
            }

            output.AppendLine("StaticEditorFlags:");
            foreach (var kvp in audit.StaticFlagCounts)
            {
                output.AppendLine($"  {kvp.Key}: {kvp.Value}");
            }

            output.AppendLine();
            output.AppendLine("--- TERRAIN AUDIT ---");

            if (audit.TerrainDetailedReports.Count == 0)
            {
                output.AppendLine(
                    "Terrain у цій сцені не знайдено.");
            }
            else
            {
                foreach (string terrainReport
                         in audit.TerrainDetailedReports)
                {
                    output.Append(terrainReport);
                    output.AppendLine();
                }
            }

            output.AppendLine(
                "--- OVERALL SCENE BOUNDS ---");

            if (audit.SceneBounds.HasValue)
            {
                AppendBoundsReport(
                    output,
                    audit.SceneBounds.Value);
            }
            else
            {
                output.AppendLine(
                    "Bounds не визначені: немає придатних Terrain або Renderer.");
            }

            output.AppendLine();
            output.AppendLine("--- SEPARATED BOUNDS & SETTLEMENT BOUNDARY NOTE ---");

            AppendNamedBounds(output, "Terrain World Bounds", audit.TerrainBounds);
            AppendNamedBounds(output, "Будівлі (фактичні Bounds)", audit.BuildingsBounds);
            AppendNamedBounds(
                output,
                "Інфраструктура (фактичні Bounds)",
                audit.InfrastructureBounds);
            AppendNamedBounds(
                output,
                "Персонажі / живі сутності (фактичні Bounds)",
                audit.CharactersBounds);
            AppendNamedBounds(
                output,
                "Інші елементи (фактичні Bounds)",
                audit.OtherCleanBounds);

            output.AppendLine(
                "Географічна межа населеного пункту (Усівка): " +
                "Достовірно встановити межу населеного пункту лише за Bounds об'єктів " +
                "або назвами контейнерів ієрархії неможливо (потрібна географічна прив'язка та узгодження).");

            output.AppendLine();
            output.AppendLine("--- CATEGORY BOUNDS ---");

            AppendCategory(
                output,
                audit,
                ObjectCategory.Buildings,
                "Будівлі");

            AppendCategory(
                output,
                audit,
                ObjectCategory.Roads,
                "Дороги");

            AppendCategory(
                output,
                audit,
                ObjectCategory.Infrastructure,
                "Інфраструктура");

            AppendCategory(
                output,
                audit,
                ObjectCategory.Vegetation,
                "Рослинність");

            AppendCategory(
                output,
                audit,
                ObjectCategory.Water,
                "Водойми (групи 1–2)");

            AppendCategory(
                output,
                audit,
                ObjectCategory.Other,
                "Інші об'єкти (включно з потенційними водними збігами)");

            output.AppendLine();
            output.AppendLine("--- WATER OBJECTS (3 GROUPS) ---");

            output.AppendLine(
                "1. Водойми (річка, ставок, озеро тощо): " +
                audit.WaterBodies.Count);
            foreach (ObjectAuditEntry entry in audit.WaterBodies)
            {
                AppendObjectEntry(output, entry);
            }

            output.AppendLine();
            output.AppendLine(
                "2. Водні споруди та об'єкти (пірс, причал, криниця тощо): " +
                audit.WaterStructures.Count);
            foreach (ObjectAuditEntry entry in audit.WaterStructures)
            {
                AppendObjectEntry(output, entry);
            }

            output.AppendLine();
            output.AppendLine(
                "3. Потенційні водні збіги (відро з водою, назви матеріалів/текстур/шляхів): " +
                audit.WaterPotentialMatches.Count);
            foreach (RoadSignalEntry match in audit.WaterPotentialMatches)
            {
                output.AppendLine(
                    $"  - [{match.EvidenceKind}] Source={match.Source} | Confidence={match.Confidence} | " +
                    $"Name=\"{match.Name}\" | {match.Detail}");
            }

            AppendComponentsAndMissingScriptsReport(output, audit);

            output.AppendLine();
            output.AppendLine(
                "--- OTHER OBJECTS INVENTORY ---");

            output.AppendLine(
                "Кількість GameObject з Renderer у списку Other: " +
                audit.OtherObjects.Count);

            foreach (ObjectAuditEntry entry
                     in audit.OtherObjects)
            {
                AppendObjectEntry(output, entry);
            }

            output.AppendLine();
            output.AppendLine(
                "--- ROAD NAME CANDIDATES ---");

            output.AppendLine(
                "Кількість об'єктів із потенційно дорожніми назвами: " +
                audit.RoadCandidates.Count);

            foreach (ObjectAuditEntry entry
                     in audit.RoadCandidates)
            {
                AppendObjectEntry(output, entry);
            }

            output.AppendLine();
            output.AppendLine("--- ROAD IMPLEMENTATION SIGNALS ---");

            output.AppendLine(
                "Кількість унікальних сигналів/кандидатів щодо доріг: " +
                audit.RoadSignals.Count);

            foreach (RoadSignalEntry signal in audit.RoadSignals)
            {
                output.AppendLine(
                    $"  - [{signal.EvidenceKind}] Source={signal.Source} | Confidence={signal.Confidence} | " +
                    $"Name=\"{signal.Name}\" | {signal.Detail}");
            }

            output.AppendLine();
            output.AppendLine("--- WARNINGS ---");

            if (audit.Warnings.Count == 0)
            {
                output.AppendLine(
                    "Попереджень немає.");
            }
            else
            {
                for (int i = 0;
                     i < audit.Warnings.Count;
                     i++)
                {
                    output.AppendLine(
                        (i + 1) + ". " +
                        audit.Warnings[i]);
                }
            }

            output.AppendLine();
        }

        private void AppendComponentsAndMissingScriptsReport(
            StringBuilder output,
            SceneAudit audit)
        {
            output.AppendLine();
            output.AppendLine("--- COMPONENTS & MISSING SCRIPTS ---");

            output.AppendLine(
                $"Missing Scripts Total: {audit.TotalMissingScripts} " +
                $"(на {audit.MissingScriptEntries.Count} GameObject, включно з неактивними)");

            for (int i = 0; i < audit.MissingScriptEntries.Count; i++)
            {
                MissingScriptEntry entry = audit.MissingScriptEntries[i];
                output.AppendLine(
                    $"  - {entry.HierarchyPath} | Missing: {entry.MissingCount}");
            }

            output.AppendLine("Окремо по активності в Hierarchy:");
            output.AppendLine(
                $"  Camera active in hierarchy: {audit.ActiveCamerasInHierarchy} " +
                $"(всього екземплярів: {audit.CameraStats.InstanceCount}, на {audit.CameraStats.GameObjectCount} GameObject)");
            output.AppendLine(
                $"  AudioListener active in hierarchy: {audit.ActiveAudioListenersInHierarchy} " +
                $"(всього екземплярів: {audit.AudioListenerStats.InstanceCount}, на {audit.AudioListenerStats.GameObjectCount} GameObject)");

            output.AppendLine(
                "Статистика компонентів (Instances / GameObjects / Enabled / Disabled / ActiveInHierarchy / InactiveInHierarchy):");

            output.AppendLine(
                $"  - Collider: Instances={audit.ColliderStats.InstanceCount}, " +
                $"GameObjects={audit.ColliderStats.GameObjectCount}, " +
                $"Enabled={audit.ColliderStats.EnabledCount}, Disabled={audit.ColliderStats.DisabledCount}, " +
                $"ActiveInHierarchy={audit.ColliderStats.ActiveInHierarchyCount}, InactiveInHierarchy={audit.ColliderStats.InactiveInHierarchyCount} | " +
                $"Trigger={audit.ColliderStats.TriggerCount}, NonTrigger={audit.ColliderStats.NonTriggerCount} | " +
                $"Types: {FormatDictionary(audit.ColliderStats.ColliderSubtypes)}");

            output.AppendLine(
                $"  - Light: Instances={audit.LightStats.InstanceCount}, " +
                $"GameObjects={audit.LightStats.GameObjectCount}, " +
                $"Enabled={audit.LightStats.EnabledCount}, Disabled={audit.LightStats.DisabledCount}, " +
                $"ActiveInHierarchy={audit.LightStats.ActiveInHierarchyCount}, InactiveInHierarchy={audit.LightStats.InactiveInHierarchyCount} | " +
                $"LightTypes: {FormatDictionary(audit.LightStats.LightTypeCounts)} | " +
                $"EnabledByType: {FormatDictionary(audit.LightStats.LightEnabledCounts)} | " +
                $"ActiveInHierarchyByType: {FormatDictionary(audit.LightStats.LightActiveInHierarchyCounts)}");

            AppendBehaviourComponentLine(output, "Camera", audit.CameraStats);
            AppendBehaviourComponentLine(output, "AudioListener", audit.AudioListenerStats);
            AppendBehaviourComponentLine(output, "AudioSource", audit.AudioSourceStats);
            AppendBehaviourComponentLine(output, "Animator", audit.AnimatorStats);
            AppendBehaviourComponentLine(output, "Animation", audit.AnimationStats);

            AppendNonBehaviourComponentLine(output, "Rigidbody", audit.RigidbodyStats);
            AppendNonBehaviourComponentLine(output, "CharacterController", audit.CharacterControllerStats);
            AppendNonBehaviourComponentLine(output, "ParticleSystem", audit.ParticleSystemStats);

            AppendBehaviourComponentLine(output, "MonoBehaviour", audit.MonoBehaviourStats);
        }

        private void AppendBehaviourComponentLine(
            StringBuilder output,
            string label,
            ComponentTypeStats stats)
        {
            output.AppendLine(
                $"  - {label}: Instances={stats.InstanceCount}, " +
                $"GameObjects={stats.GameObjectCount}, " +
                $"Enabled={stats.EnabledCount}, Disabled={stats.DisabledCount}, " +
                $"ActiveInHierarchy={stats.ActiveInHierarchyCount}, InactiveInHierarchy={stats.InactiveInHierarchyCount}");
        }

        private void AppendNonBehaviourComponentLine(
            StringBuilder output,
            string label,
            ComponentTypeStats stats)
        {
            output.AppendLine(
                $"  - {label}: Instances={stats.InstanceCount}, " +
                $"GameObjects={stats.GameObjectCount}, " +
                $"ActiveInHierarchy={stats.ActiveInHierarchyCount}, InactiveInHierarchy={stats.InactiveInHierarchyCount}");
        }

        private string FormatDictionary(Dictionary<string, int> dict)
        {
            if (dict == null || dict.Count == 0)
                return "немає";

            var parts = new List<string>(dict.Count);
            foreach (var kvp in dict)
            {
                parts.Add($"{kvp.Key}={kvp.Value}");
            }

            return string.Join(", ", parts);
        }

        private void AppendNamedBounds(
            StringBuilder output,
            string label,
            BoundsAccumulator acc)
        {
            output.AppendLine(label + ":");
            if (acc.HasValue)
            {
                AppendBoundsReport(output, acc.Value);
            }
            else
            {
                output.AppendLine("  Bounds: відсутні");
            }
        }

        private void AppendCategory(
            StringBuilder output,
            SceneAudit audit,
            ObjectCategory category,
            string displayName)
        {
            CategoryAudit data =
                audit.Categories[category];

            output.AppendLine(
                displayName + ": " +
                data.RendererCount +
                " Renderer компонентів");

            if (data.Bounds.HasValue)
            {
                AppendBoundsReport(
                    output,
                    data.Bounds.Value);
            }
            else
            {
                output.AppendLine(
                    "  Bounds: відсутні");
            }
        }

        private void AppendObjectEntry(
            StringBuilder output,
            ObjectAuditEntry entry)
        {
            output.AppendLine();
            output.AppendLine(
                "Object: " + entry.Name);

            output.AppendLine(
                "  Category: " + entry.Category);

            output.AppendLine(
                "  Hierarchy Path: " +
                entry.HierarchyPath);

            output.AppendLine(
                "  Renderer Count: " +
                entry.RendererCount);

            output.AppendLine(
                "  Bounds Center: " +
                FormatVector(entry.Bounds.center));

            output.AppendLine(
                "  Bounds Size: " +
                FormatVector(entry.Bounds.size));

            output.AppendLine(
                "  Bounds Min: " +
                FormatVector(entry.Bounds.min));

            output.AppendLine(
                "  Bounds Max: " +
                FormatVector(entry.Bounds.max));
        }

        private void AppendBoundsReport(
            StringBuilder output,
            Bounds bounds)
        {
            output.AppendLine(
                "  Center: " +
                FormatVector(bounds.center));

            output.AppendLine(
                "  Size: " +
                FormatVector(bounds.size));

            output.AppendLine(
                "  Min: " +
                FormatVector(bounds.min));

            output.AppendLine(
                "  Max: " +
                FormatVector(bounds.max));
        }
    }
}