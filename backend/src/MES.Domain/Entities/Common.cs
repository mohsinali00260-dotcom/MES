using System.Text.Json.Serialization;
namespace MES.Domain;

public abstract class Entity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset CreatedAt { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
    /// <summary>Optimistic concurrency token, incremented by the store on each update.</summary>
    public int Version { get; set; }
}

/// <summary>Unique index over the listed properties.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public sealed class UniqueKeyAttribute(params string[] properties) : Attribute
{
    public string[] Properties { get; } = properties;
}

/// <summary>Foreign key to another entity.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class RefAttribute(Type target) : Attribute
{
    public Type Target { get; } = target;
}
