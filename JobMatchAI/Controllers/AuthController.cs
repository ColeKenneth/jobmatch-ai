using JobMatchAI.Application.Authentication.DTOs;
using JobMatchAI.Application.Authentication.Interfaces;
using JobMatchAI.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace JobMatchAI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("authentication")]
    public class AuthController(IAuthService authService, JobMatchAI.Security.RegistrationVerification verification,
        JobMatchAI.Infrastructure.Data.AppDbContext db, IPasswordHasher hasher, ILogger<AuthController> logger) : ControllerBase
    {
        // Staff passwords are not reset by email; an administrator resets them.
        private static readonly JobMatchAI.Domain.Enums.UserRole[] SelfServiceRoles =
            [JobMatchAI.Domain.Enums.UserRole.Student, JobMatchAI.Domain.Enums.UserRole.Alumni, JobMatchAI.Domain.Enums.UserRole.Employer];

        private Task<JobMatchAI.Domain.Entities.User?> ResettableUser(string email)
        {
            var normalized = email.Trim().ToLowerInvariant();
            return Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleOrDefaultAsync(db.Users,
                u => u.Email.ToLower() == normalized && u.IsActive && SelfServiceRoles.Contains(u.Role));
        }

        private Task<bool> RegisteredEmail(string email)
        {
            var normalized = email.Trim().ToLowerInvariant();
            return Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(db.Users, u => u.Email.ToLower() == normalized);
        }

        /// <summary>
        /// Sends a six-digit reset code. The response is the same whether or not the email has an account, so the
        /// form can't be used to find out who is registered.
        /// </summary>
        [HttpPost("password-reset-code"), AllowAnonymous]
        public async Task<IActionResult> ResetCode([FromBody] ResetCodeRequest request)
        {
            if (await ResettableUser(request.Email) == null)
                return Ok(new { verificationId = JobMatchAI.Security.RegistrationVerification.DecoyId() });
            try { return Ok(new { verificationId = await verification.Issue(request.Email, JobMatchAI.Security.RegistrationVerification.ResetPurpose) }); }
            catch (RegistrationCodeThrottledException ex)
            {
                Response.Headers.RetryAfter = ex.RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return StatusCode(429, new { code = "retry_later" });
            }
            catch (RegistrationMailNotConfiguredException) { return StatusCode(503, new { code = "mail_not_configured" }); }
            catch (Exception ex) when (ex is System.Net.Mail.SmtpException or TimeoutException) { return StatusCode(503, new { code = "mail_delivery_failed" }); }
        }

        /// <summary>Sets a new password with a valid reset code, then signs the account out everywhere.</summary>
        [HttpPost("reset-password"), AllowAnonymous]
        public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request)
        {
            const string invalid = "The reset code is invalid, expired, or already used. Request a new code.";
            if (!await verification.Consume(request.Email, request.VerificationId, request.VerificationCode, JobMatchAI.Security.RegistrationVerification.ResetPurpose))
                return BadRequest(new { message = invalid });
            var user = await ResettableUser(request.Email);
            if (user == null)
                return BadRequest(new { message = invalid });
            var tracked = await db.Users.FindAsync(user.Id);
            tracked!.PasswordHash = hasher.Hash(request.NewPassword);
            tracked.UpdatedAt = DateTime.UtcNow;
            foreach (var token in db.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAt == null))
                token.RevokedAt = DateTime.UtcNow;
            db.WorkflowAudits.Add(new JobMatchAI.Domain.Entities.WorkflowAudit { ActorUserId = user.Id, Action = "Password reset by email code", Target = user.Id.ToString() });
            await db.SaveChangesAsync();
            logger.LogInformation("Password reset for user {UserId}", user.Id);
            return NoContent();
        }

        [HttpPost("register")]
        [AllowAnonymous]
        [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        public async Task<ActionResult<AuthResponse>> Register([FromBody] RegisterRequest request)
        {
            if (request.Role is not (JobMatchAI.Domain.Enums.UserRole.Student or JobMatchAI.Domain.Enums.UserRole.Alumni or JobMatchAI.Domain.Enums.UserRole.Employer)) return BadRequest(new { message = "Public registration supports Student, Alumni and Employer only." });
            if (!request.PrivacyAccepted) return BadRequest(new { message = "Read and acknowledge the privacy notice." });
            if (await RegisteredEmail(request.Email)) return Conflict(new { code = "email_already_registered", message = "An account already uses this email. Sign in or reset your password." });
            if (!await verification.Consume(request.Email, request.VerificationId, request.VerificationCode)) return BadRequest(new { message = "The verification code is invalid, expired, or already used. Request a new code." });
            var response = await authService.RegisterAsync(request);
            await verification.RecordAcknowledgement(response.UserId);
            return Ok(response);
        }

        [HttpPost("registration-code"), AllowAnonymous]
        public async Task<IActionResult> Code([FromBody] JobMatchAI.Security.CodeRequest request)
        {
            if (!request.PrivacyAccepted) return BadRequest(new { message = "Read and acknowledge the privacy notice." });
            if (await RegisteredEmail(request.Email)) return Conflict(new { code = "email_already_registered", message = "An account already uses this email. Sign in or reset your password." });
            try { return Ok(new { verificationId = await verification.Issue(request.Email) }); }
            catch (RegistrationCodeThrottledException ex)
            {
                Response.Headers.RetryAfter = ex.RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return StatusCode(429, new { code = "retry_later" });
            }
            catch (RegistrationMailNotConfiguredException)
            {
                return StatusCode(503, new { code = "mail_not_configured" });
            }
            catch (Exception ex) when (ex is System.Net.Mail.SmtpException or TimeoutException)
            {
                return StatusCode(503, new { code = "mail_delivery_failed" });
            }
        }

        [HttpPost("login")]
        [AllowAnonymous]
        [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        public async Task<ActionResult<AuthResponse>> Login([FromBody] LoginRequest request)
        {
            var response = await authService.LoginAsync(request);
            return Ok(response);
        }

        [HttpPost("refresh")]
        [AllowAnonymous]
        [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        public async Task<ActionResult<AuthResponse>> Refresh([FromBody] RefreshTokenRequest request)
        {
            var response = await authService.RefreshTokenAsync(request.RefreshToken);
            return Ok(response);
        }

        [HttpPost("logout")]
        [Authorize]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> Logout([FromBody] RefreshTokenRequest request)
        {
            await authService.RevokeTokenAsync(request.RefreshToken);
            return NoContent();
        }
    }

    public record ResetCodeRequest([System.ComponentModel.DataAnnotations.Required, System.ComponentModel.DataAnnotations.EmailAddress, System.ComponentModel.DataAnnotations.StringLength(255)] string Email);

    public record ResetPasswordRequest(
        [System.ComponentModel.DataAnnotations.Required, System.ComponentModel.DataAnnotations.EmailAddress, System.ComponentModel.DataAnnotations.StringLength(255)] string Email,
        string? VerificationId, string? VerificationCode,
        [System.ComponentModel.DataAnnotations.Required, System.ComponentModel.DataAnnotations.StringLength(100, MinimumLength = 8, ErrorMessage = "Password must be between 8 and 100 characters.")] string NewPassword);
}
