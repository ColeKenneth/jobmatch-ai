using JobMatchAI.Application.DTOs;
using JobMatchAI.Domain.Enums;
using JobMatchAI.Web.Models;
using JobMatchAI.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace JobMatchAI.Web.Controllers;

/// <summary>Staff maintain the skills catalog used for resume skill recognition and vacancy requirements.</summary>
[Authorize(Roles = "Admin,PlacementOfficer")]
public class SkillCatalogController(CareerApi api) : Controller
{
    [HttpGet("/staff/skills")]
    public async Task<IActionResult> Index(string? q)
    {
        ViewData["Portal"] = true;
        ViewData["Title"] = "Skills catalog";
        ViewData["Query"] = q;
        try
        {
            return View(await api.SkillCatalog());
        }
        catch (CareerException e) { TempData["Error"] = e.Message; return View(new List<SkillDto>()); }
    }

    [HttpPost("/staff/skills")]
    public async Task<IActionResult> Add(string? name, Category category, string? description)
    {
        if (Invalid(name, category, description) is string problem)
            TempData["Error"] = problem;
        else
            try
            {
                await api.Save<SkillDto>(HttpMethod.Post, "api/Skills", new SkillDto { Name = name!.Trim(), Category = category, Description = Clean(description) });
                TempData["Success"] = $"{name.Trim()} was added to the catalog.";
            }
            catch (CareerException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/staff/skills/{id:guid}/edit")]
    public async Task<IActionResult> Edit(Guid id, string? name, Category category, string? description)
    {
        if (Invalid(name, category, description) is string problem)
            TempData["Error"] = problem;
        else
            try
            {
                var current = (await api.SkillCatalog()).FirstOrDefault(skill => skill.Id == id);
                if (current == null)
                    TempData["Error"] = "That skill is no longer in the catalog.";
                else
                {
                    await api.Save<object>(HttpMethod.Put, $"api/Skills/{id}", current with { Name = name!.Trim(), Category = category, Description = Clean(description) });
                    TempData["Success"] = "Skill updated.";
                }
            }
            catch (CareerException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/staff/skills/{id:guid}/remove")]
    public async Task<IActionResult> Remove(Guid id)
    {
        try
        {
            await api.Delete($"api/Skills/{id}");
            TempData["Success"] = "Skill removed from the catalog, student profiles and vacancies.";
        }
        catch (CareerException e) { TempData["Error"] = e.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("/staff/skills/starter")]
    public async Task<IActionResult> AddStarter()
    {
        try
        {
            var existing = (await api.SkillCatalog()).Select(skill => skill.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var added = 0;
            foreach (var (name, category, description) in StarterSkills.All.Where(skill => !existing.Contains(skill.Name)))
            {
                await api.Save<SkillDto>(HttpMethod.Post, "api/Skills", new SkillDto { Name = name, Category = category, Description = description });
                added++;
            }
            TempData["Success"] = added == 0 ? "Every starter skill is already in the catalog." : $"Added {added} starter skills. Edit or remove any that do not fit WCC programs.";
        }
        catch (CareerException e) { TempData["Error"] = "Some starter skills could not be added. " + e.Message; }
        return RedirectToAction(nameof(Index));
    }

    private static string? Invalid(string? name, Category category, string? description)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100)
            return "Enter a skill name of up to 100 characters.";
        if (!Enum.IsDefined(category))
            return "Choose a category.";
        if (description?.Length > 500)
            return "Keep the description within 500 characters.";
        return null;
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
