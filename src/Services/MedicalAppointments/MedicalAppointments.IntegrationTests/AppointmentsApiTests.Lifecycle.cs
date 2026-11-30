using System.Net;
using System.Text.Json;
using CityServicesHub.IntegrationTests;
using MedicalAppointments.Infrastructure.Data;

namespace MedicalAppointments.IntegrationTests;

/// <summary>
/// Reprogramar, completar y marcar ausencias: reglas, autorización por rol y eventos. Para "completar" y
/// "ausencia" se adelanta el reloj de las reservas, porque dependen de que ya haya llegado la fecha del turno.
/// </summary>
public partial class AppointmentsApiTests
{
    private const string HealthWorker = "HealthWorker";
    private const string AdminPath = "/admin/appointments";

    private async Task<string> StatusOfAsync(string token, Guid id) =>
        (await ReadJsonAsync(await SendAsync(HttpMethod.Get, $"/appointments/{id}", token))).GetProperty("status").GetString()!;

    private async Task<IReadOnlyList<string>> EventTypesOfAsync(Guid id) =>
        (await _api.EventsForAsync(id)).Select(e => e.Type).ToList();

    // ---- reprogramar ----

    [Fact]
    public async Task Reschedule_AsOwner_MovesTheAppointmentAndPublishesAnEvent()
    {
        var (doctor, center) = await NewDoctorAsync();
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);
        var id = await CreateAppointmentAsync(token, doctor, center, "10:00:00");
        var newDate = DateTime.Today.AddDays(8);

        var response = await SendAsync(HttpMethod.Post, $"/appointments/{id}/reschedule", token,
            new { newDate = newDate.ToString("yyyy-MM-ddTHH:mm:ss"), newStartTime = "12:00:00" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await ReadJsonAsync(response);
        body.GetProperty("status").GetString().Should().Be("Rescheduled");
        body.GetProperty("startTime").GetString().Should().Be("12:00");
        body.GetProperty("scheduledDate").GetDateTime().Date.Should().Be(newDate.Date);

        var events = await _api.EventsForAsync(id);
        events.Select(e => e.Type).Should().Equal("AppointmentCreatedIntegrationEvent", "AppointmentRescheduledIntegrationEvent");
        using var payload = JsonDocument.Parse(events[1].Payload);
        payload.RootElement.GetProperty("previousStartTime").GetString().Should().Be("10:00");
        payload.RootElement.GetProperty("startTime").GetString().Should().Be("12:00");
    }

    [Fact]
    public async Task Reschedule_ARescheduledAppointment_CanBeConfirmedAgain()
    {
        var (doctor, center) = await NewDoctorAsync();
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);
        var id = await CreateAppointmentAsync(token, doctor, center);
        await SendAsync(HttpMethod.Post, $"/appointments/{id}/reschedule", token,
            new { newDate = DateTime.Today.AddDays(8).ToString("yyyy-MM-ddTHH:mm:ss"), newStartTime = "12:00:00" });

        var confirm = await SendAsync(HttpMethod.Post, $"/appointments/{id}/confirm", token);

        confirm.StatusCode.Should().Be(HttpStatusCode.OK);
        (await StatusOfAsync(token, id)).Should().Be("Confirmed");
    }

    [Fact]
    public async Task Reschedule_AsAnotherUser_IsNotFound_AndAsAdministratorIsAllowed()
    {
        var (doctor, center) = await NewDoctorAsync();
        var id = await CreateAppointmentAsync(TestJwt.Create(Guid.NewGuid(), Citizen), doctor, center);
        var body = new { newDate = DateTime.Today.AddDays(8).ToString("yyyy-MM-ddTHH:mm:ss"), newStartTime = "12:00:00" };

        (await SendAsync(HttpMethod.Post, $"/appointments/{id}/reschedule", TestJwt.Create(Guid.NewGuid(), Citizen), body))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await SendAsync(HttpMethod.Post, $"/appointments/{id}/reschedule", TestJwt.Create(Guid.NewGuid(), Administrator), body))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Reschedule_ToATakenSlot_IsAConflict_ToTheSameTime_IsRejected()
    {
        var (doctor, center) = await NewDoctorAsync();
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);
        var first = await CreateAppointmentAsync(token, doctor, center, "10:00:00");
        await CreateAppointmentAsync(TestJwt.Create(Guid.NewGuid(), Citizen), doctor, center, "11:00:00");
        var sameDay = DateTime.Today.AddDays(5).ToString("yyyy-MM-ddTHH:mm:ss");

