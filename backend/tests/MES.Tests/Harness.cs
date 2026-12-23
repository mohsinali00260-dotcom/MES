using System.Reflection;
using MES.Application;
using MES.Domain;

// A dependency-free test runner: every public static Task method in a class named *Tests is a test.
var tests = Assembly.GetExecutingAssembly().GetTypes().Where(t => t.Name.EndsWith("Tests"))
    .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.ReturnType == typeof(Task))).ToList();
var failed = 0;
foreach (var test in tests)
{
    try { await (Task)test.Invoke(null, null)!; }
    catch (Exception ex) { failed++; Console.WriteLine($"FAIL {test.DeclaringType!.Name}.{test.Name}: {ex.GetBaseException().Message}"); }
}
Console.WriteLine($"{tests.Count - failed}/{tests.Count} tests passed");
return failed == 0 ? 0 : 1;

public static class Assert
{
    public static void True(bool c, string message = "expected true") { if (!c) throw new Exception(message); }
    public static void Equal<T>(T expected, T actual) { if (!Equals(expected, actual)) throw new Exception($"expected {expected}, got {actual}"); }
    public static async Task Fails(Func<Task> action, int status)
    {
        try { await action(); }
        catch (AppException ex) { Equal(status, ex.Status); return; }
        throw new Exception($"expected failure {status}");
    }
}

public class FakeClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 23, 8, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
}
public class FakeUser : ICurrentUser
{
    public Guid? Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "tester";
    public Role? Role { get; set; } = MES.Domain.Role.SuperAdmin;
}
public class FakeTokens : ITokenIssuer { public string Issue(User u, DateTimeOffset e) => u.Id.ToString(); }
public class FakeMail : IEmailSender
{
    public string? LastBody;
    public Task SendAsync(string to, string subject, string body) { LastBody = body; return Task.CompletedTask; }
}

/// <summary>A small plant with one line, machine, product and shift.</summary>
public class World
{
    public FakeClock Clock = new();
    public FakeUser User = new();
    public FakeMail Mail = new();
    public InMemoryStore Store;
    public Audit Audit;
    public Plant Plant = new() { Code = "P1", Name = "Plant 1" };
    public Department Department = new() { Code = "D1", Name = "Assembly" };
    public ProductionLine Line = new() { Code = "L1", Name = "Line 1" };
    public MachineType MachineType = new() { Code = "PRESS", Name = "Press" };
    public Machine Machine = new() { Code = "MCH-001", Name = "Press 1" };
    public UnitOfMeasure Unit = new() { Code = "PCS", Name = "Pieces" };
    public Product Product = new() { Code = "WIDGET", Name = "Widget", IdealCycleSeconds = 30 };
    public Shift Shift = new() { Code = "A", Name = "Day", StartTime = new(8, 0), EndTime = new(16, 0), BreakMinutes = 30 };

    public World() { Store = new(User, Clock); Audit = new(Store); }

    public static async Task<World> CreateAsync()
    {
        var w = new World();
        w.Department.PlantId = w.Plant.Id;
        w.Line.DepartmentId = w.Department.Id;
        w.Machine.MachineTypeId = w.MachineType.Id;
        w.Machine.ProductionLineId = w.Line.Id;
        w.Product.UnitId = w.Unit.Id;
        w.Shift.PlantId = w.Plant.Id;
        w.Store.Add(w.Plant); w.Store.Add(w.Department); w.Store.Add(w.Line); w.Store.Add(w.MachineType);
        w.Store.Add(w.Machine); w.Store.Add(w.Unit); w.Store.Add(w.Product); w.Store.Add(w.Shift);
        await w.Store.SaveAsync();
        return w;
    }
}
