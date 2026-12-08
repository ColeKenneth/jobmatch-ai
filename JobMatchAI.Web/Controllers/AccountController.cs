using System.Globalization;
using System.Security.Claims;
using JobMatchAI.Application.Authentication.DTOs;
using JobMatchAI.Domain.Enums;
using JobMatchAI.Web.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace JobMatchAI.Web.Controllers;

public class AccountController(IHttpClientFactory clients) : Controller
{
    [HttpGet("/login")] public IActionResult Login() { if (User.Identity?.IsAuthenticated == true) return LocalRedirect("/dashboard"); ViewData["Title"] = "Login"; return View(new LoginForm()); }
    [HttpPost("/login")]
    public async Task<IActionResult> Login(LoginForm form, string? returnUrl)
    {
        ViewData["Title"] = "Login";
        if (!ModelState.IsValid) return View(form);
        // After signing in, return to the page that asked for it (local pages only, to prevent open redirects).
        return await Authenticate("api/Auth/login", new LoginRequest { Email = form.Email, Password = form.Password }, "Login", form,
            !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) && !returnUrl.StartsWith("/login", StringComparison.OrdinalIgnoreCase) ? returnUrl : null);
    }
    [HttpGet("/register")] public IActionResult Register() { if (User.Identity?.IsAuthenticated == true) return LocalRedirect("/dashboard"); ViewData["Title"] = "Register"; return View(new RegisterForm()); }
    [HttpPost("/register")]
    public async Task<IActionResult> Register(RegisterForm form)
    {
        ViewData["Title"] = "Register";
        if (form.Role is not (UserRole.Student or UserRole.Alumni or UserRole.Employer)) ModelState.AddModelError("Role", "Choose Student, Alumni, or Employer.");
        if (!ModelState.IsValid) return View(form);
        var body = new RegisterRequest { FirstName = form.FirstName, MiddleName = form.MiddleName, LastName = form.LastName, Email = form.Email, Password = form.Password, Role = form.Role, PrivacyAccepted = form.PrivacyAccepted, VerificationId = form.VerificationId, VerificationCode = form.VerificationCode };
        return await Authenticate("api/Auth/register", body, "Register", form);
    }
    [HttpPost("/registration/code")]
    public async Task<IActionResult> RegistrationCode(string email, bool privacyAccepted, string? verificationId, bool json = false)
    {
        var form = new RegisterForm { Email = email ?? "", PrivacyAccepted = privacyAccepted, VerificationId = Guid.TryParseExact(verificationId, "N", out _) ? verificationId! : "" };
        if (!privacyAccepted || string.IsNullOrWhiteSpace(email) || email.Length > 255 || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
        { ModelState.AddModelError("", "Enter a valid email and acknowledge the privacy notice."); return json ? BadRequest(new { message = "Enter a valid email and acknowledge the privacy notice." }) : View("Register", form); }
        try
        {
            using var client = clients.CreateClient("CareerApi");
            client.Timeout = TimeSpan.FromSeconds(45);
            using var response = await client.PostAsJsonAsync("api/Auth/registration-code", new { email, privacyAccepted });
            if (response.IsSuccessStatusCode)
            {
                var data = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
                form.VerificationId = data.GetProperty("verificationId").GetString() ?? "";
                ModelState.Remove(nameof(RegisterForm.VerificationId));
                ViewData["CodeSentNow"] = true;
            }
            else if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
            {
                const string message = "This email already has an account. Sign in or use Forgot password instead.";
                ModelState.AddModelError("", message);
                form.VerificationId = "";
                if (json) return Conflict(new { code = "email_already_registered", message });
            }
            else if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
            {
                var delay = response.Headers.RetryAfter?.Delta;
                ModelState.AddModelError("", delay is { } wait
                    ? $"No new code was sent. Please wait {Math.Ceiling(wait.TotalSeconds)} seconds before requesting another code."
                    : "No new code was sent. Too many code requests. Please try again later.");
            }
            else if (response.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable &&
                     response.Content.Headers.ContentType?.MediaType == "application/json")
            {
                var error = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
                var code = error.TryGetProperty("code", out var value) ? value.GetString() : null;
                ModelState.AddModelError("", code == "mail_not_configured"
                    ? "Verification email is not set up. Ask the JobMatchAI administrator to configure the email sender."
                    : "The mail server could not send the verification code. Ask the JobMatchAI administrator to check the sender settings and connection.");
            }
            else ModelState.AddModelError("", "Email verification is temporarily unavailable. Please try again shortly.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        { ModelState.AddModelError("", "Email verification is unavailable. Contact the administrator."); }
        if (json)
        {
            if (ViewData["CodeSentNow"] is true) return Json(new { verificationId = form.VerificationId });
            return BadRequest(new { message = string.Join(" ", ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage)) });
        }
        return View("Register", form);
    }
    private async Task<IActionResult> Authenticate(string path, object body, string view, object form, string? returnUrl = null)
    {
        try
        {
            using var response = await clients.CreateClient("CareerApi").PostAsJsonAsync(path, body);
            if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests) { ModelState.AddModelError("", "Too many attempts from this device. Wait one minute, then try again."); return View(view, form); }
            if (view == "Register" && response.StatusCode == System.Net.HttpStatusCode.Conflict) { ModelState.AddModelError("", "This email already has an account. Sign in or reset your password."); return View(view, form); }
            if (!response.IsSuccessStatusCode) { ModelState.AddModelError("", view == "Register" ? "Registration could not be completed. Check the code and details, or request a new code if it expired or was already used." : "Unable to sign in. Check your email and password, or contact the Placement Office."); return View(view, form); }
            var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
            if (auth == null || string.IsNullOrWhiteSpace(auth.Token) || auth.UserId == Guid.Empty || auth.ExpiresAt <= DateTime.UtcNow)
            { ModelState.AddModelError("", "The sign-in response was incomplete. Please try again."); return View(view, form); }
            var claims = new[] { new Claim(ClaimTypes.NameIdentifier, auth.UserId.ToString()), new Claim(ClaimTypes.Name, auth.FullName), new Claim(ClaimTypes.Email, auth.Email), new Claim(ClaimTypes.Role, auth.Role) };
            var props = new AuthenticationProperties { IsPersistent = false, ExpiresUtc = new DateTimeOffset(DateTime.SpecifyKind(auth.ExpiresAt, DateTimeKind.Utc)), AllowRefresh = false };
            props.StoreTokens([new AuthenticationToken { Name = "access_token", Value = auth.Token }]);
            HttpContext.Session.Clear();
            await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)), props);
            if (view == "Register" && form is RegisterForm registration && auth.Role == "Student" && !string.IsNullOrWhiteSpace(registration.Program))
            {
                try
                {
                    using var careerRequest = new HttpRequestMessage(HttpMethod.Post, "api/Students/career-profile");
                    careerRequest.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", auth.Token);
                    careerRequest.Content = JsonContent.Create(new { Program = registration.Program });
                    using var careerResponse = await clients.CreateClient("CareerApi").SendAsync(careerRequest);
                    if (!careerResponse.IsSuccessStatusCode) TempData["Error"] = "Account created. Please select your career program in your profile.";
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                { TempData["Error"] = "Account created. Please select your career program in your profile."; }
            }
            return LocalRedirect(view == "Register" ? "/portal/profile-photo" : returnUrl ?? "/dashboard");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        { ModelState.AddModelError("", "The career service is unavailable. Please try again shortly."); return View(view, form); }
    }
    // ---------- Forgot password: request a code, then set a new password ----------
    [HttpGet("/forgot-password")]
    public IActionResult ForgotPassword() { ViewData["Title"] = "Reset password"; return View(new ResetPasswordForm()); }

    [HttpPost("/forgot-password/code")]
    public async Task<IActionResult> ResetCode(string? email, string? verificationId)
    {
        ViewData["Title"] = "Reset password";
        var form = new ResetPasswordForm { Email = email?.Trim() ?? "", VerificationId = Guid.TryParseExact(verificationId, "N", out _) ? verificationId! : "" };
        if (string.IsNullOrWhiteSpace(email) || email.Length > 255 || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
        { ModelState.AddModelError("", "Enter the email address you use to sign in."); return View("ForgotPassword", form); }
        try
        {
            using var client = clients.CreateClient("CareerApi");
            client.Timeout = TimeSpan.FromSeconds(45);
            using var response = await client.PostAsJsonAsync("api/Auth/password-reset-code", new { email = form.Email });
            if (response.IsSuccessStatusCode)
            {
                form.VerificationId = (await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("verificationId").GetString() ?? "";
                ModelState.Remove(nameof(ResetPasswordForm.VerificationId));
                ViewData["CodeSentNow"] = true;
            }
            else if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                ModelState.AddModelError("", response.Headers.RetryAfter?.Delta is { } wait
                    ? $"No new code was sent. Please wait {Math.Ceiling(wait.TotalSeconds)} seconds before requesting another code."
                    : "Too many attempts from this device. Wait one minute, then try again.");
            else ModelState.AddModelError("", "Unable to send a code right now. Try again shortly. If it keeps failing, contact the Placement Office.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        { ModelState.AddModelError("", "Password reset is unavailable right now. Please try again shortly."); }
        return View("ForgotPassword", form);
    }

    [HttpPost("/forgot-password")]
    public async Task<IActionResult> ResetPassword(ResetPasswordForm form)
    {
        ViewData["Title"] = "Reset password";
        if (!ModelState.IsValid) return View("ForgotPassword", form);
        try
        {
            using var response = await clients.CreateClient("CareerApi").PostAsJsonAsync("api/Auth/reset-password",
                new { email = form.Email, verificationId = form.VerificationId, verificationCode = form.VerificationCode, newPassword = form.NewPassword });
            if (response.IsSuccessStatusCode)
            {
                TempData["Success"] = "Your password was changed. Sign in with your new password. Any other devices were signed out.";
                return LocalRedirect("/login");
            }
            ModelState.AddModelError("", response.StatusCode == System.Net.HttpStatusCode.TooManyRequests
                ? "Too many attempts from this device. Wait one minute, then try again."
                : "The code is invalid, expired, or already used. Request a new code.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        { ModelState.AddModelError("", "Password reset is unavailable right now. Please try again shortly."); }
        return View("ForgotPassword", form);
    }

    [Authorize, HttpPost("/logout")]
    public async Task<IActionResult> Logout()
    { HttpContext.Session.Clear(); await HttpContext.SignOutAsync(); return LocalRedirect("/"); }
    [HttpGet("/access-denied")] public IActionResult AccessDenied() { Response.StatusCode = 403; ViewData["Message"] = "Your account does not have access to this page."; return View("Error"); }
}
