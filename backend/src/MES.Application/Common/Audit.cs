using System.Text.Json;
using System.Text.Json.Serialization;
using MES.Domain;
namespace MES.Application;

/// <summary>Writes old/new values for critical changes (FR-14.12, rule 13). The caller saves the store.</summary>
public class Audit(IStore store)
{
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    public static string Snapshot(object entity) => JsonSerializer.Serialize(entity, entity.GetType(), Json);

    public void Created(Entity e) => Add("Create", e, null, Snapshot(e));
    public void Updated(Entity e, string before, string action = "Update") => Add(action, e, before, Snapshot(e));
    public void Deleted(Entity e) => Add("Delete", e, Snapshot(e), null);

    private void Add(string action, Entity e, string? before, string? after) =>
        store.Add(new AuditLog { Action = action, EntityType = e.GetType().Name, EntityId = e.Id, OldValues = before, NewValues = after });
}
