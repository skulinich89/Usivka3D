using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

public static class AgentNavMeshFixMenu
{
    [MenuItem("Usivka3D/Snap Off-NavMesh Agents")]
    public static void SnapAgents()
    {
#pragma warning disable CS0162
#if !USIVKA_ALLOW_LEGACY_TOOLS
        EditorUtility.DisplayDialog("Заблоковано (D05D-1)",
            "Цей інструмент може знищити D04/D05A. Деталі: D05D1_Safeguards_Report.md",
            "OK");
        return;
#endif
        var agents = Object.FindObjectsByType<NavMeshAgent>(FindObjectsInactive.Include);
        int snapped = 0;

        foreach (var ag in agents)
        {
            var pos = ag.transform.position;
            if (NavMesh.SamplePosition(pos, out var hit, 6f, NavMesh.AllAreas))
            {
                float dist = Vector3.Distance(pos, hit.position);
                if (dist > 0.5f)
                {
                    Undo.RecordObject(ag.transform, "Snap Agent To NavMesh");
                    ag.transform.position = hit.position;
                    snapped++;
                }
            }
            else
            {
                Debug.LogWarning($"[AgentFix] No NavMesh within 6m for '{ag.name}' at {pos}");
            }
        }

        Debug.Log($"[AgentFix] Snapped {snapped} of {agents.Length} NavMeshAgents.");
#pragma warning restore CS0162
    }
}