namespace MES.Client.Screens;

public class MasterScreens : IScreenProvider
{
    public IEnumerable<ScreenSpec> Screens()
    {
        yield return new("Machines", 30, "masterdata.view", "/machines", r => $"{r.S("code")} – {r.S("name")}", r => $"{r.S("status")}  {r.S("manufacturer")}");
        yield return new("Products", 80, "masterdata.view", "/products", r => $"{r.S("code")} – {r.S("name")}", r => $"Ideal cycle {r.S("idealCycleSeconds")} s");
        yield return new("Shifts", 81, "masterdata.view", "/shifts", r => $"{r.S("code")} – {r.S("name")}", r => $"{r.S("startTime")} to {r.S("endTime")}");
    }
}
