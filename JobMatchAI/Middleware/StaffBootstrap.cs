using JobMatchAI.Application.Authentication.Interfaces;
using JobMatchAI.Infrastructure.Data;
using JobMatchAI.Domain.Entities;
using JobMatchAI.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using System.Net.Mail;
namespace JobMatchAI.Middleware;

public static class StaffBootstrap
{
    public static async Task Run(AppDbContext db, IPasswordHasher hasher)
    {
        Console.Write("Staff email: ");
        var email = CleanLine(Console.ReadLine());
        if (!MailAddress.TryCreate(email, out _) || await db.Users.AnyAsync(x => x.Email.ToLower() == email))
            throw new InvalidOperationException("Enter a valid, unused email. Existing accounts are never silently promoted.");
        Console.Write("Full display name: ");
        var name = (Console.ReadLine() ?? "").Trim();
        Console.Write("Role [1 Admin / 2 Placement Officer]: ");
        var role = Console.ReadLine();
        if (role is not ("1" or "2") || name.Length is < 2 or > 100)
            throw new InvalidOperationException("Choose a valid staff role and display name.");
        Console.Write("Password (minimum 12 characters, hidden): ");
        var password = ReadPassword();
        Console.Write("Confirm password: ");
        var confirm = ReadPassword();
        if (password.Length < 12 || password != confirm)
            throw new InvalidOperationException("Passwords must match and contain at least 12 characters.");
        var user = new User { FirstName = name, LastName = "Staff", Email = email, Role = role == "1" ? UserRole.Admin : UserRole.PlacementOfficer, PasswordHash = hasher.Hash(password), IsActive = true };
        db.Users.Add(user);
        db.WorkflowAudits.Add(new WorkflowAudit { ActorUserId = user.Id, Action = "Staff account created locally", Target = user.Id.ToString() });
        await db.SaveChangesAsync();
        Console.WriteLine("Staff account created. Sign in through the website.");
    }
    /// <summary>
    /// Sets a new password for an existing Admin or Placement Officer account. Runs only on the server's own console
    /// (launcher option R), so staff passwords never go through email or a web form. Existing sessions end, because
    /// the new password changes the credential stamp in every older sign-in token.
    /// </summary>
    public static async Task ResetPassword(AppDbContext db, IPasswordHasher hasher)
    {
        Console.Write("Staff email: ");
        var email = CleanLine(Console.ReadLine());
        var user = await db.Users.SingleOrDefaultAsync(x => x.Email.ToLower() == email);
        if (user == null || user.Role is not (UserRole.Admin or UserRole.PlacementOfficer))
            throw new InvalidOperationException("No Admin or Placement Officer account uses that email. Students, alumni and employers use Forgot password on the sign-in page.");
        Console.Write("New password (minimum 12 characters, hidden): ");
        var password = ReadPassword();
        Console.Write("Confirm new password: ");
        var confirm = ReadPassword();
        if (password.Length < 12 || password != confirm)
            throw new InvalidOperationException("Passwords must match and contain at least 12 characters.");
        user.PasswordHash = hasher.Hash(password);
        user.UpdatedAt = DateTime.UtcNow;
        foreach (var token in db.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAt == null))
            token.RevokedAt = DateTime.UtcNow;
        db.WorkflowAudits.Add(new WorkflowAudit { ActorUserId = user.Id, Action = "Staff password reset locally", Target = user.Id.ToString() });
        await db.SaveChangesAsync();
        Console.WriteLine($"Password changed for {user.Email}. Any open sessions for this account were signed out.");
    }

    /// <summary>Trims the line and drops a byte-order mark that some shells add to piped input.</summary>
    static string CleanLine(string? line) => (line ?? "").Trim().Trim('﻿').Trim().ToLowerInvariant();

    static string ReadPassword()
    {
        if (Console.IsInputRedirected)
            return Console.ReadLine() ?? "";
        var text = new System.Text.StringBuilder();
        while (true)
        {
            var k = Console.ReadKey(true);
            if (k.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return text.ToString();
            }
            if (k.Key == ConsoleKey.Backspace)
            {
                if (text.Length > 0)
                    text.Length--;
            }
            else if (!char.IsControl(k.KeyChar))
                text.Append(k.KeyChar);
        }
    }
}
