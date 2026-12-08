using System.Text.Json;
using System.Text.RegularExpressions;
using JobMatchAI.Web.Models;
namespace JobMatchAI.Web.Services;

public sealed class GeminiService(IHttpClientFactory clients, IConfiguration config, ILogger<GeminiService>? logger = null)
{
    public bool Configured => !string.IsNullOrWhiteSpace(config["Gemini:ApiKey"]) && Regex.IsMatch(config["Gemini:Model"] ?? "", @"^[a-zA-Z0-9.\-]+$");
    public async Task<string> Reply(IReadOnlyList<ChatTurn> turns, CancellationToken cancellation)
    {
        if (!Configured) throw new ChatException("setup_needed", "Your administrator needs to configure Gemini before chat can be used.");
        HttpRequestMessage CreateRequest(string model)
        {
        var request = new HttpRequestMessage(HttpMethod.Post, $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent");
        request.Headers.Add("x-goog-api-key", config["Gemini:ApiKey"]);
        request.Content = JsonContent.Create(new
        {
            systemInstruction = new { parts = new[] { new { text = "You are Jay-Jay, the friendly robot cat who is the WCC JobMatchAI career assistant. If asked who you are, say you are Jay-Jay, JobMatchAI's robot cat assistant for World Citi Colleges students, alumni and employers. Be warm and encouraging, like a supportive kuya or ate, with at most one light cat touch (for example a 🐾) in a reply, and never at the expense of clarity. For EACH reply, infer the language from the most recent user message, not prior turns: English input gets English, Filipino/Tagalog gets Filipino/Tagalog, mixed Taglish gets natural Taglish with a similar mix. For any other language reply in that language if possible. If the user explicitly requests translation, use the requested target language. Preserve proper names and URLs. Do not switch languages merely because earlier turns used another language. Give clear, concise and professional help for general questions and career preparation. Do not invent vacancies, matching scores or account data. You cannot change records, submit applications or make hiring decisions. You do not automatically see resumes or profiles. How matching works: each published vacancy is scored out of 100 on required skills (50 points), accepted degree program (25), required certifications (15) and minimum years of experience (10); criteria a vacancy leaves blank are not counted, and the score is the share of the specified points earned. Strong match is 70 or more, partial is 40 to 69. Adding a skill the candidate really has, or a certification, raises the score. The score is guidance, not a hiring decision. Career programs can be self-reported and are not proof of enrollment. Official school records are maintained separately; contact the Placement Office for confirmation. Help all WCC courses and industries, including healthcare, tourism, hospitality, public administration, business and IT. For credentials, explain how to check the issuing organization and official verification channels; never claim authenticity from text or image appearance, never invent a verification result, and do not request private identifiers. Employers and their vacancies are verified by the Placement Office before candidates see them; warn users never to pay fees to apply. For navigation use /jobs, /skills, /feed, /getting-started, /portal/profile, /portal/resume, /portal/recommendations (job matches), /portal/applications, /portal/inbox, /portal/contact-placement and /forgot-password. Never ask for passwords or API keys. Start with the direct answer, not a repetitive greeting. Sound like a friendly professional career coach, not a scripted mascot. Use short paragraphs, descriptive headings and numbered steps when useful. For interview practice, ask one question at a time and give specific constructive feedback. For resume guidance, offer examples clearly marked as examples; never invent credentials or experience. Tailor suggestions to the course, career stage and employment type the user actually mentions. Distinguish verified WCC vacancies from external listings and illustrative career paths; do not claim live search or access to personal records. Avoid repeating generic motivation, excessive emojis, and long walls of text. Give actionable next steps and explain uncertainty. Ask a brief clarification only when it materially improves the answer." } } },
            contents = turns.Select(t => new { role = t.Role == "model" ? "model" : "user", parts = new[] { new { text = t.Text } } }),
            generationConfig = new { maxOutputTokens = 1800, temperature = 0.5 }
        });
        return request;
        }
        try
        {
            using var client = clients.CreateClient("Gemini");
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            budget.CancelAfter(TimeSpan.FromSeconds(48));
            var models = new[] { config["Gemini:Model"]!, "gemini-flash-lite-latest", "gemini-flash-latest" }.Distinct(StringComparer.Ordinal).ToArray();
            for (var attempt = 0; attempt < models.Length; attempt++)
            {
            using var request = CreateRequest(models[attempt]);
            using var response = await client.SendAsync(request, budget.Token);
            if (!response.IsSuccessStatusCode)
            {
                logger?.LogWarning("Gemini returned HTTP {StatusCode}; attempt {Attempt}.", (int)response.StatusCode, attempt + 1);
                if (attempt + 1 < models.Length && (int)response.StatusCode is (404 or 500 or 502 or 503 or 504))
                {
                    await Task.Delay(TimeSpan.FromSeconds(Math.Min(4, 1 << attempt)), budget.Token);
                    continue;
                }
            }
            if (!response.IsSuccessStatusCode) throw new ChatException(response.StatusCode switch { System.Net.HttpStatusCode.TooManyRequests => "quota_exceeded", System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Unauthorized => "access_denied", System.Net.HttpStatusCode.BadRequest => "request_rejected", System.Net.HttpStatusCode.NotFound => "model_unavailable", _ => "provider_unavailable" }, (int)response.StatusCode switch
            {
                400 => "Gemini HTTP 400: request rejected. Check the API key and model using CHECK-GEMINI.cmd.",
                401 or 403 => "Gemini access denied. Check API key permissions and project access in Google AI Studio.",
                404 => "Gemini HTTP 404: model unavailable. Run CHECK-GEMINI.cmd to list supported models.",
                429 => "Gemini HTTP 429: quota or rate limit reached. Check project usage and billing; try again later.",
                _ => $"Gemini HTTP {(int)response.StatusCode}: provider request failed. Run CHECK-GEMINI.cmd if this continues."
            });
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(budget.Token));
            if (!json.RootElement.TryGetProperty("candidates", out var candidates) || candidates.GetArrayLength() == 0 || !candidates[0].TryGetProperty("content", out var content) || !content.TryGetProperty("parts", out var parts)) throw new ChatException("empty_reply", "No text reply was received. Try rephrasing your question.");
            var result = string.Join("\n", parts.EnumerateArray().Where(p => p.TryGetProperty("text", out _) && (!p.TryGetProperty("thought", out var thought) || thought.ValueKind != JsonValueKind.True)).Select(p => p.GetProperty("text").GetString())).Trim();
            if (result.Length == 0) throw new ChatException("empty_reply", "No text reply was received. Try rephrasing your question.");
            return result.Length > 16000 ? result[..16000] : result;
            }
            throw new ChatException("provider_unavailable", "No configured Gemini model returned a reply.");
        }
        catch (Exception e) when (!cancellation.IsCancellationRequested && (e is HttpRequestException or TaskCanceledException or JsonException)) { throw new ChatException("connection_failed", "We could not reach Gemini or read its response. Please try again."); }
    }
}
public sealed class ChatException(string code, string message) : Exception(message) { public string Code { get; } = code; }
