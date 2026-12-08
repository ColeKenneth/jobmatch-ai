using System.Text.Json;
using JobMatchAI.Web.Models;
using JobMatchAI.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
namespace JobMatchAI.Web.Controllers;

[Authorize]
public class AssistantController(GeminiService gemini) : Controller
{
    private List<ChatTurn> History() => JsonSerializer.Deserialize<List<ChatTurn>>(HttpContext.Session.GetString("chat") ?? "[]") ?? [];
    [HttpGet("/portal/assistant")]
    public IActionResult Index()
    {
        ViewData["Portal"] = true; ViewData["Title"] = "AI Assistant";
        return View(new AssistantModel { Configured = gemini.Configured, Messages = History(), Consent = HttpContext.Session.GetString("chat-consent") == "1" });
    }
    /// <summary>The conversation so far, for the floating cat chat window.</summary>
    [HttpGet("/portal/assistant/state")]
    public IActionResult State() => Json(new
    {
        configured = gemini.Configured,
        consent = HttpContext.Session.GetString("chat-consent") == "1",
        messages = History().Select(turn => new { role = turn.Role, text = turn.Text })
    });
    [HttpPost("/portal/assistant"), EnableRateLimiting("chat")]
    public async Task<IActionResult> Send([FromBody] ChatRequest request)
    {
        var message = request.Message?.Trim() ?? "";
        if (message.Length is < 1 or > 2000 || request.Consent != "1") return BadRequest(new { error = "Check your message and consent before sending." });
        if (!gemini.Configured) return StatusCode(503, new { code = "setup_needed", error_code = "setup_needed", error = "Gemini setup is needed." });
        var history = History();
        if (history.Count >= 500) return StatusCode(409, new { code = "history_limit", error_code = "history_limit", error = "This session has reached its chat limit. Your history is still available. Sign out to begin a new session." });
        // Bound provider context to complete recent exchanges and the new question.
        var context = history.TakeLast(10).Append(new ChatTurn("user", message)).ToList();
        try
        {
            var reply = await gemini.Reply(context, HttpContext.RequestAborted);
            context.Add(new ChatTurn("model", reply));
            HttpContext.Session.SetString("chat", JsonSerializer.Serialize(history.Append(new ChatTurn("user", message)).Append(new ChatTurn("model", reply))));
            HttpContext.Session.SetString("chat-consent", "1");
            return Json(new { reply });
        }
        catch (ChatException e) { return StatusCode(503, new { code = e.Code, error_code = e.Code, error = e.Message }); }
    }
    [HttpDelete("/portal/assistant")]
    public IActionResult Clear() { return StatusCode(409, new { error = "Sign out to reset your conversation." }); }
    [HttpPost("/portal/assistant/clear")]
    public IActionResult ClearForm() { return RedirectToAction(nameof(Index)); }
}
