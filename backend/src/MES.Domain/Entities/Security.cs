using System.Text.Json.Serialization;
namespace MES.Domain;

public enum Role
{
    SuperAdmin, PlantManager, ProductionManager, ProductionSupervisor, MachineOperator,
    QualityInspector, MaintenanceEngineer, InventoryManager, Management
}

[UniqueKey(nameof(Email))]
public class User : Entity
{
    public string Email { get; set; } = "";
    public string FullName { get; set; } = "";
    public Role Role { get; set; }
    public bool IsActive { get; set; } = true;
    [JsonIgnore] public string PasswordHash { get; set; } = "";
    [JsonIgnore] public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");
    [JsonIgnore] public int FailedLogins { get; set; }
    [JsonIgnore] public DateTimeOffset? LockedUntil { get; set; }
    [JsonIgnore] public string? ResetTokenHash { get; set; }
    [JsonIgnore] public DateTimeOffset? ResetTokenExpires { get; set; }
}

public class LoginActivity : Entity
{
    public string Email { get; set; } = "";
    public bool Succeeded { get; set; }
    public string? IpAddress { get; set; }
}

public class AuditLog : Entity
{
    public string Action { get; set; } = "";
    public string EntityType { get; set; } = "";
    public Guid EntityId { get; set; }
    public string? OldValues { get; set; }
    public string? NewValues { get; set; }
}
