using System.Globalization;
using System.Text.Json.Nodes;
namespace MES.Client;

public record Check(string ParameterId, string Label, int Sample, decimal? Minimum, decimal? Maximum)
{
    public string? Entry { get; set; }
    public decimal? Value => decimal.TryParse(Entry, NumberStyles.Number, CultureInfo.CurrentCulture, out var v) ? v : null;
    public bool OutOfSpec => Value is { } v && (v < Minimum || v > Maximum);
}

public class InspectionViewModel(ApiClient api) : BusyViewModel
{
    private JsonObject? _template;
    public List<Check> Checks { get; } = [];
    public bool Failed => Checks.Any(c => c.OutOfSpec);
    public string? OrderId { get; set; }
    public string? LotNumber { get; set; }
    public string? DefectCode { get; set; }
    public string? DefectDescription { get; set; }

    public Task<bool> ChooseAsync(JsonObject template) => RunAsync(async () =>
    {
        _template = template;
        var parameters = await api.ListAsync($"/quality/templates/{template.S("id")}/parameters");
        var samples = int.Parse(template.S("sampleSize"), CultureInfo.InvariantCulture);
        Checks.Clear();
        foreach (var p in parameters)
            for (var s = 1; s <= samples; s++)
                Checks.Add(new(p.S("id"), $"{p.S("name")}{(samples > 1 ? $" #{s}" : "")}", s, (decimal?)p["minimum"], (decimal?)p["maximum"]));
    });

    public Task<bool> SubmitAsync() => RunAsync(async () =>
    {
        if (_template is null) throw new FormatException("Choose a template.");
        if (Checks.Any(c => c.Value is null)) throw new FormatException("Enter every measurement.");
        var body = new JsonObject
        {
            ["templateId"] = _template.S("id"), ["orderId"] = OrderId, ["lotNumber"] = LotNumber,
            ["results"] = new JsonArray(Checks.Select(c => (JsonNode)new JsonObject { ["parameterId"] = c.ParameterId, ["sample"] = c.Sample, ["value"] = c.Value }).ToArray()),
            ["defects"] = Failed
                ? new JsonArray(new JsonObject { ["code"] = DefectCode, ["description"] = DefectDescription, ["quantity"] = 1, ["orderId"] = OrderId })
                : new JsonArray()
        };
        await api.PostAsync("/quality/inspections", body);
    });
}
