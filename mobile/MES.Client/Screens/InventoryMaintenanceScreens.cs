namespace MES.Client.Screens;

public class InventoryMaintenanceScreens : IScreenProvider
{
    public IEnumerable<ScreenSpec> Screens()
    {
        Field[] notes = [new("notes", "Work done", FieldType.Multiline, true)];
        yield return new("Maintenance", 50, "maintenance.request", "/maintenance/orders",
            r => $"{r.S("number")}  [{r.S("status")}]", r => r.S("description"))
        {
            CreateFields =
            [
                new("machineId", "Machine", FieldType.Lookup, true, Lookup: "/machines"),
                new("description", "What is wrong?", FieldType.Multiline, true),
            ],
            Actions =
            [
                new("Start", "/maintenance/orders/{id}/start", "maintenance.manage", Show: r => r.S("status") is "Open" or "Assigned"),
                new("Log activity", "/maintenance/orders/{id}/log", "maintenance.manage", notes, r => r.S("status") is not ("Completed" or "Cancelled")),
                new("Complete", "/maintenance/orders/{id}/complete", "maintenance.manage", notes, r => r.S("status") == "InProgress"),
            ]
        };
        yield return new("Stock", 60, "inventory.view", "/inventory/stock",
            r => $"{r.S("code")} – {r.S("name")}", r => $"On hand {r.S("onHand")}{(r.S("short") == "true" ? "  SHORT" : "")}");
        yield return new("Material movements", 61, "inventory.view", "/inventory/transactions",
            r => $"{r.S("type")} {r.S("quantity")}", r => $"{r.When("createdAt")} by {r.S("createdBy")}")
        {
            CreatePermission = "inventory.manage",
            OfflineCapable = true,
            CreateFields =
            [
                new("type", "Movement", FieldType.Choice, true, ["Receipt", "Issue", "Consumption", "Return", "Waste"]),
                new("materialId", "Material", FieldType.Lookup, true, Lookup: "/materials"),
                new("lotNumber", "Lot / batch", Required: true),
                new("quantity", "Quantity", FieldType.Number, true),
                new("orderId", "Production order", FieldType.Lookup, Lookup: "/production-orders"),
            ]
        };
    }
}
