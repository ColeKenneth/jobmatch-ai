using JobMatchAI.Application.DTOs;
using JobMatchAI.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace JobMatchAI.Web.Controllers;

/// <summary>Staff upload the registrar's roster; student and alumni academic details are checked against it.</summary>
[Authorize(Roles = "Admin,PlacementOfficer")]
public class AcademicRecordsController(CareerApi api) : Controller
{
    [HttpGet("/staff/academic-records")]
    public async Task<IActionResult> Index()
    {
        ViewData["Portal"] = true;
        ViewData["Title"] = "Academic records";
        RosterSummary? summary = null;
        try { summary = await api.Get<RosterSummary>("api/academic-records/summary"); }
        catch (CareerException e) { TempData["Error"] = e.Message; }
        return View(summary);
    }

    [HttpPost("/staff/academic-records"), RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> Upload(IFormFile? file)
    {
        if (file == null || file.Length == 0 || file.Length > 5 * 1024 * 1024 || !Path.GetExtension(file.FileName).Equals(".csv", StringComparison.OrdinalIgnoreCase))
        {
            TempData["Error"] = "Choose the registrar's .csv file (up to 5 MB).";
            return RedirectToAction(nameof(Index));
        }
        try
        {
            var result = await api.UploadRoster(file);
            if (result != null)
            {
                TempData["Success"] = $"Roster imported: {result.Added} added, {result.Updated} updated, {result.Skipped} skipped. {result.ProfilesSynced} profiles were updated to the registrar's details.";
                if (result.Errors.Count > 0)
                    TempData["RosterErrors"] = string.Join("\n", result.Errors);
            }
        }
        catch (CareerException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(Index));
    }

    /// <summary>A blank CSV with the expected columns.</summary>
    [HttpGet("/staff/academic-records/template.csv")]
    public IActionResult Template() =>
        File(System.Text.Encoding.UTF8.GetBytes("Student ID,First name,Last name,Program,Year level,Graduation date,GWA,Status\n22-QC12345,Juan,Dela Cruz,BSIT,Graduating,2026-06-15,1.75,Enrolled\n"),
            "text/csv", "academic-records-template.csv");
}
