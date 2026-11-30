using Identity.Application.Interfaces;
using Identity.Domain.Entities;
using Identity.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Identity.Infrastructure.Data;

/// <summary>
/// Cuentas de demostración con rol de personal, para poder probar las funciones de administración sin
/// crear usuarios a mano. La contraseña NO está en el código: viene de la configuración
/// (<c>Seed:DemoUsersPassword</c>, que el compose toma del .env). Sin contraseña no se crea nada.
/// Solo para demo y desarrollo; se activa con <c>Seed:DemoData=true</c>.
/// </summary>
public static class DemoUsersSeeder
{
    public const string AdministratorEmail = "admin.demo@example.com";
    public const string HealthWorkerEmail = "staff.demo@example.com";

    private sealed record DemoUser(string FirstName, string LastName, string Email, string DocumentNumber, UserRole Role);

    private static readonly DemoUser[] Users =
    {
        new("Admin", "Demo", AdministratorEmail, "90000001", UserRole.Administrator),
        new("Personal", "Demo", HealthWorkerEmail, "90000002", UserRole.HealthWorker)
    };

    /// <summary>Crea las cuentas que falten. Devuelve cuántas creó (0 si ya existían o no hay contraseña).</summary>
    public static async Task<int> SeedAsync(
        IdentityDbContext db, IPasswordHasher passwordHasher, string? password, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(password))
            return 0;

        var created = 0;
        foreach (var demo in Users)
        {
            if (await db.Users.AnyAsync(u => u.Email.Value == demo.Email, cancellationToken))
                continue;

            var user = User.Create(
                demo.FirstName, demo.LastName, demo.Email, demo.DocumentNumber, DocumentType.DNI,
                passwordHasher.HashPassword(password));
            user.VerifyEmail();
            user.AddRole(demo.Role);

            db.Users.Add(user);
            created++;
        }

        if (created > 0)
            await db.SaveChangesAsync(cancellationToken);

        return created;
    }
}
