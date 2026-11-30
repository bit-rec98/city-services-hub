using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CityServicesHub.BuildingBlocks.EventBus.Contracts;
using CityServicesHub.IntegrationTests;

namespace Notifications.IntegrationTests;

/// <summary>
/// Flujo completo de eventos: un evento publicado en Redis Streams llega al consumidor de
/// Notifications, se guarda en PostgreSQL y el paciente lo ve por la API HTTP autenticada.
/// </summary>
[Trait("Category", "Integration")]
public class NotificationsEventFlowTests : IClassFixture<NotificationsApiFixture>
{
    private readonly NotificationsApiFixture _api;

    public NotificationsEventFlowTests(NotificationsApiFixture api) => _api = api;

    // ---- helpers ----

    private static AppointmentCreatedIntegrationEvent Created(Guid appointmentId, Guid patientId) => new()
    {
        AppointmentId = appointmentId, PatientId = patientId, DoctorName = "Dra. García",
        HealthCenterName = "Centro 1", ScheduledDate = new DateTime(2026, 12, 15), StartTime = "10:30"
    };

    private static AppointmentConfirmedIntegrationEvent Confirmed(Guid appointmentId, Guid patientId) => new()
    {
        AppointmentId = appointmentId, PatientId = patientId, DoctorName = "Dra. García",
        HealthCenterName = "Centro 1", ScheduledDate = new DateTime(2026, 12, 15), StartTime = "10:30"
    };

