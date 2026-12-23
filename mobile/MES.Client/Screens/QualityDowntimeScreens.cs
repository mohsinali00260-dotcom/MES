namespace MES.Client.Screens;

public class DowntimeScreens : IScreenProvider
{
    public IEnumerable<ScreenSpec> Screens()
    {
        yield return new("Downtime", 20, "production.view", "/downtime",
            r => r.S("description") == "" ? "Downtime" : r.S("description"),
            r => $"{r.When("startedAt")} to {(r.S("endedAt") == "" ? "ONGOING" : r.When("endedAt"))}")
        {
            CreatePermission = "downtime.record",
            OfflineCapable = true,
            // Operators start the stop with one tap and end it from the list.
            CreateFields =
            [
                new("productionLineId", "Line", FieldType.Lookup, true, Lookup: "/production-lines"),
                new("machineId", "Machine", FieldType.Lookup, Lookup: "/machines"),
                new("reasonId", "Reason", FieldType.Lookup, Lookup: "/downtime-reasons"),
                new("startedAt", "Started (ISO time)", Required: true, Default: "now"),
                new("description", "Description", FieldType.Multiline),
            ],
            Actions = [new("End now", "/downtime/{id}/close", "downtime.record", Show: r => r.S("endedAt") == "")]
        };
        yield return new("Inspections", 40, "quality.view", "/quality/inspections",
            r => $"{r.S("number")}  [{r.S("outcome")}]", r => $"{r.S("type")}, approval {r.S("approval")}, by {r.S("createdBy")}")
        {
            Actions =
            [
                new("Approve", "/quality/inspections/{id}/approve", "quality.manage", Show: r => r.S("approval") == "Pending"),
                new("Reject", "/quality/inspections/{id}/reject", "quality.manage", Show: r => r.S("approval") == "Pending"),
                new("Raise NCR", "/quality/inspections/{id}/ncr", "quality.manage", Show: r => r.S("outcome") == "Fail"),
            ]
        };
        yield return new("Defects", 41, "quality.view", "/quality/defects",
            r => $"{r.S("code")} x {r.S("quantity")}", r => r.S("description"))
        {
            CreatePermission = "quality.record",
            CreateFields =
            [
                new("orderId", "Order", FieldType.Lookup, Lookup: "/production-orders"),
                new("code", "Defect code", Required: true),
                new("description", "Rejection reason", FieldType.Multiline, true),
                new("quantity", "Quantity", FieldType.Number, true, Default: "1"),
            ]
        };
    }
}
