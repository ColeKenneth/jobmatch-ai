using JobMatchAI.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace JobMatchAI.Web.Controllers;

public record SampleDataStatus(bool Present, int Accounts, int Companies, int Vacancies, int Posts, int Applications);

/// <summary>Staff add or remove the fictional sample records used for demonstrations.</summary>
[Authorize(Roles = "Admin,PlacementOfficer")]
public class SampleDataController(CareerApi api) : Controller
{
    [HttpGet("/staff/sample-data")]
    public async Task<IActionResult> Index()
    {
        ViewData["Portal"] = true;
        ViewData["Title"] = "Sample data";
        SampleDataStatus? status = null;
        try { status = await api.Get<SampleDataStatus>("api/sample-data"); }
        catch (CareerException e) { TempData["Error"] = e.Message; }
        return View(status);
    }

    [HttpPost("/staff/sample-data")]
    public async Task<IActionResult> Add()
    {
        try
        {
            var status = await api.Save<SampleDataStatus>(HttpMethod.Post, "api/sample-data", new { });
            TempData["Success"] = $"Sample data added: {status?.Companies} companies, {status?.Vacancies} vacancies, {status?.Accounts} accounts. Sign-in details are in Data/SAMPLE-ACCOUNTS.txt on the server.";
        }
        catch (CareerException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/staff/sample-data/remove")]
    public async Task<IActionResult> Remove(bool confirm)
    {
        if (!confirm)
        {
            TempData["Error"] = "Tick the confirmation box to remove the sample data.";
            return RedirectToAction(nameof(Index));
        }
        try
        {
            await api.Delete("api/sample-data");
            TempData["Success"] = "Sample data removed. Real accounts and records were not changed.";
        }
        catch (CareerException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(Index));
    }
}
