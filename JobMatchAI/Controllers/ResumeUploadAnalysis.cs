using JobMatchAI.Application.Services.Interfaces;

namespace JobMatchAI.Controllers;

internal static class ResumeUploadAnalysis
{
    // Optional external processing: resolve Gemini only after consent. Never fail upload for an AI outage.
    public static async Task<string[]> TrySkillsAsync(HttpContext context, string maskedText, bool useAi, CancellationToken ct)
    {
        if (!useAi || string.IsNullOrWhiteSpace(context.RequestServices.GetRequiredService<IConfiguration>()["AI:ApiKey"])) return [];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(7));
        try
        {
            var extractor = context.RequestServices.GetRequiredService<ISkillExtractorService>();
            var result = await extractor.ExtractSkillsAndMetadataAsync(maskedText, timeout.Token).WaitAsync(timeout.Token);
            return result.ExtractedSkills?.Select(x => x.SkillName).Where(x => !string.IsNullOrWhiteSpace(x)).Take(100).ToArray() ?? [];
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return []; }
    }
}
