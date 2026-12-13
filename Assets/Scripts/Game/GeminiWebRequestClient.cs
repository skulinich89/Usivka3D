using System;
using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

public class GeminiWebRequestClient : MonoBehaviour
{
    [Header("Налаштування моделі та ключа")]
    [SerializeField] private string model = "gemini-2.5-flash";
    [SerializeField] private string envVarName = "GEMINI_API_KEY";
    [SerializeField] private string configFileName = "gemini_config.json";

    [Header("Системна інструкція (опціонально)")]
    [TextArea(2, 5)]
    [SerializeField]
    private string systemInstruction =
        "Ти помічник у грі Usivka3D. Відповідай коротко та по суті українською.";

    private string _apiKey;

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

    private void Awake()
    {
        _apiKey = LoadApiKey();
        if (string.IsNullOrWhiteSpace(_apiKey))
        {
            Debug.LogWarning(
                $"[Gemini] Ключ не знайдено. Перевірте змінну середовища '{envVarName}' " +
                $"або файл '{Path.Combine(Application.streamingAssetsPath, configFileName)}'."
            );
        }
    }

    private void Start()
    {
        // Тестовий запит при запуску сцени — за потреби можна закоментувати або прибрати
        Ask("Привіт! Придумай коротку репліку для NPC біля воріт слободи.", reply =>
        {
            Debug.Log("[Gemini Відповідь]: " + reply);
        });
    }

    private string LoadApiKey()
    {
        // 1. Спершу перевіряємо змінну середовища
        string fromEnv = Environment.GetEnvironmentVariable(envVarName);
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return fromEnv.Trim();
        }

        // 2. Далі читаємо локальний файл із StreamingAssets
        string configPath = Path.Combine(Application.streamingAssetsPath, configFileName);
        if (File.Exists(configPath))
        {
            string json = File.ReadAllText(configPath, Encoding.UTF8);
            LocalConfig cfg = JsonUtility.FromJson<LocalConfig>(json);
            if (cfg != null && !string.IsNullOrWhiteSpace(cfg.apiKey))
            {
                return cfg.apiKey.Trim();
            }
        }

        return string.Empty;
    }

    public void Ask(string prompt, Action<string> onSuccess, Action<string> onError = null)
    {
        if (string.IsNullOrWhiteSpace(_apiKey))
        {
            _apiKey = LoadApiKey();
        }

        if (string.IsNullOrWhiteSpace(_apiKey))
        {
            onError?.Invoke("API-ключ Gemini не задано.");
            return;
        }

        StartCoroutine(SendRequestCoroutine(prompt, onSuccess, onError));
    }

    private IEnumerator SendRequestCoroutine(string prompt, Action<string> onSuccess, Action<string> onError)
    {
        string url = $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent";

        GenerateContentRequest payload = new GenerateContentRequest
        {
            system_instruction = string.IsNullOrWhiteSpace(systemInstruction)
                ? null
                : new Content { parts = new[] { new Part { text = systemInstruction } } },
            contents = new[]
            {
                new Content
                {
                    parts = new[] { new Part { text = prompt } }
                }
            }
        };

        string jsonBody = JsonUtility.ToJson(payload);
        byte[] bodyBytes = Encoding.UTF8.GetBytes(jsonBody);

        using (UnityWebRequest req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST))
        {
            req.uploadHandler = new UploadHandlerRaw(bodyBytes);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("x-goog-api-key", _apiKey);

            yield return req.SendWebRequest();

            if (req.result == UnityWebRequest.Result.Success)
            {
                string rawJson = req.downloadHandler.text;
                GenerateContentResponse parsed = JsonUtility.FromJson<GenerateContentResponse>(rawJson);

                string text = parsed?.candidates != null &&
                              parsed.candidates.Length > 0 &&
                              parsed.candidates[0].content?.parts != null &&
                              parsed.candidates[0].content.parts.Length > 0
                    ? parsed.candidates[0].content.parts[0].text
                    : null;

                if (!string.IsNullOrEmpty(text))
                {
                    onSuccess?.Invoke(text);
                }
                else
                {
                    onError?.Invoke("Отримано відповідь без тексту: " + rawJson);
                }
            }
            else
            {
                string errorMsg = $"HTTP {req.responseCode}: {req.error}\n{req.downloadHandler.text}";
                Debug.LogError("[Gemini Помилка]: " + errorMsg);
                onError?.Invoke(errorMsg);
            }
        }
    }
}