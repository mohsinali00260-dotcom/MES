using MES.Application;
using MES.Domain;

public static class Phase1Tests
{
    private static AuthService Auth(World w) => new(w.Store, w.Audit, new FakeTokens(), w.Mail, new AuthOptions(), w.Clock, w.User);
    private static UserInput Input(string mail = "op@x.com", Role role = Role.MachineOperator) =>
        new() { Email = mail, FullName = "Op", Role = role, Password = "Passw0rd-long" };

    public static async Task Login_lockout_and_recovery()
    {
        var w = await World.CreateAsync();
        var auth = Auth(w);
        await auth.SaveUserAsync(null, Input());
        for (var i = 0; i < 5; i++)
            await Assert.Fails(() => auth.LoginAsync(new() { Email = "op@x.com", Password = "bad" }, null), 401);
        await Assert.Fails(() => auth.LoginAsync(new() { Email = "op@x.com", Password = "Passw0rd-long" }, null), 401);
        w.Clock.Now = w.Clock.Now.AddMinutes(16);
        var session = await auth.LoginAsync(new() { Email = "OP@x.com", Password = "Passw0rd-long" }, null);
        Assert.Equal("MachineOperator", session.Role);
        Assert.Equal(7, w.Store.Query<LoginActivity>().Count());
    }

    public static async Task Password_reset_is_one_time()
    {
        var w = await World.CreateAsync();
        var auth = Auth(w);
        await auth.SaveUserAsync(null, Input());
        await auth.ForgotAsync(new() { Email = "op@x.com" });
        var token = w.Mail.LastBody!.Split(": ")[1];
        await auth.ResetAsync(new() { Email = "op@x.com", Token = token, NewPassword = "NewPassw0rd-9" });
        await Assert.Fails(() => auth.ResetAsync(new() { Email = "op@x.com", Token = token, NewPassword = "Another0ne-99" }), 400);
    }

    public static async Task Policies_and_duplicates_are_enforced()
    {
        var w = await World.CreateAsync();
        var auth = Auth(w);
        var weak = Input(); weak.Password = "short";
        await Assert.Fails(() => auth.SaveUserAsync(null, weak), 400);
        await auth.SaveUserAsync(null, Input());
        await Assert.Fails(() => auth.SaveUserAsync(null, Input()), 409);
        w.User.Role = Role.PlantManager;
        await Assert.Fails(() => auth.SaveUserAsync(null, Input("boss@x.com", Role.SuperAdmin)), 403);
        Assert.True(!Perm.Has(Role.MachineOperator, Perm.UsersManage));
    }

    public static async Task Master_data_is_validated_and_audited()
    {
        var w = await World.CreateAsync();
        var crud = new CrudService<Plant>(w.Store, w.Audit);
        var input = new PlantInput { Code = "p2", Name = "Second" };
        var plant = await crud.CreateAsync(input, input.ApplyAsync);
        Assert.Equal("P2", plant.Code);
        var clash = new PlantInput { Code = "P1", Name = "Clash" };
        await Assert.Fails(() => crud.UpdateAsync(plant.Id, clash, clash.ApplyAsync), 409);
        Assert.Equal("P2", plant.Code);
        await Assert.Fails(() => crud.DeleteAsync(w.Plant.Id), 409); // in use by a department
        Assert.True(w.Store.Query<AuditLog>().Any(a => a.EntityType == "Plant" && a.Action == "Create"));
    }

    public static Task Overnight_shift_minutes()
    {
        var shift = new Shift { StartTime = new(22, 0), EndTime = new(6, 0), BreakMinutes = 30 };
        Assert.Equal(450, shift.PlannedMinutes);
        return Task.CompletedTask;
    }
}
