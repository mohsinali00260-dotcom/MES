using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using MES.Domain;
namespace MES.Application;

public static class Perm
{
    public const string UsersManage = "users.manage", MasterView = "masterdata.view", MasterManage = "masterdata.manage",
        ProductionView = "production.view", ProductionManage = "production.manage", ProductionRecord = "production.record", ProductionApprove = "production.approve",
        MachinesManage = "machines.manage", QualityView = "quality.view", QualityRecord = "quality.record", QualityManage = "quality.manage",
        DowntimeRecord = "downtime.record", InventoryView = "inventory.view", InventoryManage = "inventory.manage",
        MaintenanceView = "maintenance.view", MaintenanceRequest = "maintenance.request", MaintenanceManage = "maintenance.manage",
        WorkforceManage = "workforce.manage", ReportsView = "reports.view", AuditView = "audit.view";

    public static readonly string[] All = typeof(Perm).GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).ToArray();

    private static readonly string[] Views = [MasterView, ProductionView, QualityView, InventoryView, MaintenanceView, ReportsView];

    private static readonly Dictionary<Role, string[]> Map = new()
    {
        [Role.SuperAdmin] = All,
        [Role.PlantManager] = [.. Views, MasterManage, MachinesManage, ProductionManage, ProductionApprove, WorkforceManage, AuditView],
        [Role.ProductionManager] = [.. Views, ProductionManage, ProductionApprove, ProductionRecord, DowntimeRecord, WorkforceManage, MaintenanceRequest],
        [Role.ProductionSupervisor] = [.. Views, ProductionManage, ProductionRecord, DowntimeRecord, WorkforceManage, MaintenanceRequest],
        [Role.MachineOperator] = [MasterView, ProductionView, ProductionRecord, DowntimeRecord, MaintenanceRequest],
        [Role.QualityInspector] = [MasterView, ProductionView, QualityView, QualityRecord, QualityManage],
        [Role.MaintenanceEngineer] = [MasterView, ProductionView, MaintenanceView, MaintenanceRequest, MaintenanceManage, DowntimeRecord, MachinesManage],
        [Role.InventoryManager] = [MasterView, ProductionView, InventoryView, InventoryManage, ReportsView],
        [Role.Management] = [.. Views],
    };

    public static IReadOnlyList<string> For(Role role) => Map[role];
    public static bool Has(Role role, string permission) => Map[role].Contains(permission);
}

public class AuthOptions
{
    public int SessionMinutes { get; set; } = 480;
    public int MaxFailedLogins { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
    public int ResetTokenMinutes { get; set; } = 30;
    public int MinPasswordLength { get; set; } = 10;
    public bool RequireDigit { get; set; } = true;
    public bool RequireUppercase { get; set; } = true;
}

public static class Passwords
{
    private const int Iterations = 210_000;
    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA512, 32);
        return $"{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(key)}";
    }
    public static bool Verify(string password, string hash)
    {
        var parts = hash.Split('.');
        if (parts.Length != 3) return false;
        var key = Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(parts[1]), int.Parse(parts[0]), HashAlgorithmName.SHA512, 32);
        return CryptographicOperations.FixedTimeEquals(key, Convert.FromBase64String(parts[2]));
    }
    public static void CheckPolicy(string password, AuthOptions o)
    {
        Fail.When(password.Length < o.MinPasswordLength, $"Password must be at least {o.MinPasswordLength} characters.");
        Fail.When(o.RequireDigit && !password.Any(char.IsDigit), "Password must contain a digit.");
        Fail.When(o.RequireUppercase && !password.Any(char.IsUpper), "Password must contain an uppercase letter.");
    }
}

public interface ITokenIssuer { string Issue(User user, DateTimeOffset expires); }
public interface IEmailSender { Task SendAsync(string to, string subject, string body); }

