using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Lunora.Dayline.Core;

/// <summary>Optional local Ollama chat provider. It never executes actions or accesses the filesystem.</summary>
public sealed class OllamaAssistantProvider : IAssistantProvider
{
    private readonly HttpClient _http;
    private readonly Uri _baseUri;
    private readonly string _model;
    private readonly bool _enabled;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public OllamaAssistantProvider(HttpClient httpClient, string endpoint = "http://127.0.0.1:11434", string model = "qwen3:4b-instruct", bool enabled = false)
    {
        _http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        if (!Uri.TryCreate(endpoint.TrimEnd('/') + "/", UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new ArgumentException("Endpoint must be a valid HTTP(S) URL.", nameof(endpoint));
        if (string.IsNullOrWhiteSpace(model)) throw new ArgumentException("Model name is required.", nameof(model));
        _baseUri = uri;
        _model = model.Trim();
        _enabled = enabled;
    }

    public AssistantProviderKind Kind => AssistantProviderKind.Local;
    public string DisplayName => $"Локальная модель · {_model}";
    public bool IsAvailable => _enabled;
    public string Model => _model;
    public string Endpoint => _baseUri.ToString().TrimEnd('/');

    public async Task<IReadOnlyList<string>> GetInstalledModelsAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync(new Uri(_baseUri, "api/tags"), cancellationToken);
        if (!response.IsSuccessStatusCode) return [];
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        if (!json.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array) return [];
        return models.EnumerateArray().Select(x => x.TryGetProperty("name", out var name) ? name.GetString() : null)
            .Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!).ToArray();
    }

