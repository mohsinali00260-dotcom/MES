using System.ComponentModel.DataAnnotations;
using MES.Domain;
namespace MES.Application;

public class TemplateInput : MasterInput, IInput<InspectionTemplate>
{
    public Guid? ProductId { get; set; }
    public InspectionType Type { get; set; }
    [Range(1, 1000)] public int SampleSize { get; set; } = 1;
    [Range(1, 100000)] public int? FrequencyMinutes { get; set; }
    public async Task ApplyAsync(InspectionTemplate e, IStore s)
    {
        if (ProductId is { } p) await s.GetAsync<Product>(p);
        Base(e); e.ProductId = ProductId; e.Type = Type; e.SampleSize = SampleSize; e.FrequencyMinutes = FrequencyMinutes;
    }
}
public class ParameterInput : IInput<InspectionParameter>
{
    public Guid TemplateId { get; set; }
    [Required, MaxLength(80)] public string Name { get; set; } = "";
    public string? Unit { get; set; }
    public decimal? Minimum { get; set; }
    public decimal? Maximum { get; set; }
    public async Task ApplyAsync(InspectionParameter e, IStore s)
    {
        await s.GetAsync<InspectionTemplate>(TemplateId);
        Fail.When(Minimum is null && Maximum is null, "Set a minimum, a maximum or both.");
        Fail.When(Minimum > Maximum, "Minimum cannot exceed maximum.");
        e.TemplateId = TemplateId; e.Name = Name.Trim(); e.Unit = Unit; e.Minimum = Minimum; e.Maximum = Maximum;
    }
}
public record Measurement(Guid ParameterId, decimal Value, int Sample = 1);
public class DefectInput
{
    public Guid? OrderId { get; set; }
    [Required, MaxLength(30)] public string Code { get; set; } = "";
    [Required, MaxLength(500)] public string Description { get; set; } = "";
    [Range(typeof(decimal), "0.0001", "1000000000", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public decimal Quantity { get; set; } = 1;
}
public class InspectionInput
{
    public Guid TemplateId { get; set; }
    public Guid? OrderId { get; set; }
    public string? LotNumber { get; set; }
    public string? Remarks { get; set; }
    public List<Measurement> Results { get; set; } = [];
    public List<DefectInput> Defects { get; set; } = [];
}
public class CapaInput
{
    public CapaType Type { get; set; }
    [Required] public string Title { get; set; } = "";
    public Guid AssigneeId { get; set; }
    public DateOnly DueDate { get; set; }
}
public class NotesInput { [Required, MinLength(3)] public string Notes { get; set; } = ""; }

public class QualityService(IStore store, Audit audit, NotificationService alerts, TimeProvider clock, ICurrentUser me)
{
    private string NewNumber(string prefix) => $"{prefix}-{clock.GetUtcNow():yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";

    public async Task<Inspection> InspectAsync(InspectionInput r)
    {
        var template = await store.GetAsync<InspectionTemplate>(r.TemplateId);
        var parameters = await store.ListAsync(store.Query<InspectionParameter>().Where(p => p.TemplateId == template.Id));
        Fail.When(parameters.Count == 0, "The template has no parameters.");
        if (r.OrderId is { } orderId)
        {
            var order = await store.GetAsync<ProductionOrder>(orderId);
            Fail.When(template.ProductId is { } p && p != order.ProductId, "The template is for a different product.");
        }
        Fail.When(template.Type == InspectionType.Incoming && string.IsNullOrWhiteSpace(r.LotNumber), "A lot number is required for incoming inspection.");
        Fail.When(template.Type != InspectionType.Incoming && r.OrderId is null, "Select the production order.");
        foreach (var p in parameters)
            Fail.When(r.Results.Where(x => x.ParameterId == p.Id).Select(x => x.Sample).Distinct().Count() < template.SampleSize,
                $"'{p.Name}' needs {template.SampleSize} sample(s).");
        Fail.When(r.Results.Any(x => parameters.All(p => p.Id != x.ParameterId)), "A result does not belong to this template.");

        var inspection = new Inspection
        {
            Number = NewNumber("INS"), TemplateId = template.Id, Type = template.Type, OrderId = r.OrderId,
            LotNumber = r.LotNumber, Remarks = r.Remarks
        };
        var results = r.Results.Select(x =>
        {
            var p = parameters.First(p => p.Id == x.ParameterId);
            return new InspectionResult
            {
                InspectionId = inspection.Id, ParameterId = p.Id, Sample = x.Sample, Value = x.Value,
                Passed = !(x.Value < p.Minimum) && !(x.Value > p.Maximum)
            };
        }).ToList();
        inspection.Outcome = results.All(x => x.Passed) ? InspectionOutcome.Pass : InspectionOutcome.Fail;
        Fail.When(inspection.Outcome == InspectionOutcome.Fail && r.Defects.Count == 0, "A failed inspection needs at least one defect record.");
        foreach (var d in r.Defects) Validation.Validate(d);

        store.Add(inspection);
        foreach (var x in results) store.Add(x);
        foreach (var d in r.Defects)
            store.Add(new Defect { InspectionId = inspection.Id, OrderId = r.OrderId, Code = d.Code, Description = d.Description, Quantity = d.Quantity });
        audit.Created(inspection);
        await store.SaveAsync();
        if (inspection.Outcome == InspectionOutcome.Fail)
            await alerts.RaiseAsync("quality", Severity.Critical, $"Inspection {inspection.Number} failed", $"{template.Name}: {r.Defects[0].Description}",
                inspection.Id, Role.QualityInspector, Role.ProductionSupervisor);
        return inspection;
    }

    public async Task<Defect> AddDefectAsync(DefectInput r)
    {
        Validation.Validate(r);
        if (r.OrderId is { } o) await store.GetAsync<ProductionOrder>(o);
        var d = new Defect { OrderId = r.OrderId, Code = r.Code, Description = r.Description, Quantity = r.Quantity };
        store.Add(d); audit.Created(d);
        await store.SaveAsync();
        return d;
    }

    public async Task<Inspection> DecideAsync(Guid id, bool approve)
    {
        var i = await store.GetAsync<Inspection>(id);
        if (i.Approval != ApprovalStatus.Pending) throw Fail.Conflict("This inspection is already decided.");
        if (i.CreatedBy == me.Name) throw Fail.Conflict("Another person must approve your inspection.");
        var before = Audit.Snapshot(i);
        i.Approval = approve ? ApprovalStatus.Approved : ApprovalStatus.Rejected;
        i.ApprovedBy = me.Name;
        audit.Updated(i, before, approve ? "Approve" : "Reject");
        await store.SaveAsync();
        return i;
    }

    public async Task<NonConformance> RaiseNcrAsync(Guid inspectionId)
    {
        var i = await store.GetAsync<Inspection>(inspectionId);
        Fail.When(i.Outcome != InspectionOutcome.Fail && i.Approval != ApprovalStatus.Rejected, "Only failed or rejected inspections need a non-conformance report.");
        if (await store.AnyAsync(store.Query<NonConformance>().Where(n => n.InspectionId == inspectionId)))
            throw Fail.Conflict("A report already exists for this inspection.");
        var defects = await store.ListAsync(store.Query<Defect>().Where(d => d.InspectionId == inspectionId));
        var ncr = new NonConformance
        {
            Number = NewNumber("NCR"), InspectionId = i.Id, Title = $"Non-conformance for {i.Number}",
            Description = string.Join("; ", defects.Select(d => $"{d.Code}: {d.Description} (qty {d.Quantity:0.##})"))
        };
        store.Add(ncr); audit.Created(ncr);
        await store.SaveAsync();
        return ncr;
    }

    public async Task<CapaAction> AssignAsync(Guid ncrId, CapaInput r)
    {
        Validation.Validate(r);
        var ncr = await store.GetAsync<NonConformance>(ncrId);
        if (ncr.Status == NcrStatus.Closed) throw Fail.Conflict("The report is closed.");
        await store.GetAsync<User>(r.AssigneeId);
        var action = new CapaAction { NonConformanceId = ncrId, Type = r.Type, Title = r.Title, AssigneeId = r.AssigneeId, DueDate = r.DueDate };
        ncr.Status = NcrStatus.Assigned;
        store.Add(action); audit.Created(action);
        await store.SaveAsync();
        return action;
    }

    public async Task<CapaAction> CompleteActionAsync(Guid actionId, NotesInput r)
    {
        Validation.Validate(r);
        var a = await store.GetAsync<CapaAction>(actionId);
        if (a.CompletedAt is not null) throw Fail.Conflict("Already completed.");
        var before = Audit.Snapshot(a);
        a.CompletedAt = clock.GetUtcNow(); a.CompletionNotes = r.Notes;
        audit.Updated(a, before, "Complete");
        await store.SaveAsync();
        return a;
    }

    public async Task<NonConformance> CloseAsync(Guid ncrId)
    {
        var ncr = await store.GetAsync<NonConformance>(ncrId);
        if (ncr.Status == NcrStatus.Closed) throw Fail.Conflict("Already closed.");
        var actions = await store.ListAsync(store.Query<CapaAction>().Where(a => a.NonConformanceId == ncrId));
        Fail.When(actions.Count == 0 || actions.Any(a => a.CompletedAt is null), "All corrective and preventive actions must be completed first.");
        var before = Audit.Snapshot(ncr);
        ncr.Status = NcrStatus.Closed;
        audit.Updated(ncr, before, "Close");
        await store.SaveAsync();
        return ncr;
    }
}
