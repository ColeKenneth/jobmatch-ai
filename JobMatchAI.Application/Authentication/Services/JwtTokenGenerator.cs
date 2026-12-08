using JobMatchAI.Application.Authentication.Interfaces;
using JobMatchAI.Domain.Entities;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;

namespace JobMatchAI.Application.Authentication.Services
{
    public class JwtTokenGenerator(IConfiguration config) : IJwtTokenGenerator
    {
        public const string CredentialStampClaim = "cred";

        /// <summary>
        /// A short fingerprint of the password hash. Tokens carry it, and the API rejects a token whose stamp no
        /// longer matches, so changing or resetting a password signs out every existing session.
        /// </summary>
        public static string CredentialStamp(string passwordHash) =>
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(passwordHash)))[..16];

        public (string Token, DateTime ExpiresAt) GenerateToken(User user)
        {
            var minutes = int.Parse(config["Jwt:ExpiryMinutes"]!);
            if (user.Role is JobMatchAI.Domain.Enums.UserRole.Admin or JobMatchAI.Domain.Enums.UserRole.PlacementOfficer)
                minutes = Math.Min(minutes, 15);
            var expiresAt = DateTime.UtcNow.AddMinutes(minutes);

            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config["Jwt:Key"]!));

            var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

            var claims = new[]
            {
                new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, user.Email),
                new Claim(ClaimTypes.Role, user.Role.ToString()),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
                new Claim(CredentialStampClaim, CredentialStamp(user.PasswordHash))
            };

            var token = new JwtSecurityToken(
                issuer: config["Jwt:Issuer"],
                audience: config["Jwt:Audience"],
                claims: claims,
                expires: expiresAt,
                signingCredentials: credentials);

            return (new JwtSecurityTokenHandler().WriteToken(token), expiresAt);
        }
    }
}
