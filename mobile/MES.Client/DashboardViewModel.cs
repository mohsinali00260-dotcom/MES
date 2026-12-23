using System.Text.Json.Nodes;
namespace MES.Client;

public record Tile(string Label, string Value);

public class DashboardViewModel(ApiClient api) : BusyViewModel
{
    public List<Tile> Tiles { get; } = [];
    public Task<bool> LoadAsync(int days) => RunAsync(async () =>
    {
        var to = DateTime.Today;
        var data = await api.GetAsync($"/dashboard/overview?from={to.AddDays(1 - days):yyyy-MM-dd}&to={to:yyyy-MM-dd}");
        var k = (JsonObject)data!["current"]!;
        Tiles.Clear();
        Tiles.Add(new("OEE", $"{k.S("oee")}%"));
        Tiles.Add(new("Achievement", $"{k.S("achievement")}%"));
        Tiles.Add(new("Total production", k.S("totalProduction")));
        Tiles.Add(new("Availability", $"{k.S("availability")}%"));
        Tiles.Add(new("Performance", $"{k.S("performance")}%"));
        Tiles.Add(new("Quality rate", $"{k.S("quality")}%"));
        Tiles.Add(new("Downtime", $"{k.S("downtimeHours")} h"));
    });
}
