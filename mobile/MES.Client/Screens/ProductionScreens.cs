using System.Text.Json.Nodes;
namespace MES.Client.Screens;

public class ProductionScreens : IScreenProvider
{
    private static Func<JsonObject, bool> Is(params string[] states) => r => states.Contains(r.S("status"));
    private static readonly Field[] Quantities =
    [
        new("goodQuantity", "Good", FieldType.Number, true),
        new("rejectedQuantity", "Rejected", FieldType.Number, true, Default: "0"),
        new("scrapQuantity", "Scrap", FieldType.Number, true, Default: "0"),
    ];

    public IEnumerable<ScreenSpec> Screens()
    {
        yield return new("Production orders", 10, "production.view", "/production-orders",
            r => $"{r.S("orderNumber")}  [{r.S("status")}]",
            r => $"Good {r.S("goodQuantity")} of {r.S("plannedQuantity")} ({r.S("achievementPercent")}%), rejected {r.S("rejectedQuantity")}")
        {
            Actions =
            [
                new("Release", "/production-orders/{id}/release", "production.manage", Show: Is("Planned")),
                new("Start", "/production-orders/{id}/start", "production.manage", Show: Is("Released")),
                new("Pause", "/production-orders/{id}/pause", "production.manage", Show: Is("InProgress")),
                new("Resume", "/production-orders/{id}/resume", "production.manage", Show: Is("Paused")),
                new("Complete", "/production-orders/{id}/complete", "production.manage", Show: Is("InProgress", "Paused")),
            ]
        };
        yield return new("Record output", 11, "production.record", "/production-records",
            r => $"Good {r.S("goodQuantity")}, rejected {r.S("rejectedQuantity")}, scrap {r.S("scrapQuantity")}",
            r => $"{r.S("shiftDate")} by {r.S("createdBy")}")
        {
            OfflineCapable = true,
            CreateFields =
            [
                new("orderId", "Order", FieldType.Lookup, true, Lookup: "/production-orders"),
                new("shiftId", "Shift", FieldType.Lookup, true, Lookup: "/shifts"),
                .. Quantities,
            ]
        };
        yield return new("Shift handover", 70, "production.view", "/handovers",
            r => $"{r.S("date")} {r.S("notes")}",
            r => r.S("acknowledgedBy") == "" ? $"From {r.S("createdBy")}, not acknowledged" : $"Acknowledged by {r.S("acknowledgedBy")}")
        {
            CreatePermission = "production.record",
            CreateFields =
            [
                new("productionLineId", "Line", FieldType.Lookup, true, Lookup: "/production-lines"),
                new("shiftId", "Shift", FieldType.Lookup, true, Lookup: "/shifts"),
                new("date", "Date (yyyy-mm-dd)", Required: true, Default: "today"),
                new("notes", "Notes", FieldType.Multiline, true),
            ],
            Actions = [new("Acknowledge", "/handovers/{id}/acknowledge", "production.record", Show: r => r.S("acknowledgedBy") == "")]
        };
    }
}
