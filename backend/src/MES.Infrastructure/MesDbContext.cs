using System.Reflection;
using MES.Domain;
using Microsoft.EntityFrameworkCore;
namespace MES.Infrastructure;

public class MesDbContext(DbContextOptions<MesDbContext> options) : DbContext(options)
{
    protected override void ConfigureConventions(ModelConfigurationBuilder b)
    {
        b.Properties<decimal>().HavePrecision(18, 4);
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        var types = typeof(Entity).Assembly.GetTypes().Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(Entity))).ToList();
        foreach (var type in types) model.Entity(type);
        foreach (var type in types)
        {
            var e = model.Entity(type);
            e.ToTable(type.Name.EndsWith("ty") ? type.Name[..^1] + "ies" : type.Name.EndsWith('s') ? type.Name : type.Name + "s");
            foreach (var p in type.GetProperties().Where(p => p.CanWrite && (Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType).IsEnum))
                e.Property(p.Name).HasConversion<string>().HasMaxLength(40);
            e.Property(nameof(Entity.Id)).ValueGeneratedNever();
            e.Property(nameof(Entity.Version)).IsConcurrencyToken();
            e.HasIndex(nameof(Entity.CreatedAt));
            var keyed = type.GetCustomAttributes<UniqueKeyAttribute>().SelectMany(k => k.Properties).ToHashSet();
            foreach (var p in type.GetProperties().Where(p => p.PropertyType == typeof(string)))
            {
                if (keyed.Contains(p.Name)) e.Property(p.Name).HasMaxLength(200);
            }
            foreach (var key in type.GetCustomAttributes<UniqueKeyAttribute>())
                e.HasIndex(key.Properties).IsUnique();
            foreach (var p in type.GetProperties())
                if (p.GetCustomAttribute<RefAttribute>() is { } r)
                    e.HasOne(r.Target).WithMany().HasForeignKey(p.Name).OnDelete(DeleteBehavior.Restrict);
        }

        // High-volume query paths.
        model.Entity<MachineTelemetry>().HasIndex(x => new { x.MachineId, x.Timestamp });
        model.Entity<MachineEvent>().HasIndex(x => new { x.MachineId, x.Timestamp });
        model.Entity<ProductionRecord>().HasIndex(x => new { x.ProductionLineId, x.ShiftDate });
        model.Entity<DowntimeRecord>().HasIndex(x => new { x.ProductionLineId, x.StartedAt });
        model.Entity<AuditLog>().HasIndex(x => new { x.EntityId, x.CreatedAt });
    }
}
