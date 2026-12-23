namespace MES.Domain;

/// <summary>How OEE treats time, configured per plant (SRS section 4).</summary>
[UniqueKey(nameof(PlantId))]
public class OeeSettings : Entity
{
    [Ref(typeof(Plant))] public Guid PlantId { get; set; }
    public bool ExcludePlannedDowntime { get; set; } = true;
    public bool ExcludeBreaks { get; set; } = true;
}
