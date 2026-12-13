using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;

public class GeminiEditorWindow : EditorWindow
{
    private string _model = "gemini-3.8-flash";
    private string _systemInstruction = "Ти помічник розробника гри Usivka3D на Unity. Відповідай чітко, українською.";
    private string _taskPrompt = "Придумай 3 короткі квести для козацької слободи.";
    private string _responseText = "";
    private Vector2 _promptScroll;
    private Vector2 _responseScroll;
    private bool _isLoading;

    private UnityWebRequest _activeRequest;

    [Serializable]
    private class LocalConfig
    {
        public string apiKey;
    }

    [Serializable]
    private class GenerateContentRequest
    {
        public Content system_instruction;
        public Content[] contents;
    }

    [Serializable]
    private class Content
    {
        public Part[] parts;
    }

    [Serializable]
    private class Part
    {
        public string text;
    }

    [Serializable]
    private class GenerateContentResponse
    {
        public Candidate[] candidates;
    }

    [Serializable]
    private class Candidate
    {
        public Content content;
    }

    [MenuItem("Tools/Gemini Task Window")]
    public static void ShowWindow()
    {
        GetWindow<GeminiEditorWindow>("Gemini Завдання");
    }

    private void OnGUI()
    {
        GUILayout.Label("Налаштування запиту", EditorStyles.boldLabel);
        _model = EditorGUILayout.TextField("Модель", _model);

        GUILayout.Space(4);
        GUILayout.Label("Роль / системна інструкція:");
        _systemInstruction = EditorGUILayout.TextArea(_systemInstruction, GUILayout.Height(42));

        GUILayout.Space(6);
        GUILayout.Label("Ваше завдання для Gemini:", EditorStyles.boldLabel);
        _promptScroll = EditorGUILayout.BeginScrollView(_promptScroll, GUILayout.Height(110));
        _taskPrompt = EditorGUILayout.TextArea(_taskPrompt, GUILayout.ExpandHeight(true));
        EditorGUILayout.EndScrollView();

        GUILayout.Space(6);
        GUI.enabled = !_isLoading && !string.IsNullOrWhiteSpace(_taskPrompt);
        if (GUILayout.Button(_isLoading ? "Виконується запит..." : "Відправити завдання", GUILayout.Height(30)))
        {
            SendTask();
        }
        GUI.enabled = true;

        GUILayout.Space(8);
        EditorGUILayout.BeginHorizontal();
        GUILayout.Label("Відповідь:", EditorStyles.boldLabel);
        if (!string.IsNullOrEmpty(_responseText) && GUILayout.Button("Скопіювати", GUILayout.Width(100)))
        {
            EditorGUIUtility.systemCopyBuffer = _responseText;
        }
        EditorGUILayout.EndHorizontal();

        _responseScroll = EditorGUILayout.BeginScrollView(_responseScroll, GUILayout.ExpandHeight(true));
        EditorGUILayout.TextArea(_responseText, EditorStyles.wordWrappedLabel, GUILayout.ExpandHeight(true));
        EditorGUILayout.EndScrollView();
    }

    private string LoadApiKey()
    {
        string fromEnv = Environment.GetEnvironmentVariable("GEMINI_API_KEY");
        if (!string.IsNullOrWhiteSpace(fromEnv))
            return fromEnv.Trim();

        string configPath = Path.Combine(Application.streamingAssetsPath, "gemini_config.json");
        if (File.Exists(configPath))
        {
            string json = File.ReadAllText(configPath, Encoding.UTF8);
            LocalConfig cfg = JsonUtility.FromJson<LocalConfig>(json);
            if (cfg != null && !string.IsNullOrWhiteSpace(cfg.apiKey))
                return cfg.apiKey.Trim();
        }

        return string.Empty;
    }

    private void SendTask()
    {
        string apiKey = LoadApiKey();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            _responseText = "Помилка: API-ключ не знайдено в StreamingAssets/gemini_config.json або змінній GEMINI_API_KEY.";
            return;
        }

        string url = $"https://generativelanguage.googleapis.com/v1beta/models/{_model.Trim()}:generateContent";

        var payload = new GenerateContentRequest
        {
            system_instruction = string.IsNullOrWhiteSpace(_systemInstruction)
                ? null
                : new Content { parts = new[] { new Part { text = _systemInstruction } } },
            contents = new[]
            {
                new Content
                {
                    parts = new[] { new Part { text = _taskPrompt } }
                }
            }
        };

        byte[] bodyBytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(payload));

        _activeRequest = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST);
        _activeRequest.uploadHandler = new UploadHandlerRaw(bodyBytes);
        _activeRequest.downloadHandler = new DownloadHandlerBuffer();
        _activeRequest.SetRequestHeader("Content-Type", "application/json");
        _activeRequest.SetRequestHeader("x-goog-api-key", apiKey);

        _isLoading = true;
        _responseText = "Очікування відповіді від Gemini...";

        var operation = _activeRequest.SendWebRequest();
        operation.completed += _ =>
        {
            _isLoading = false;

            if (_activeRequest.result == UnityWebRequest.Result.Success)
            {
                string raw = _activeRequest.downloadHandler.text;
                var parsed = JsonUtility.FromJson<GenerateContentResponse>(raw);
                string text = parsed?.candidates != null &&
                              parsed.candidates.Length > 0 &&
                              parsed.candidates[0].content?.parts != null &&
                              parsed.candidates[0].content.parts.Length > 0
                    ? parsed.candidates[0].content.parts[0].text
                    : null;

                _responseText = !string.IsNullOrEmpty(text) ? text : "Порожня відповідь:\n" + raw;
            }
            else
            {
                _responseText = $"Помилка HTTP {_activeRequest.responseCode}: {_activeRequest.error}\n{_activeRequest.downloadHandler.text}";
            }

            _activeRequest.Dispose();
            _activeRequest = null;
            Repaint();
        };
    }
}