        var taken = await SendAsync(HttpMethod.Post, $"/appointments/{first}/reschedule", token, new { newDate = sameDay, newStartTime = "11:00:00" });
        var same = await SendAsync(HttpMethod.Post, $"/appointments/{first}/reschedule", token, new { newDate = sameDay, newStartTime = "10:00:00" });

        taken.StatusCode.Should().Be(HttpStatusCode.Conflict);
        same.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await MessageAsync(same)).Should().Contain("mismo");
    }

    [Fact]
    public async Task Reschedule_OutsideTheScheduleOrOnTheSecondOfTheSlotGrid_IsRejected()
    {
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);
        var tuesday = NextWeekday(DayOfWeek.Tuesday);
        var created = await BookDemoAsync(token, DemoData.DoctorCardiologyId, DemoData.HealthCenterNorteId, 2, tuesday, "09:00:00");
        var id = (await ReadJsonAsync(created)).GetProperty("id").GetGuid();

        var wednesday = await SendAsync(HttpMethod.Post, $"/appointments/{id}/reschedule", token,
            new { newDate = NextWeekday(DayOfWeek.Wednesday).ToString("yyyy-MM-ddTHH:mm:ss"), newStartTime = "09:00:00" });
        var offGrid = await SendAsync(HttpMethod.Post, $"/appointments/{id}/reschedule", token,
            new { newDate = tuesday.ToString("yyyy-MM-ddTHH:mm:ss"), newStartTime = "09:10:00" });

        wednesday.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        offGrid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Reschedule_ACancelledAppointment_IsRejected()
    {
        var (doctor, center) = await NewDoctorAsync();
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);
        var id = await CreateAppointmentAsync(token, doctor, center);
        await SendAsync(HttpMethod.Post, $"/appointments/{id}/cancel", token, new { reason = "x" });

        var response = await SendAsync(HttpMethod.Post, $"/appointments/{id}/reschedule", token,
            new { newDate = DateTime.Today.AddDays(8).ToString("yyyy-MM-ddTHH:mm:ss"), newStartTime = "12:00:00" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Reschedule_RequiresAuthentication() =>
        (await SendAsync(HttpMethod.Post, $"/appointments/{Guid.NewGuid()}/reschedule", null,
            new { newDate = DateTime.Today.AddDays(8).ToString("yyyy-MM-ddTHH:mm:ss"), newStartTime = "12:00:00" }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

    // ---- completar ----

    [Theory]
    [InlineData(HealthWorker)]
    [InlineData(Administrator)]
    public async Task Complete_AsStaffOnceTheDateArrived_CompletesAndPublishesAnEvent(string role)
    {
        var (doctor, center) = await NewDoctorAsync();
        var patientToken = TestJwt.Create(Guid.NewGuid(), Citizen);
        var id = await CreateAppointmentAsync(patientToken, doctor, center);

        using (_api.AdvanceClock(TimeSpan.FromDays(6)))
        {
            var response = await SendAsync(HttpMethod.Post, $"{AdminPath}/{id}/complete", TestJwt.Create(Guid.NewGuid(), role),
                new { notes = "Control en 6 meses" });

            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var appointment = await ReadJsonAsync(await SendAsync(HttpMethod.Get, $"/appointments/{id}", patientToken));
        appointment.GetProperty("status").GetString().Should().Be("Completed");
        appointment.GetProperty("notes").GetString().Should().Be("Control en 6 meses");
        (await EventTypesOfAsync(id)).Should().Equal("AppointmentCreatedIntegrationEvent", "AppointmentCompletedIntegrationEvent");
    }

    [Fact]
    public async Task Complete_BeforeTheAppointmentDay_IsRejected()
    {
        var (doctor, center) = await NewDoctorAsync();
        var id = await CreateAppointmentAsync(TestJwt.Create(Guid.NewGuid(), Citizen), doctor, center);

        var response = await SendAsync(HttpMethod.Post, $"{AdminPath}/{id}/complete", TestJwt.Create(Guid.NewGuid(), HealthWorker), new { });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await MessageAsync(response)).Should().Contain("hoy");
    }

    [Fact]
    public async Task Complete_AsACitizenOrAnonymous_IsForbiddenOrUnauthorized()
    {
        var (doctor, center) = await NewDoctorAsync();
        var patientToken = TestJwt.Create(Guid.NewGuid(), Citizen);
        var id = await CreateAppointmentAsync(patientToken, doctor, center);

        (await SendAsync(HttpMethod.Post, $"{AdminPath}/{id}/complete", patientToken, new { })).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await SendAsync(HttpMethod.Post, $"{AdminPath}/{id}/complete", null, new { })).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
        (await StatusOfAsync(patientToken, id)).Should().Be("Scheduled");
    }

    [Fact]
    public async Task Complete_TwiceOrACancelledAppointment_IsRejected()
    {
        var (doctor, center) = await NewDoctorAsync();
        var patientToken = TestJwt.Create(Guid.NewGuid(), Citizen);
        var completed = await CreateAppointmentAsync(patientToken, doctor, center, "09:00:00");
        var cancelled = await CreateAppointmentAsync(patientToken, doctor, center, "10:00:00");
        await SendAsync(HttpMethod.Post, $"/appointments/{cancelled}/cancel", patientToken, new { reason = "x" });
        var staff = TestJwt.Create(Guid.NewGuid(), HealthWorker);

        using (_api.AdvanceClock(TimeSpan.FromDays(6)))
        {
            (await SendAsync(HttpMethod.Post, $"{AdminPath}/{completed}/complete", staff, new { })).StatusCode.Should().Be(HttpStatusCode.OK);
            (await SendAsync(HttpMethod.Post, $"{AdminPath}/{completed}/complete", staff, new { })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await SendAsync(HttpMethod.Post, $"{AdminPath}/{cancelled}/complete", staff, new { })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
    }

    [Fact]
    public async Task Complete_AnUnknownAppointment_IsNotFound() =>
        (await SendAsync(HttpMethod.Post, $"{AdminPath}/{Guid.NewGuid()}/complete", TestJwt.Create(Guid.NewGuid(), HealthWorker), new { }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

    // ---- ausencia ----

    [Fact]
    public async Task NoShow_AsStaffOnceTheTimePassed_MarksItAndPublishesAnEvent()
    {
        var (doctor, center) = await NewDoctorAsync();
        var patientToken = TestJwt.Create(Guid.NewGuid(), Citizen);
        var id = await CreateAppointmentAsync(patientToken, doctor, center);
        var staff = TestJwt.Create(Guid.NewGuid(), HealthWorker);

        (await SendAsync(HttpMethod.Post, $"{AdminPath}/{id}/no-show", staff)).StatusCode
            .Should().Be(HttpStatusCode.BadRequest, "todavía no llegó la hora del turno");

        using (_api.AdvanceClock(TimeSpan.FromDays(6)))
        {
            (await SendAsync(HttpMethod.Post, $"{AdminPath}/{id}/no-show", staff)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        (await StatusOfAsync(patientToken, id)).Should().Be("NoShow");
        (await EventTypesOfAsync(id)).Should().Equal("AppointmentCreatedIntegrationEvent", "AppointmentNoShowIntegrationEvent");
    }

    [Fact]
    public async Task NoShow_AsACitizen_IsForbidden_AndACancelledAppointmentCannotBeMarked()
    {
        var (doctor, center) = await NewDoctorAsync();
        var patientToken = TestJwt.Create(Guid.NewGuid(), Citizen);
        var id = await CreateAppointmentAsync(patientToken, doctor, center);
        await SendAsync(HttpMethod.Post, $"/appointments/{id}/cancel", patientToken, new { reason = "x" });

        (await SendAsync(HttpMethod.Post, $"{AdminPath}/{id}/no-show", patientToken)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using (_api.AdvanceClock(TimeSpan.FromDays(6)))
        {
            (await SendAsync(HttpMethod.Post, $"{AdminPath}/{id}/no-show", TestJwt.Create(Guid.NewGuid(), HealthWorker)))
                .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
    }
}
