using System.Reflection;
using System.Text.Json.Nodes;
namespace MES.Client;

public enum FieldType { Text, Number, Bool, Choice, Lookup, Multiline }

public record Field(string Key, string Label, FieldType Type = FieldType.Text, bool Required = false,
    string[]? Options = null, string? Lookup = null, string? Default = null);

/// <summary>A button on a row. Path may contain {id}.</summary>
public record RowAction(string Label, string Path, string Permission, Field[]? Fields = null, Func<JsonObject, bool>? Show = null);

public record ScreenSpec(string Title, int Order, string Permission, string Endpoint, Func<JsonObject, string> Heading, Func<JsonObject, string> Detail)
{
    public Field[]? CreateFields { get; init; }
    public string? CreatePermission { get; init; }
    public string? CreateEndpoint { get; init; }
    /// <summary>When set, the create request gets a unique clientId and is queued if the network is down.</summary>
    public bool OfflineCapable { get; init; }
    public RowAction[] Actions { get; init; } = [];
}

public interface IScreenProvider { IEnumerable<ScreenSpec> Screens(); }

public static class ScreenRegistry
{
    public static IReadOnlyList<ScreenSpec> For(ApiClient api) => typeof(ScreenRegistry).Assembly.GetTypes()
        .Where(t => !t.IsAbstract && !t.IsInterface && typeof(IScreenProvider).IsAssignableFrom(t))
        .SelectMany(t => ((IScreenProvider)Activator.CreateInstance(t)!).Screens())
        .Where(s => api.Can(s.Permission)).OrderBy(s => s.Order).ToList();
}

public static class Json
{
    public static string S(this JsonObject o, string key) => o[key]?.ToString() ?? "";
    public static string When(this JsonObject o, string key) =>
        DateTimeOffset.TryParse(o.S(key), out var d) ? d.ToLocalTime().ToString("g") : "";
}
