using System.Text.Json.Nodes;
namespace MES.Client.Screens;

public class MonitoringScreens : IScreenProvider
{
    public IEnumerable<ScreenSpec> Screens()
    {
        yield return new("Line monitor", 5, "production.view", "/monitoring/lines",
            r => $"{r.S("code")} – {r.S("name")}  [{r.S("status")}]",
            r => $"{(r.S("order") == "" ? "No active order" : r.S("order"))}: {r.S("good")} of {r.S("planned")} ({r.S("achievement")}%)\n" +
                 string.Join(", ", (r["machines"] as JsonArray)?.OfType<JsonObject>().Select(m => $"{m.S("code")} {m.S("status")}") ?? []));
        yield return new("Alerts", 6, "masterdata.view", "/notifications",
            r => $"{(r.S("read") == "true" ? "" : "● ")}{r.S("title")}", r => $"{r.S("severity")}: {r.S("message")} ({r.When("createdAt")})")
        {
            Actions = [new("Mark read", "/notifications/{id}/read", "masterdata.view", Show: r => r.S("read") != "true")]
        };
    }
}
