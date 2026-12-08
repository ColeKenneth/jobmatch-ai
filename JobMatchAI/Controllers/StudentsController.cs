using JobMatchAI.Application.DTOs;
using JobMatchAI.Application.Services.Implementations;
using JobMatchAI.Application.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using JobMatchAI.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using JobMatchAI.Extensions;

namespace JobMatchAI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class StudentsController(IStudentService studentService) : ControllerBase
    {
        [HttpPost("career-profile")]
        [Authorize(Roles = "Student")]
        public async Task<IActionResult> CareerProfile([FromBody] CareerProgramRequest input, [FromServices] AppDbContext db, CancellationToken ct)
        {
            var uid = User.GetUserId();
            var program = JobMatchAI.Domain.AcademicPrograms.Canonical(input.Program);
            if (!string.IsNullOrWhiteSpace(input.Program) && !JobMatchAI.Domain.AcademicPrograms.All.Any(p => p.Code == program))
                return BadRequest(new { message = "Choose a listed program or Other." });
            var current = await db.Students.SingleOrDefaultAsync(s => s.UserId == uid, ct);
            if (current == null)
            {
                current = new JobMatchAI.Domain.Entities.Student { UserId = uid, StudentIdNumber = "CAREER-" + uid.ToString("N")[..23], Program = program, Gwa = 0, YearLevel = (JobMatchAI.Domain.Enums.YearLevel)0 };
                db.Students.Add(current);
            }
            else if (current.StudentIdNumber.StartsWith("CAREER-", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(program)) current.Program = program;
            await db.SaveChangesAsync(ct);
            return Ok(new { current.Id });
        }
        public sealed record CareerProgramRequest(string? Program);

        [HttpGet]
        [Authorize(Roles = "Admin")]
        [ProducesResponseType(typeof(IEnumerable<StudentDto>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        public async Task<ActionResult<IEnumerable<StudentDto>>> GetAll()
        {
            var students = await studentService.GetAllAsync();
            return Ok(students.Select(s => s with { ResumeFilePath = null, ResumeText = null }));
        }

        [HttpGet("{id:guid}")]
        [ProducesResponseType(typeof(StudentDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<ActionResult<StudentDto>> GetById(Guid id)
        {
            var student = await studentService.GetByIdAsync(id);
            return student is null ? NotFound() : Ok(student.UserId == User.GetUserId() && User.IsInRole("Student")
                ? student : student with { ResumeFilePath = null, ResumeText = null });
        }

        [HttpGet("user/{userId:guid}")]
        [ProducesResponseType(typeof(StudentDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<ActionResult<StudentDto>> GetByUserId(Guid userId)
        {
            var student = await studentService.GetByUserIdAsync(userId);
            return student is null ? NotFound() : Ok(student.UserId == User.GetUserId() && User.IsInRole("Student")
                ? student : student with { ResumeFilePath = null, ResumeText = null });
        }

        [HttpGet("number/{studentIdNumber}")]
        [ProducesResponseType(typeof(StudentDto), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<ActionResult<StudentDto>> GetByStudentNumber(string studentIdNumber)
        {
            var student = await studentService.GetByStudentIdNumberAsync(studentIdNumber);
            return student is null ? NotFound() : Ok(student.UserId == User.GetUserId() && User.IsInRole("Student")
                ? student : student with { ResumeFilePath = null, ResumeText = null });
        }

        [HttpPost]
        [Authorize(Roles = "Admin,Student")]
        [ProducesResponseType(typeof(StudentDto), StatusCodes.Status201Created)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        public async Task<ActionResult<StudentDto>> Create([FromBody] StudentDto dto)
        {
            var created = await studentService.CreateAsync(dto);
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created with { ResumeFilePath = null, ResumeText = null });
        }

        [HttpPut("{id:guid}")]
        [Authorize(Roles = "Admin,Student")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Update(Guid id, [FromBody] StudentDto dto)
        {
            await studentService.UpdateAsync(id, dto);
            return NoContent();
        }

        [HttpPost("{id:guid}/upload-resume")]
        [Authorize(Roles = "Admin,Student")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> UploadResume(Guid id, IFormFile? file, [FromServices] IResumeParserService parserService,
            [FromServices] AppDbContext db, [FromServices] ISkillNormalizationService normalization, CancellationToken ct, [FromForm] bool useAi = false, [FromForm] bool shareNewSkills = false)
        {
            if (file == null || file.Length == 0)
            {
                return BadRequest("No file uploaded.");
            }

            const long maxFileSize = 30 * 1024 * 1024;
            if (file.Length > maxFileSize)
            {
                return BadRequest("File size exceeds the 30MB limit.");
            }

            var allowedExtensions = new[] { ".pdf", ".docx" };
            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();

            if (!allowedExtensions.Contains(extension))
            {
                return BadRequest("Invalid file type uploaded. Only PDF and DOCX are allowed.");
            }

            try
            {
                await using var stream = file.OpenReadStream();
                var extractedText = await parserService.ExtractTextAsync(stream, file.FileName);

                if (string.IsNullOrWhiteSpace(extractedText))
                {
                    return BadRequest("Could not extract text from the file. Please ensure it is not a scanned image.");
                }

                if (extractedText.Length > 100000)
                    return BadRequest("Extracted resume text exceeds 100,000 characters.");

                var ai = await ResumeUploadAnalysis.TrySkillsAsync(HttpContext, extractedText, useAi, ct);
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                var catalog = await db.Skills.Select(skill => skill.Name).ToListAsync(ct);
                var mapped = ResumeSkillDiscovery.Discover(extractedText, catalog, ai);
                await normalization.NormalizeAndLinkSkillAsync(id, shareNewSkills ? mapped : mapped.Where(n => catalog.Contains(n, StringComparer.OrdinalIgnoreCase)), ct);
                var candidate = await db.Students.SingleAsync(x => x.Id == id, ct);
                if (candidate.StudentIdNumber.StartsWith("CAREER-", StringComparison.Ordinal) && string.IsNullOrWhiteSpace(candidate.Program) && ResumeSkillDiscovery.MissingProgram(extractedText) is { } program)
                {
                    candidate.Program = program;
                    await db.SaveChangesAsync(ct);
                }
                await studentService.UpdateResumeAsync(id, "Resume" + extension, extractedText);
                await transaction.CommitAsync(ct);
                return Ok(new { message = "Resume uploaded successfully.", textLength = extractedText.Length });
            }
            catch (NotSupportedException ex)
            {
                return BadRequest(ex.Message);
            }
            catch (Exception)
            {
                return StatusCode(500, "An error occurred while processing the file.");
            }
            
        }

        [HttpPut("{id:guid}/resume")]
        [Authorize(Roles = "Admin,Student")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> UpdateResume(Guid id, [FromBody] UpdateResumeRequest request)
        {
            await studentService.UpdateResumeAsync(id, request.FilePath, request.ResumeText);
            return NoContent();
        }

        [HttpDelete("{id:guid}")]
        [Authorize(Roles = "Admin")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Delete(Guid id)
        {
            await studentService.DeleteAsync(id);
            return NoContent();
        }
    }
}