public class LoginRequest { [Required] public string Email { get; set; } = ""; [Required] public string Password { get; set; } = ""; }
public class ForgotRequest { [Required] public string Email { get; set; } = ""; }
public class ResetRequest { [Required] public string Email { get; set; } = ""; [Required] public string Token { get; set; } = ""; [Required] public string NewPassword { get; set; } = ""; }
public class UserInput
{
    [Required, EmailAddress] public string Email { get; set; } = "";
    [Required, MaxLength(100)] public string FullName { get; set; } = "";
    public Role Role { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Required when creating; optional when updating.</summary>
    public string? Password { get; set; }
}
public record Session(string Token, DateTimeOffset Expires, Guid UserId, string FullName, string Role, IReadOnlyList<string> Permissions);

public class AuthService(IStore store, Audit audit, ITokenIssuer tokens, IEmailSender email, AuthOptions options, TimeProvider clock, ICurrentUser me)
{
    private static string Norm(string e) => e.Trim().ToLowerInvariant();
    private static string Sha(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    private Task<User?> Find(string mail) => store.FirstAsync(store.Query<User>().Where(u => u.Email == Norm(mail)));

    public async Task<Session> LoginAsync(LoginRequest r, string? ip)
    {
        Validation.Validate(r);
        var now = clock.GetUtcNow();
        var user = await Find(r.Email);
        var locked = user?.LockedUntil > now;
        var ok = user is { IsActive: true } && !locked && Passwords.Verify(r.Password, user.PasswordHash);
        store.Add(new LoginActivity { Email = Norm(r.Email), Succeeded = ok, IpAddress = ip });
        if (!ok)
        {
            if (user is not null && !locked && ++user.FailedLogins >= options.MaxFailedLogins)
            {
                user.LockedUntil = now.AddMinutes(options.LockoutMinutes);
                user.FailedLogins = 0;
            }
            await store.SaveAsync();
            // Same message for every failure so accounts cannot be discovered.
            throw Fail.Unauthorized("Invalid credentials, or the account is temporarily locked.");
        }
        user!.FailedLogins = 0;
        user.LockedUntil = null;
        await store.SaveAsync();
        var expires = now.AddMinutes(options.SessionMinutes);
        return new(tokens.Issue(user, expires), expires, user.Id, user.FullName, user.Role.ToString(), Perm.For(user.Role));
    }

    /// <summary>Rotating the stamp invalidates every token already issued to the user.</summary>
    public async Task LogoutAsync()
    {
        var user = await store.GetAsync<User>(me.Id ?? throw Fail.Unauthorized("Not signed in."));
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await store.SaveAsync();
    }

    public async Task ForgotAsync(ForgotRequest r)
    {
        Validation.Validate(r);
        var user = await Find(r.Email);
        if (user is not { IsActive: true }) return; // do not reveal whether the account exists
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        user.ResetTokenHash = Sha(token);
        user.ResetTokenExpires = clock.GetUtcNow().AddMinutes(options.ResetTokenMinutes);
        await store.SaveAsync();
        await email.SendAsync(user.Email, "MES password reset", $"Your password reset code (valid {options.ResetTokenMinutes} minutes): {token}");
    }

    public async Task ResetAsync(ResetRequest r)
    {
        Validation.Validate(r);
        var user = await Find(r.Email);
        if (user?.ResetTokenHash is null || user.ResetTokenExpires < clock.GetUtcNow() || user.ResetTokenHash != Sha(r.Token.Trim()))
            throw Fail.Invalid("The reset code is invalid or has expired.");
        Passwords.CheckPolicy(r.NewPassword, options);
        user.PasswordHash = Passwords.Hash(r.NewPassword);
        user.ResetTokenHash = null;
        user.LockedUntil = null;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        audit.Updated(user, Audit.Snapshot(user), "PasswordReset");
        await store.SaveAsync();
    }

    public async Task<User> SaveUserAsync(Guid? id, UserInput r)
    {
        Validation.Validate(r);
        var user = id is null ? new User() : await store.GetAsync<User>(id.Value);
        var mail = Norm(r.Email);
        if (await store.AnyAsync(store.Query<User>().Where(u => u.Email == mail && u.Id != user.Id)))
            throw Fail.Conflict("A user with this email already exists.");
        if (id is null) Fail.When(string.IsNullOrEmpty(r.Password), "Password is required.");
        if (!string.IsNullOrEmpty(r.Password)) Passwords.CheckPolicy(r.Password, options);
        Fail.When(user.Id == me.Id && (!r.IsActive || r.Role != user.Role), "You cannot deactivate yourself or change your own role.");
        // Only a Super Admin may grant or edit Super Admin accounts.
        if (me.Role != Role.SuperAdmin && (r.Role == Role.SuperAdmin || (id is not null && user.Role == Role.SuperAdmin)))
            throw Fail.Forbidden("Only a Super Admin can manage Super Admin accounts.");

        var before = Audit.Snapshot(user);
        var securityChange = id is not null && (user.Role != r.Role || user.IsActive != r.IsActive || !string.IsNullOrEmpty(r.Password));
        user.Email = mail; user.FullName = r.FullName.Trim(); user.Role = r.Role; user.IsActive = r.IsActive;
        if (!string.IsNullOrEmpty(r.Password)) user.PasswordHash = Passwords.Hash(r.Password);
        if (securityChange) user.SecurityStamp = Guid.NewGuid().ToString("N");
        if (id is null) { store.Add(user); audit.Created(user); } else audit.Updated(user, before);
        await store.SaveAsync();
        return user;
    }

    public async Task SeedAdminAsync(string mail, string password)
    {
        if (await store.AnyAsync(store.Query<User>())) return;
        Passwords.CheckPolicy(password, options);
        store.Add(new User { Email = Norm(mail), FullName = "Administrator", Role = Role.SuperAdmin, PasswordHash = Passwords.Hash(password) });
        await store.SaveAsync();
    }
}
