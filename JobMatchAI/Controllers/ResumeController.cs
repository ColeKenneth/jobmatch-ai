using JobMatchAI.Application.DTOs;
using JobMatchAI.Application.Services.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace JobMatchAI.Controllers;

[ApiController]
[Microsoft.AspNetCore.Authorization.Authorize(Roles="Student,Alumni")]
[Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("workflow")]
[Route("api/[controller]")]
public class ResumeController(IResumeParserService resumeParserService) : ControllerBase
{
    [HttpPost("review"), Consumes("multipart/form-data"), RequestSizeLimit(31L * 1024 * 1024)]
    public async Task<IActionResult> Review(IFormFile? file)
    {
        if (file == null || file.Length == 0 || file.Length > 30L * 1024 * 1024 || Path.GetExtension(file.FileName).ToLowerInvariant() is not (".pdf" or ".docx"))
            return BadRequest(new { message = "Choose a readable PDF or DOCX up to 30 MB." });
        try
        {
            await using var stream = file.OpenReadStream();
            var text = await resumeParserService.ExtractTextAsync(stream, file.FileName);
            if (string.IsNullOrWhiteSpace(text) || text.Length > 100000)
                return BadRequest(new { message = "The resume must contain readable text, up to 100,000 characters." });
            return Ok(new { text });
        }
        catch (Exception e) when (e is not OperationCanceledException)
        { return BadRequest(new { message = "Unable to read this resume. Try a text-based PDF or DOCX." }); }
    }

    [HttpPost("extract-skills")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(6L*1024*1024)]
    public async Task<IActionResult> ExtractSkills(IFormFile? file, [FromServices] ISkillExtractorService skillExtractorService)
    {
        if (file == null || file.Length == 0 || file.Length > 5L * 1024 * 1024 || Path.GetExtension(file.FileName).ToLowerInvariant() is not (".pdf" or ".docx"))
        {
            return BadRequest("Please upload a valid PDF or DOCX file.");
        }

        try
        {
            await using var stream = file.OpenReadStream();
            var resumeText = await resumeParserService.ExtractTextAsync(stream, file.FileName);

            if (string.IsNullOrWhiteSpace(resumeText))
            {
                return BadRequest("Could not extract text from the provided document.");
            }

            var extractedData = await skillExtractorService.ExtractSkillsAndMetadataAsync(resumeText);

            var response = new ResumeExtractionResponse(
                FileName: "Resume" + Path.GetExtension(file.FileName).ToLowerInvariant(),
                ExtractedSkills: [.. extractedData.ExtractedSkills.Select(s => s.SkillName)],
                TotalSkillsFound: extractedData.ExtractedSkills.Count
            );

            return Ok(response);
        }
        catch (NotSupportedException ex)
        {
            return BadRequest(ex.Message);
        }
        catch (Exception)
        {
            return StatusCode(500, "Unable to process this resume. Please contact support.");
        }
    }
}