    public async Task<bool> CheckAvailabilityAsync(CancellationToken cancellationToken = default)
    {
        try { return (await GetInstalledModelsAsync(cancellationToken)).Any(x => string.Equals(x, _model, StringComparison.OrdinalIgnoreCase)); }
        catch (HttpRequestException) { return false; }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested) { return false; }
    }

    public async Task<AssistantProviderResponse> RespondAsync(AssistantRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!_enabled) return new(false, "Локальный помощник отключён в настройках.");
        if (!await CheckAvailabilityAsync(cancellationToken)) return new(false, $"Локальная модель {_model} не найдена. Проверь, запущен ли Ollama и установлена ли модель.");

        var messages = new List<object> { new { role = "system", content = AtlasAssistantProfile.BuildSystemPrompt(request) } };
        if (request.History is { Count: > 0 })
            messages.AddRange(request.History.TakeLast(24).Where(x => x.Role is "user" or "assistant").Select(x => (object)new { role = x.Role, content = x.Content.Length > 1800 ? x.Content[..1800] : x.Content }));
        messages.Add(new { role = "user", content = BuildUserMessage(request) });
        var payload = new
        {
            model = _model,
            stream = false,
            messages,
            think = false,
            options = new { temperature = 0.35, num_predict = 1536, num_ctx = 8192, repeat_penalty = 1.12 }
        };
        using var response = await _http.PostAsJsonAsync(new Uri(_baseUri, "api/chat"), payload, JsonOptions, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return new(false, $"Ollama не нашёл модель {_model}. Установи её или выбери другую.");
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var result = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);
        var content = result.RootElement.GetProperty("message").GetProperty("content").GetString()?.Trim();
        if (!string.IsNullOrWhiteSpace(content))
        {
            var thinkStart = content.IndexOf("<think>", StringComparison.OrdinalIgnoreCase);
            var thinkEnd = content.IndexOf("</think>", StringComparison.OrdinalIgnoreCase);
            if (thinkStart >= 0 && thinkEnd > thinkStart) content = (content[..thinkStart] + content[(thinkEnd + 8)..]).Trim();
            if (LooksLikeInternalDraft(content)) return new(false, "Модель вернула внутренний черновик вместо ответа. Повтори вопрос или переключись на Basic.");
        }
        return string.IsNullOrWhiteSpace(content)
            ? new(false, "Локальная модель вернула пустой ответ.")
            : new(true, content);
    }
    public async Task<AssistantProviderResponse> RespondStreamingAsync(AssistantRequest request, Func<string, Task> onChunk, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(onChunk);
        if (!_enabled) return new(false, "Локальный помощник отключён в настройках.");
        if (!await CheckAvailabilityAsync(cancellationToken)) return new(false, $"Локальная модель {_model} не найдена. Проверь, запущен ли Ollama и установлена ли модель.");

        var messages = new List<object> { new { role = "system", content = AtlasAssistantProfile.BuildSystemPrompt(request) } };
        if (request.History is { Count: > 0 })
            messages.AddRange(request.History.TakeLast(24).Where(x => x.Role is "user" or "assistant").Select(x => (object)new { role = x.Role, content = x.Content.Length > 1800 ? x.Content[..1800] : x.Content }));
        messages.Add(new { role = "user", content = BuildUserMessage(request) });
        var payload = new { model = _model, stream = true, messages, think = false, options = new { temperature = 0.35, num_predict = 1536, num_ctx = 8192, repeat_penalty = 1.12 } };
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, new Uri(_baseUri, "api/chat")) { Content = JsonContent.Create(payload, options: JsonOptions) };
        using var response = await _http.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound) return new(false, $"Ollama не нашёл модель {_model}. Установи её или выбери другую.");
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(body);
        var complete = new System.Text.StringBuilder();
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var json = JsonDocument.Parse(line);
            var root = json.RootElement;
            if (root.TryGetProperty("error", out var error)) return new(false, error.GetString() ?? "Ошибка локальной модели.");
            if (root.TryGetProperty("message", out var message) && message.TryGetProperty("content", out var token))
            {
                var chunk = token.GetString();
                if (!string.IsNullOrEmpty(chunk))
                {
                    complete.Append(chunk);
                    await onChunk(chunk);
                }
            }
            if (root.TryGetProperty("done", out var done) && done.ValueKind == JsonValueKind.True) break;
        }
        var content = complete.ToString().Trim();
        var thinkStart = content.IndexOf("<think>", StringComparison.OrdinalIgnoreCase);
        var thinkEnd = content.IndexOf("</think>", StringComparison.OrdinalIgnoreCase);
        if (thinkStart >= 0 && thinkEnd > thinkStart) content = (content[..thinkStart] + content[(thinkEnd + 8)..]).Trim();
        if (string.IsNullOrWhiteSpace(content)) return new(false, "Локальная модель вернула пустой ответ.");
        if (LooksLikeInternalDraft(content)) return new(false, "Модель вернула внутренний черновик вместо ответа. Повтори вопрос или переключись на Basic.");
        return new(true, content);
    }
    private static string BuildUserMessage(AssistantRequest request)
    {
        var message = request.Message + "\nВыведи только готовый ответ для пользователя. Не показывай анализ, план или комментарии о выполнении запроса.";
        var asksAboutHistory = request.Message.Contains("\u0432\u0441\u043f\u043e\u043c\u043d\u0438", StringComparison.OrdinalIgnoreCase)
            || request.Message.Contains("\u0438\u0441\u0445\u043e\u0434\u043d", StringComparison.OrdinalIgnoreCase)
            || request.Message.Contains("\u043f\u0440\u0435\u0434\u044b\u0434\u0443\u0449", StringComparison.OrdinalIgnoreCase)
            || request.Message.Contains("\u0438\u0441\u0442\u043e\u0440\u0438", StringComparison.OrdinalIgnoreCase);
        if (!asksAboutHistory || request.History is not { Count: > 0 }) return message;
        var sources = request.History.Where(x => x.Role is "user" or "assistant")
            .Where(x => x.Content.Length >= 180)
            .Where(x => x.Content.Contains("план", StringComparison.OrdinalIgnoreCase)
                || x.Content.Contains("этап", StringComparison.OrdinalIgnoreCase))
            .Select(x => new
            {
                Turn = x,
                DetailScore = System.Text.RegularExpressions.Regex.Matches(x.Content, @"(?m)^\s*[—–•-]\s+").Count
                    + System.Text.RegularExpressions.Regex.Matches(x.Content, @"\d{2}\.\d{2}\.\d{4}").Count
                    + System.Text.RegularExpressions.Regex.Matches(x.Content, @"(?m)^\s*\d+[.)]\s+").Count
            })
            .OrderByDescending(x => x.DetailScore)
            .ThenByDescending(x => x.Turn.Content.Length)
            .Take(6)
            .Select(x => $"[{x.Turn.Role}; детализация {x.DetailScore}]\n{x.Turn.Content}")
            .ToArray();
        if (sources.Length == 0) return message;
        var sourceBlock = string.Join("\n\n", sources);
        if (sourceBlock.Length > 9000) sourceBlock = sourceBlock[..9000];
        return message + "\n\nПРИОРИТЕТ ИСТОЧНИКОВ ИСТОРИИ: сначала используй наиболее подробное исходное сообщение с планом. Более поздние краткие пересказы ассистента могут быть неполными и не отменяют пункты исходного плана. Не считай повторяющийся пропуск подтверждением отсутствия задачи. Сохрани каждый пункт и исходный порядок.\n\nИСТОЧНИКИ ИЗ ИСТОРИИ (от наиболее подробного к краткому):\n" + sourceBlock;
    }
    private static bool LooksLikeInternalDraft(string content)
    {
        var sample = content.TrimStart();
        string[] markers = ["Хорошо, пользователь", "Пользователь спрашивает", "Нужно ответить", "Нужно проверить", "Следует уточнить", "В примере из инструкции", "Сначала проверю", "Давайте разберём запрос", "We need answer", "The user asks", "Let me think", "I should respond"];
        return markers.Any(marker => sample.StartsWith(marker, StringComparison.OrdinalIgnoreCase)) ||
            sample.Contains("Внутренние рассуждения:", StringComparison.OrdinalIgnoreCase) ||
            sample.Contains("Шаг 1. Анализ запроса", StringComparison.OrdinalIgnoreCase);
    }}