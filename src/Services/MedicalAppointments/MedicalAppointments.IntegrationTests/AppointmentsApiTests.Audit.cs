using System.Net;
using CityServicesHub.BuildingBlocks.Auditing;
using CityServicesHub.IntegrationTests;

namespace MedicalAppointments.IntegrationTests;

/// <summary>
/// Auditoría de accesos: quién hizo qué sobre qué recurso, los accesos denegados, la lectura de datos de
/// otras personas por parte de administradores, la consulta del registro y que el historial no se pueda alterar.
/// </summary>
public partial class AppointmentsApiTests
{
    private const string AuditPath = "/admin/appointments/audit";
    private const string HealthWorkerRole = "HealthWorker";

    [Fact]
    public async Task Audit_AdminCreatingACenter_IsRecordedWithUserRoleAndResource()
    {
        var adminId = Guid.NewGuid();
        var token = TestJwt.Create(adminId, Administrator);

        var response = await SendAsync(HttpMethod.Post, AdminHealthCenters, token, CenterBody());
        var centerId = (await ReadJsonAsync(response)).GetProperty("id").GetGuid();

        var entry = (await _api.AuditEntriesOfAsync(adminId)).Should().ContainSingle().Subject;
        entry.Action.Should().Be("CreateHealthCenter");
        entry.ResourceType.Should().Be("HealthCenter");
        entry.ResourceId.Should().Be(centerId.ToString());
        entry.Outcome.Should().Be(AuditOutcome.Success);
        entry.Roles.Should().Be(Administrator);
        entry.TraceId.Should().NotBeNullOrEmpty();
        entry.OccurredAtUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Audit_FailedAdminOperation_IsRecordedAsFailureWithTheErrorCode()
    {
        var adminId = Guid.NewGuid();

        var response = await SendAsync(HttpMethod.Post, $"{AdminHealthCenters}/{Guid.NewGuid()}/deactivate",
            TestJwt.Create(adminId, Administrator));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var entry = (await _api.AuditEntriesOfAsync(adminId)).Should().ContainSingle().Subject;
        entry.Action.Should().Be("DeactivateHealthCenter");
        entry.Outcome.Should().Be(AuditOutcome.Failure);
        entry.Reason.Should().EndWith(".NotFound");
    }

    [Theory]
    [InlineData(Citizen)]
    [InlineData(HealthWorkerRole)]
    public async Task Audit_ForbiddenAdminEndpoint_IsRecordedAsDenied(string role)
    {
        var userId = Guid.NewGuid();

        var response = await SendAsync(HttpMethod.Post, AdminHealthCenters, TestJwt.Create(userId, role), CenterBody());

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var entry = (await _api.AuditEntriesOfAsync(userId)).Should().ContainSingle().Subject;
        entry.Action.Should().Be("AccessDenied");
        entry.Outcome.Should().Be(AuditOutcome.Denied);
        entry.ResourceId.Should().Contain("/api/v1/admin/appointments/health-centers");
        entry.Roles.Should().Be(role);
    }

    [Fact]
    public async Task Audit_RequestWithoutToken_IsNotRecorded()
    {
        var before = (await ReadJsonAsync(await SendAsync(HttpMethod.Get, AuditPath, AdminToken()))).GetProperty("totalCount").GetInt32();

        (await SendAsync(HttpMethod.Post, AdminHealthCenters, null, CenterBody())).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Solo cambia por la propia consulta del administrador, no por el 401
        var after = (await ReadJsonAsync(await SendAsync(HttpMethod.Get, AuditPath, AdminToken()))).GetProperty("totalCount").GetInt32();
        after.Should().Be(before + 1);
    }

    [Fact]
    public async Task Audit_StaffSearchingAppointments_IsRecordedWithTheFilters()
    {
        var staffId = Guid.NewGuid();
        var patientId = Guid.NewGuid();

        var response = await SendAsync(HttpMethod.Get, $"/admin/appointments?patientId={patientId}", TestJwt.Create(staffId, HealthWorkerRole));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var entry = (await _api.AuditEntriesOfAsync(staffId)).Should().ContainSingle().Subject;
        entry.Action.Should().Be("SearchAppointments");
        entry.Details.Should().Contain($"patientId={patientId}");
    }

    [Fact]
    public async Task Audit_AdminReadingAnotherPatientsAppointment_IsRecordedButThePatientReadingTheirOwnIsNot()
    {
        var (doctor, center) = await NewDoctorAsync();
        var patientId = Guid.NewGuid();
        var patientToken = TestJwt.Create(patientId, Citizen);
        var appointmentId = await CreateAppointmentAsync(patientToken, doctor, center);
        var adminId = Guid.NewGuid();

        (await SendAsync(HttpMethod.Get, $"/appointments/{appointmentId}", patientToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await SendAsync(HttpMethod.Get, $"/appointments/{appointmentId}", TestJwt.Create(adminId, Administrator))).StatusCode
            .Should().Be(HttpStatusCode.OK);

        (await _api.AuditEntriesOfAsync(patientId)).Should().NotContain(e => e.Action == "ViewAppointment");
        var entry = (await _api.AuditEntriesOfAsync(adminId)).Should().ContainSingle().Subject;
        entry.Action.Should().Be("ViewAppointment");
        entry.ResourceId.Should().Be(appointmentId.ToString());
        entry.Details.Should().Contain($"patientId={patientId}");
    }

    [Fact]
    public async Task Audit_CitizenListingAnotherPatientsAppointments_IsRecordedAsDenied()
    {
        var userId = Guid.NewGuid();
        var victim = Guid.NewGuid();

        var response = await SendAsync(HttpMethod.Get, $"/appointments/patient/{victim}", TestJwt.Create(userId, Citizen));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var entry = (await _api.AuditEntriesOfAsync(userId)).Should().ContainSingle().Subject;
        entry.Action.Should().Be("ListPatientAppointments");
        entry.Outcome.Should().Be(AuditOutcome.Denied);
        entry.ResourceId.Should().Be(victim.ToString());
    }

    // ---- consulta del registro ----

    [Theory]
    [InlineData(Citizen)]
    [InlineData(HealthWorkerRole)]
    public async Task AuditLog_NonAdministrators_AreForbidden(string role)
    {
        (await SendAsync(HttpMethod.Get, AuditPath, TestJwt.Create(Guid.NewGuid(), role))).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await SendAsync(HttpMethod.Get, AuditPath, null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AuditLog_Administrator_CanFilterByUserAndOutcome_AndTheQueryIsItselfRecorded()
    {
        var actor = Guid.NewGuid();
        await SendAsync(HttpMethod.Post, AdminHealthCenters, TestJwt.Create(actor, Citizen), CenterBody()); // denegado
        var adminId = Guid.NewGuid();
        var token = TestJwt.Create(adminId, Administrator);

        var response = await SendAsync(HttpMethod.Get, $"{AuditPath}?userId={actor}&outcome=Denied", token);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await ReadJsonAsync(response);
        json.GetProperty("totalCount").GetInt32().Should().Be(1);
        var item = json.GetProperty("items")[0];
        item.GetProperty("action").GetString().Should().Be("AccessDenied");
        item.GetProperty("outcome").GetString().Should().Be("Denied");
        item.GetProperty("userId").GetGuid().Should().Be(actor);

        var own = (await _api.AuditEntriesOfAsync(adminId)).Should().ContainSingle().Subject;
        own.Action.Should().Be("ViewAuditLog");
        own.Details.Should().Contain($"userId={actor}");
    }

    [Fact]
    public async Task AuditLog_ResultsArePagedNewestFirst()
    {
        var actor = Guid.NewGuid();
        var token = TestJwt.Create(actor, Administrator);
        for (var i = 0; i < 3; i++)
            await SendAsync(HttpMethod.Post, AdminHealthCenters, token, CenterBody());

        var response = await SendAsync(HttpMethod.Get, $"{AuditPath}?userId={actor}&action=CreateHealthCenter&pageSize=2", token);

        var json = await ReadJsonAsync(response);
        json.GetProperty("totalCount").GetInt32().Should().Be(3);
        var items = json.GetProperty("items");
        items.GetArrayLength().Should().Be(2);
        items[0].GetProperty("occurredAtUtc").GetDateTime().Should().BeOnOrAfter(items[1].GetProperty("occurredAtUtc").GetDateTime());
    }

    // ---- el historial no se puede alterar ----

    [Fact]
    public async Task AuditTable_RejectsUpdateAndDelete()
    {
        var adminId = Guid.NewGuid();
        await SendAsync(HttpMethod.Post, AdminHealthCenters, TestJwt.Create(adminId, Administrator), CenterBody());

        var update = () => _api.ExecuteSqlAsync("UPDATE \"AuditEntries\" SET \"Action\" = 'Forged' WHERE \"UserId\" = {0}", adminId);
        var delete = () => _api.ExecuteSqlAsync("DELETE FROM \"AuditEntries\" WHERE \"UserId\" = {0}", adminId);

        (await update.Should().ThrowAsync<Exception>()).Which.ToString().Should().Contain("solo agregar");
        (await delete.Should().ThrowAsync<Exception>()).Which.ToString().Should().Contain("solo agregar");
        (await _api.AuditEntriesOfAsync(adminId)).Should().ContainSingle().Which.Action.Should().Be("CreateHealthCenter");
    }
}
