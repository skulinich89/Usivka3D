using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Usivka3D.EditorTools
{
    [CustomEditor(typeof(MonoBehaviour), true)]
    public sealed class SupiyTerrainReliefModifierEditor : Editor
    {
        private const string TargetComponentTypeName = "Usivka3D.Hydrology.SupiyTerrainReliefModifier";
        private string lastReport = string.Empty;

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            if (target == null || target.GetType().FullName != TargetComponentTypeName)
            {
                return;
            }

            EditorGUILayout.Space(8f);

            if (GUILayout.Button("Застосувати рельєф заплави до Terrain", GUILayout.Height(30f)))
            {
                lastReport = InvokeApplyRelief(target);
                Debug.Log($"[Usivka3D.Hydrology] {lastReport}", target);
            }

            if (!string.IsNullOrEmpty(lastReport))
            {
                EditorGUILayout.HelpBox(lastReport, MessageType.Info);
            }
        }

        private static string InvokeApplyRelief(UnityEngine.Object componentTarget)
        {
            Type type = componentTarget.GetType();
            MethodInfo method = type.GetMethod(
                "ApplyReliefToTerrain",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            if (method == null)
            {
                return $"Помилка: метод 'ApplyReliefToTerrain' не знайдено в типі '{type.FullName}'.";
            }

            ParameterInfo[] parameters = method.GetParameters();
            if (parameters.Length != 1 || !parameters[0].IsOut || parameters[0].ParameterType != typeof(string).MakeByRefType())
            {
                return "Помилка: сигнатура 'ApplyReliefToTerrain(out string report)' не збігається.";
            }

            object[] args = new object[] { string.Empty };
            method.Invoke(componentTarget, args);
            return args[0] as string ?? "Виконано без текстового звіту.";
        }
    }
}