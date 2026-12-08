using System.Security.Claims;
using JobMatchAI.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JobMatchAI.Web.Controllers;

[Authorize(Roles = "Student,Alumni")]
public class ExternalApplicationsController(ExternalApplicationPlans plans) : Controller
{
    [HttpPost("/portal/applications/external/{id:long}/applied")]
    public async Task<IActionResult> Applied(long id, bool confirmed)
    {
        if (!confirmed) return BadRequest("Confirm only after submitting on the external website.");
        try { await plans.MarkApplied(Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!), id); }
        catch (InvalidOperationException) { return NotFound(); }
        TempData["Success"] = "Your personal tracker was updated. The employer has not confirmed this status.";
        return LocalRedirect("/portal/applications");
    }
}
