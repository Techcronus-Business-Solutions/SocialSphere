using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SocialSphere.Api.Options;

namespace SocialSphere.Api.Services.Studio;

/// <summary>
/// Minimal OpenAI Chat Completions client. It runs only on the server, so the API key never reaches the browser.
/// It never throws for a failed request: it returns a short reason in plain words, and the caller falls back to
/// the built-in writer and says so. Error bodies are not echoed because they can contain fragments of the key.
/// </summary>
public sealed class OpenAiClient(HttpClient http, IOptions<OpenAiOptions> options, ILogger<OpenAiClient> log)
{
    public bool IsConfigured => options.Value.HasApiKey;
    public string Model => options.Value.Model;

    public async Task<OpenAiOutcome> CompleteJsonAsync(string system, string user, CancellationToken ct, int maxTokens = 2200)
    {
        var o = options.Value;
        if (!o.HasApiKey) return new OpenAiOutcome(null, "AI writing isn't switched on yet.");

        var payload = new
        {
            model = o.Model,
            messages = new object[]
            {
                new { role = "system", content = system },
                new { role = "user", content = user }
            },
            response_format = new { type = "json_object" },
            max_completion_tokens = maxTokens
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, "chat/completions") { Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", o.ApiKey);

        try
        {
            using var response = await http.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            if (!response.IsSuccessStatusCode)
            {
                log.LogWarning("OpenAI answered with HTTP {Status}.", (int)response.StatusCode);
                return Unavailable(Describe(response.StatusCode, body, o.Model), response.StatusCode == HttpStatusCode.TooManyRequests && ErrorCode(body) != "insufficient_quota" ? Busy : null);
            }

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
                return Unavailable("OpenAI sent an answer in an unexpected format.", CouldntUse);

            var choice = choices[0];
            var message = choice.TryGetProperty("message", out var m) ? m : default;

            if (message.ValueKind == JsonValueKind.Object
                && message.TryGetProperty("refusal", out var refusal) && refusal.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(refusal.GetString()))
                return Unavailable("OpenAI declined to write this one.", "The AI couldn't write this one.");

            if (choice.TryGetProperty("finish_reason", out var fr) && fr.ValueKind == JsonValueKind.String && fr.GetString() == "length")
                return Unavailable("OpenAI's answer was cut off.", CouldntUse);

            var content = message.ValueKind == JsonValueKind.Object && message.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String
                ? c.GetString()
                : null;

            return string.IsNullOrWhiteSpace(content)
                ? Unavailable("OpenAI sent an empty answer.", CouldntUse)
                : new OpenAiOutcome(content, null);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("OpenAI did not answer within {Seconds} seconds.", o.TimeoutSeconds);
            return Unavailable("OpenAI took too long to answer.", "The AI took too long to answer.");
        }
        catch (HttpRequestException ex)
        {
            log.LogWarning("OpenAI could not be reached: {Message} {Inner}", ex.Message, ex.InnerException?.Message);
            return Unavailable("OpenAI could not be reached.", null);
        }
        catch (JsonException)
        {
            return Unavailable("OpenAI sent an answer in an unexpected format.", CouldntUse);
        }
    }

    private const string Busy = "AI writing is very busy right now.";
    private const string CouldntUse = "The AI's answer couldn't be used.";

    /// <summary>
    /// A failure as the customer sees it: one plain sentence. The technical reason (a rejected key, a wrong model name,
    /// a quota) goes to the server log, where whoever runs the service can act on it.
    /// </summary>
    private OpenAiOutcome Unavailable(string technical, string? friendly)
    {
        log.LogWarning("AI writing failed: {Reason}", technical);
        return new OpenAiOutcome(null, friendly ?? "AI writing is unavailable right now.");
    }

    private static string Describe(HttpStatusCode status, string body, string model)
    {
        var code = ErrorCode(body);
        if (code == "insufficient_quota") return "The OpenAI account has no remaining quota.";
        return status switch
        {
            HttpStatusCode.Unauthorized => "OpenAI rejected the API key. Check OpenAI__ApiKey.",
            HttpStatusCode.Forbidden => "OpenAI denied access for this key or model.",
            HttpStatusCode.NotFound => $"OpenAI does not know the model \"{model}\". Check OpenAI__Model.",
            HttpStatusCode.TooManyRequests => "OpenAI's rate limit was reached. Try again in a moment.",
            HttpStatusCode.BadRequest => "OpenAI did not accept the request.",
            >= HttpStatusCode.InternalServerError => $"OpenAI had a problem on its side (HTTP {(int)status}).",
            _ => $"OpenAI answered with an error (HTTP {(int)status})."
        };
    }

    /// <summary>Reads only the short machine code (for example "insufficient_quota"), never the human message.</summary>
    private static string? ErrorCode(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object
                && err.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String)
            {
                var s = code.GetString();
                return s is { Length: <= 60 } ? s : null;
            }
        }
        catch (JsonException) { }
        return null;
    }
}