    private static AppointmentCancelledIntegrationEvent Cancelled(Guid appointmentId, Guid patientId, string reason) => new()
    {
        AppointmentId = appointmentId, PatientId = patientId, DoctorName = "Dra. García",
        HealthCenterName = "Centro 1", ScheduledDate = new DateTime(2026, 12, 15), StartTime = "10:30", Reason = reason
    };

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, Guid userId)
    {
        var request = new HttpRequestMessage(method, "/api/v1/notifications" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.Create(userId, "Citizen"));
        return await _api.Client.SendAsync(request);
    }

    private async Task<List<JsonElement>> NotificationsOfAsync(Guid userId)
    {
        var response = await SendAsync(HttpMethod.Get, "", userId);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("items").EnumerateArray().ToList();
    }

    private async Task<List<JsonElement>> WaitForNotificationsAsync(Guid userId, int expected, int timeoutSeconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        List<JsonElement> items;
        do
        {
            items = await NotificationsOfAsync(userId);
            if (items.Count >= expected)
                return items;
            await Task.Delay(100);
        }
        while (DateTime.UtcNow < deadline);

        return items;
    }

    // ---- pruebas ----

    [Fact]
    public async Task AppointmentCreatedEvent_BecomesAnUnreadNotificationForThePatient()
    {
        var patient = Guid.NewGuid();
        var appointment = Guid.NewGuid();

        await _api.PublishAsync(Created(appointment, patient));

        var items = await WaitForNotificationsAsync(patient, 1);
        var notification = items.Should().ContainSingle().Subject;
        notification.GetProperty("title").GetString().Should().Be("Turno agendado");
        notification.GetProperty("content").GetString().Should().Contain("Dra. García").And.Contain("15/12/2026").And.Contain("10:30");
        notification.GetProperty("referenceType").GetString().Should().Be("Appointment");
        notification.GetProperty("referenceId").GetGuid().Should().Be(appointment);
        notification.GetProperty("userId").GetGuid().Should().Be(patient);

        var count = await (await SendAsync(HttpMethod.Get, "/unread-count", patient)).Content.ReadFromJsonAsync<JsonElement>();
        count.GetProperty("count").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task TheSameEventDeliveredTwice_CreatesOnlyOneNotification()
    {
        var patient = Guid.NewGuid();
        var @event = Created(Guid.NewGuid(), patient);

        await _api.PublishAsync(@event);
        await WaitForNotificationsAsync(patient, 1);
        await _api.PublishAsync(@event); // entrega duplicada del mismo evento
        await Task.Delay(1500); // tiempo para que el consumidor procese el duplicado

        (await NotificationsOfAsync(patient)).Should().ContainSingle();
    }

    [Fact]
    public async Task TheWholeLifecycle_CreatesOneNotificationPerEventType()
    {
        var patient = Guid.NewGuid();
        var appointment = Guid.NewGuid();

        await _api.PublishAsync(Created(appointment, patient));
        await _api.PublishAsync(Confirmed(appointment, patient));
        await _api.PublishAsync(Cancelled(appointment, patient, "el médico no atiende ese día"));

        var items = await WaitForNotificationsAsync(patient, 3);
        items.Select(i => i.GetProperty("title").GetString()).Should().BeEquivalentTo(
            "Turno agendado", "Turno confirmado", "Turno cancelado");
        var cancelled = items.Single(i => i.GetProperty("title").GetString() == "Turno cancelado");
        cancelled.GetProperty("content").GetString().Should().Contain("el médico no atiende ese día");
    }

    [Fact]
    public async Task RescheduleCompletionAndNoShowEvents_AlsoBecomeNotifications()
    {
        var patient = Guid.NewGuid();
        var other = Guid.NewGuid();
        var appointment = Guid.NewGuid();

        await _api.PublishAsync(new AppointmentRescheduledIntegrationEvent
        {
            AppointmentId = appointment, PatientId = patient, DoctorName = "Dra. García", HealthCenterName = "Centro 1",
            ScheduledDate = new DateTime(2026, 12, 22), StartTime = "11:00",
            PreviousScheduledDate = new DateTime(2026, 12, 15), PreviousStartTime = "10:30"
        });
        await _api.PublishAsync(new AppointmentCompletedIntegrationEvent
        {
            AppointmentId = appointment, PatientId = patient, DoctorName = "Dra. García", HealthCenterName = "Centro 1",
            ScheduledDate = new DateTime(2026, 12, 22), StartTime = "11:00"
        });
        await _api.PublishAsync(new AppointmentNoShowIntegrationEvent
        {
            AppointmentId = Guid.NewGuid(), PatientId = other, DoctorName = "Dra. García", HealthCenterName = "Centro 1",
            ScheduledDate = new DateTime(2026, 12, 23), StartTime = "09:00"
        });

        var items = await WaitForNotificationsAsync(patient, 2);
        items.Select(i => i.GetProperty("title").GetString()).Should().BeEquivalentTo("Turno reprogramado", "Atención finalizada");
        (await WaitForNotificationsAsync(other, 1)).Single().GetProperty("title").GetString().Should().Be("Ausencia registrada");
    }

    [Fact]
    public async Task TwoReschedulesOfTheSameAppointment_ProduceTwoNotifications()
    {
        // La idempotencia es por evento, no por turno: cada reprogramación es un evento distinto.
        var patient = Guid.NewGuid();
        var appointment = Guid.NewGuid();
        AppointmentRescheduledIntegrationEvent Reschedule(string time) => new()
        {
            AppointmentId = appointment, PatientId = patient, DoctorName = "Dra. García", HealthCenterName = "Centro 1",
            ScheduledDate = new DateTime(2026, 12, 22), StartTime = time,
            PreviousScheduledDate = new DateTime(2026, 12, 15), PreviousStartTime = "10:30"
        };

        await _api.PublishAsync(Reschedule("11:00"));
        await _api.PublishAsync(Reschedule("12:00"));

        (await WaitForNotificationsAsync(patient, 2)).Should().HaveCount(2);
    }

    [Fact]
    public async Task NotificationsAreVisibleOnlyToTheirPatient()
    {
        var patient = Guid.NewGuid();
        var someoneElse = Guid.NewGuid();

        await _api.PublishAsync(Created(Guid.NewGuid(), patient));
        await WaitForNotificationsAsync(patient, 1);

        (await NotificationsOfAsync(someoneElse)).Should().BeEmpty();
    }

    [Fact]
    public async Task APatientCanMarkTheNotificationAsRead_ButNotSomeoneElses()
    {
        var patient = Guid.NewGuid();
        await _api.PublishAsync(Created(Guid.NewGuid(), patient));
        var notificationId = (await WaitForNotificationsAsync(patient, 1)).Single().GetProperty("id").GetGuid();

        (await SendAsync(HttpMethod.Post, $"/{notificationId}/read", Guid.NewGuid())).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await SendAsync(HttpMethod.Post, $"/{notificationId}/read", patient)).StatusCode
            .Should().Be(HttpStatusCode.NoContent);

        var count = await (await SendAsync(HttpMethod.Get, "/unread-count", patient)).Content.ReadFromJsonAsync<JsonElement>();
        count.GetProperty("count").GetInt32().Should().Be(0);
    }

    [Fact]
    public async Task Notifications_RequireAuthentication()
    {
        var response = await _api.Client.GetAsync("/api/v1/notifications");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
