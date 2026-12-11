using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CityServicesHub.BuildingBlocks.Auditing;

/// <summary>Configuración del modelo de EF Core de la tabla de auditoría.</summary>
public static class AuditModelExtensions
{
    public const string TableName = "AuditEntries";

    /// <summary>Agrega la entidad <see cref="AuditEntry"/> al modelo del DbContext del servicio. Llamar desde <c>OnModelCreating</c>.</summary>
    public static ModelBuilder ApplyAuditing(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AuditEntry>(entity =>
        {
            entity.ToTable(TableName);
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Roles).HasMaxLength(200).IsRequired();
            entity.Property(e => e.Action).HasMaxLength(100).IsRequired();
            entity.Property(e => e.ResourceType).HasMaxLength(100).IsRequired();
            entity.Property(e => e.ResourceId).HasMaxLength(100);
            entity.Property(e => e.Outcome).HasConversion<int>();
            entity.Property(e => e.Reason).HasMaxLength(100);
            entity.Property(e => e.Details).HasMaxLength(AuditEntry.MaxDetailsLength);
            entity.Property(e => e.RemoteIp).HasMaxLength(64);
            entity.Property(e => e.TraceId).HasMaxLength(100);

            entity.HasIndex(e => e.OccurredAtUtc);
            entity.HasIndex(e => e.UserId);
            entity.HasIndex(e => new { e.ResourceType, e.ResourceId });
            entity.HasIndex(e => e.Action);
        });

        return modelBuilder;
    }
}

/// <summary>Protección de la tabla de auditoría en la base de datos (PostgreSQL).</summary>
public static class AuditMigrationExtensions
{
    /// <summary>
    /// Impide <c>UPDATE</c> y <c>DELETE</c> sobre la tabla de auditoría con un disparador, de modo que ni un
    /// error de la aplicación pueda alterar o borrar el historial. Quien sea dueño de la base puede quitar el
    /// disparador: protege contra errores y abusos desde la aplicación, no contra un administrador de la base
    /// (para eso hace falta enviar el registro a un sistema externo de solo escritura).
    /// </summary>
    public static MigrationBuilder AddAppendOnlyAuditTrigger(this MigrationBuilder migrationBuilder, string table = AuditModelExtensions.TableName)
    {
        migrationBuilder.Sql($@"
CREATE OR REPLACE FUNCTION audit_entries_append_only() RETURNS trigger AS $$
BEGIN
    RAISE EXCEPTION 'La tabla de auditoría es de solo agregar: no se permite % sobre ""%""', TG_OP, TG_TABLE_NAME
        USING ERRCODE = 'insufficient_privilege';
END;
$$ LANGUAGE plpgsql;");

        migrationBuilder.Sql($@"
CREATE TRIGGER {table}_append_only
BEFORE UPDATE OR DELETE ON ""{table}""
FOR EACH ROW EXECUTE FUNCTION audit_entries_append_only();");

        return migrationBuilder;
    }

    public static MigrationBuilder DropAppendOnlyAuditTrigger(this MigrationBuilder migrationBuilder, string table = AuditModelExtensions.TableName)
    {
        migrationBuilder.Sql($@"DROP TRIGGER IF EXISTS {table}_append_only ON ""{table}"";");
        migrationBuilder.Sql("DROP FUNCTION IF EXISTS audit_entries_append_only();");
        return migrationBuilder;
    }
}
