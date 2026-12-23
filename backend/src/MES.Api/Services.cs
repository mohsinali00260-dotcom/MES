using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Mail;
using System.Security.Claims;
using System.Text;
using MES.Application;
using MES.Domain;
using MES.Endpoints;
using Microsoft.IdentityModel.Tokens;

public class JwtTokenIssuer(IConfiguration config) : ITokenIssuer
{
    public static SymmetricSecurityKey Key(IConfiguration c)
    {
        var key = c["Jwt:Key"];
        if (key is null || Encoding.UTF8.GetByteCount(key) < 32)
            throw new InvalidOperationException("Set Jwt:Key to a random secret of at least 32 bytes (environment variable Jwt__Key).");
        return new(Encoding.UTF8.GetBytes(key));
    }

    public string Issue(User u, DateTimeOffset expires) => new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
        issuer: "mes", audience: "mes",
        claims: [new Claim(ClaimTypes.NameIdentifier, u.Id.ToString()), new Claim(ClaimTypes.Name, u.Email),
                 new Claim(ClaimTypes.Role, u.Role.ToString()), new Claim(Hosting.StampClaim, u.SecurityStamp)],
        expires: expires.UtcDateTime,
        signingCredentials: new SigningCredentials(Key(config), SecurityAlgorithms.HmacSha256)));
}

public class SmtpEmailSender(IConfiguration config, ILogger<SmtpEmailSender> log) : IEmailSender
{
    public async Task SendAsync(string to, string subject, string body)
    {
        var host = config["Smtp:Host"];
        if (string.IsNullOrEmpty(host))
        {
            // The body is not logged: it can contain a password reset code.
            log.LogWarning("Email to {To} not sent because Smtp:Host is not configured: {Subject}", to, subject);
            return;
        }
        try
        {
            using var client = new SmtpClient(host, config.GetValue("Smtp:Port", 587)) { EnableSsl = config.GetValue("Smtp:Ssl", true) };
            if (config["Smtp:User"] is { Length: > 0 } user) client.Credentials = new NetworkCredential(user, config["Smtp:Password"]);
            await client.SendMailAsync(config["Smtp:From"] ?? "mes@localhost", to, subject, body);
        }
        catch (SmtpException ex) { log.LogError(ex, "Email delivery failed: {Subject}", subject); }
    }
}
