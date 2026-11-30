using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CityServicesHub.IntegrationTests;
using MedicalAppointments.Infrastructure.Data;

namespace MedicalAppointments.IntegrationTests;

/// <summary>
/// Pruebas HTTP de extremo a extremo de la API de turnos: autenticación JWT real, validación,
/// autorización por propietario y persistencia contra PostgreSQL (migraciones incluidas).
/// </summary>
[Trait("Category", "Integration")]
public partial class AppointmentsApiTests : IClassFixture<AppointmentsApiFixture>
{
    private const string Citizen = "Citizen";
    private const string Administrator = "Administrator";

    private readonly AppointmentsApiFixture _api;

    public AppointmentsApiTests(AppointmentsApiFixture api) => _api = api;

    // ---- helpers ----

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, string? token = null, object? body = null)
    {
        var request = new HttpRequestMessage(method, "/api/v1" + path);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            request.Content = JsonContent.Create(body);

        return await _api.Client.SendAsync(request);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    private async Task<(Guid DoctorId, Guid HealthCenterId)> NewDoctorAsync() =>
        await _api.SeedDoctorAndCenterAsync();

    private static object NewAppointment(
        Guid doctorId, Guid healthCenterId, string startTime = "10:00:00", Guid? patientId = null,
        string patientName = "Ana López", string? email = "ana@example.com", DateTime? date = null) => new
    {
        patientId,
        patientName,
        patientDocumentNumber = "12345678",
        patientEmail = email,
        doctorId,
        healthCenterId,
        specialty = 0,
        scheduledDate = (date ?? DateTime.Today.AddDays(5)).ToString("yyyy-MM-ddTHH:mm:ss"),
        startTime,
        attentionType = 0,
        reason = "Consulta"
    };

    private async Task<Guid> CreateAppointmentAsync(string token, Guid doctorId, Guid centerId, string startTime = "10:00:00")
    {
        var response = await SendAsync(HttpMethod.Post, "/appointments", token, NewAppointment(doctorId, centerId, startTime));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
    }

    // ---- authentication ----

    [Fact]
    public async Task Request_WithoutToken_IsUnauthorized()
    {
        var response = await SendAsync(HttpMethod.Get, $"/appointments/{Guid.NewGuid()}");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Request_WithTamperedToken_IsUnauthorized()
    {
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);
        var tampered = token[..^4] + "AAAA";

        var response = await SendAsync(HttpMethod.Get, $"/appointments/{Guid.NewGuid()}", tampered);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ---- validation ----

    [Fact]
    public async Task Create_WithEmptyName_ReturnsBadRequestWithMessage()
    {
        var (doctor, center) = await NewDoctorAsync();
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);

        var response = await SendAsync(HttpMethod.Post, "/appointments", token,
            NewAppointment(doctor, center, patientName: ""));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReadJsonAsync(response)).GetProperty("message").GetString().Should().Contain("nombre");
    }

    [Fact]
    public async Task Create_WithPastDate_ReturnsBadRequest()
    {
        var (doctor, center) = await NewDoctorAsync();
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);

        var response = await SendAsync(HttpMethod.Post, "/appointments", token,
            NewAppointment(doctor, center, date: DateTime.Today.AddDays(-3)));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Create_WithMalformedEmail_ReturnsBadRequest()
    {
        var (doctor, center) = await NewDoctorAsync();
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);

        var response = await SendAsync(HttpMethod.Post, "/appointments", token,
            NewAppointment(doctor, center, email: "not-an-email"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Cancel_WithoutReason_ReturnsBadRequest()
    {
        var (doctor, center) = await NewDoctorAsync();
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);
        var id = await CreateAppointmentAsync(token, doctor, center);

        var response = await SendAsync(HttpMethod.Post, $"/appointments/{id}/cancel", token, new { reason = "" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ---- creation ----

    [Fact]
    public async Task Create_TakesPatientFromTokenAndIgnoresBodyPatientId()
    {
        var (doctor, center) = await NewDoctorAsync();
        var alice = Guid.NewGuid();
        var someoneElse = Guid.NewGuid();

        var response = await SendAsync(HttpMethod.Post, "/appointments", TestJwt.Create(alice, Citizen),
            NewAppointment(doctor, center, patientId: someoneElse));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        (await ReadJsonAsync(response)).GetProperty("patientId").GetGuid().Should().Be(alice);
    }

    [Fact]
    public async Task Create_AsAdministrator_CanCreateForAnotherPatient()
    {
        var (doctor, center) = await NewDoctorAsync();
        var patient = Guid.NewGuid();

        var response = await SendAsync(HttpMethod.Post, "/appointments", TestJwt.Create(Guid.NewGuid(), Administrator),
            NewAppointment(doctor, center, patientId: patient));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        (await ReadJsonAsync(response)).GetProperty("patientId").GetGuid().Should().Be(patient);
    }

    [Fact]
    public async Task Create_InAnAlreadyTakenSlot_ReturnsConflict()
    {
        var (doctor, center) = await NewDoctorAsync();
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);
        await CreateAppointmentAsync(token, doctor, center, "09:00:00");

        var response = await SendAsync(HttpMethod.Post, "/appointments", token, NewAppointment(doctor, center, "09:00:00"));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Create_WithUnknownDoctor_ReturnsBadRequest()
    {
        var (_, center) = await NewDoctorAsync();

        var response = await SendAsync(HttpMethod.Post, "/appointments", TestJwt.Create(Guid.NewGuid(), Citizen),
            NewAppointment(Guid.NewGuid(), center));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ---- ownership on read ----

    [Fact]
    public async Task Get_AsOwner_ReturnsAppointment()
    {
        var (doctor, center) = await NewDoctorAsync();
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);
        var id = await CreateAppointmentAsync(token, doctor, center);

        var response = await SendAsync(HttpMethod.Get, $"/appointments/{id}", token);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadJsonAsync(response)).GetProperty("status").GetString().Should().Be("Scheduled");
    }

    [Fact]
    public async Task Get_AsAnotherUser_ReturnsNotFound()
    {
        var (doctor, center) = await NewDoctorAsync();
        var id = await CreateAppointmentAsync(TestJwt.Create(Guid.NewGuid(), Citizen), doctor, center);

        var response = await SendAsync(HttpMethod.Get, $"/appointments/{id}", TestJwt.Create(Guid.NewGuid(), Citizen));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Get_AsAdministrator_ReturnsAppointment()
    {
        var (doctor, center) = await NewDoctorAsync();
        var id = await CreateAppointmentAsync(TestJwt.Create(Guid.NewGuid(), Citizen), doctor, center);

        var response = await SendAsync(HttpMethod.Get, $"/appointments/{id}", TestJwt.Create(Guid.NewGuid(), Administrator));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ---- listing ----

    [Fact]
    public async Task ListMine_ReturnsOnlyTheCallersAppointments()
    {
        var (doctor, center) = await NewDoctorAsync();
        var alice = Guid.NewGuid();
        var aliceToken = TestJwt.Create(alice, Citizen);
        var aliceAppointment = await CreateAppointmentAsync(aliceToken, doctor, center, "08:00:00");
        await CreateAppointmentAsync(TestJwt.Create(Guid.NewGuid(), Citizen), doctor, center, "08:30:00");

        var response = await SendAsync(HttpMethod.Get, "/appointments/patient/me", aliceToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var items = (await ReadJsonAsync(response)).EnumerateArray().ToList();
        items.Should().ContainSingle().Which.GetProperty("id").GetGuid().Should().Be(aliceAppointment);
    }

    [Fact]
    public async Task ListByPatient_ForSelf_IsOk()
    {
        var alice = Guid.NewGuid();

        var response = await SendAsync(HttpMethod.Get, $"/appointments/patient/{alice}", TestJwt.Create(alice, Citizen));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ListByPatient_ForAnotherPatient_IsForbidden()
    {
        var response = await SendAsync(
            HttpMethod.Get, $"/appointments/patient/{Guid.NewGuid()}", TestJwt.Create(Guid.NewGuid(), Citizen));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ListByPatient_AsAdministrator_IsOk()
    {
        var response = await SendAsync(
            HttpMethod.Get, $"/appointments/patient/{Guid.NewGuid()}", TestJwt.Create(Guid.NewGuid(), Administrator));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ---- confirm / cancel ----

    [Fact]
    public async Task Confirm_AsAnotherUser_ReturnsNotFoundAndLeavesAppointmentUntouched()
    {
        var (doctor, center) = await NewDoctorAsync();
        var ownerToken = TestJwt.Create(Guid.NewGuid(), Citizen);
        var id = await CreateAppointmentAsync(ownerToken, doctor, center);

        var response = await SendAsync(HttpMethod.Post, $"/appointments/{id}/confirm", TestJwt.Create(Guid.NewGuid(), Citizen));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var current = await ReadJsonAsync(await SendAsync(HttpMethod.Get, $"/appointments/{id}", ownerToken));
        current.GetProperty("status").GetString().Should().Be("Scheduled");
    }

    [Fact]
    public async Task Cancel_AsAnotherUser_ReturnsNotFoundAndLeavesAppointmentUntouched()
    {
        var (doctor, center) = await NewDoctorAsync();
        var ownerToken = TestJwt.Create(Guid.NewGuid(), Citizen);
        var id = await CreateAppointmentAsync(ownerToken, doctor, center);

        var response = await SendAsync(HttpMethod.Post, $"/appointments/{id}/cancel",
            TestJwt.Create(Guid.NewGuid(), Citizen), new { reason = "intruso" });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var current = await ReadJsonAsync(await SendAsync(HttpMethod.Get, $"/appointments/{id}", ownerToken));
        current.GetProperty("status").GetString().Should().Be("Scheduled");
    }

    [Fact]
    public async Task OwnerCanConfirmThenCancel_AndStatusIsPersisted()
    {
        var (doctor, center) = await NewDoctorAsync();
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);
        var id = await CreateAppointmentAsync(token, doctor, center);

        (await SendAsync(HttpMethod.Post, $"/appointments/{id}/confirm", token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadJsonAsync(await SendAsync(HttpMethod.Get, $"/appointments/{id}", token)))
            .GetProperty("status").GetString().Should().Be("Confirmed");

        (await SendAsync(HttpMethod.Post, $"/appointments/{id}/cancel", token, new { reason = "ya no puedo" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var final = await ReadJsonAsync(await SendAsync(HttpMethod.Get, $"/appointments/{id}", token));
        final.GetProperty("status").GetString().Should().Be("Cancelled");
        final.GetProperty("cancellationReason").GetString().Should().Be("ya no puedo");
    }

    // ---- eventos publicados en Redis Streams ----

    [Fact]
    public async Task Create_PublishesACreatedEventToTheStream()
    {
        var (doctor, center) = await NewDoctorAsync();
        var patient = Guid.NewGuid();
        var id = await CreateAppointmentAsync(TestJwt.Create(patient, Citizen), doctor, center, "11:00:00");

        var events = await _api.EventsForAsync(id);

        var created = events.Should().ContainSingle().Subject;
        created.Type.Should().Be("AppointmentCreatedIntegrationEvent");
        using var payload = JsonDocument.Parse(created.Payload);
        payload.RootElement.GetProperty("appointmentId").GetGuid().Should().Be(id);
        payload.RootElement.GetProperty("patientId").GetGuid().Should().Be(patient);
        payload.RootElement.GetProperty("startTime").GetString().Should().Be("11:00");
        payload.RootElement.GetProperty("doctorName").GetString().Should().Contain("García");
    }

    [Fact]
    public async Task ConfirmThenCancel_PublishEventsInOrder_WithTheCancellationReason()
    {
        var (doctor, center) = await NewDoctorAsync();
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);
        var id = await CreateAppointmentAsync(token, doctor, center);

        await SendAsync(HttpMethod.Post, $"/appointments/{id}/confirm", token);
        await SendAsync(HttpMethod.Post, $"/appointments/{id}/cancel", token, new { reason = "viaje inesperado" });

        var events = await _api.EventsForAsync(id);
        events.Select(e => e.Type).Should().Equal(
            "AppointmentCreatedIntegrationEvent",
            "AppointmentConfirmedIntegrationEvent",
            "AppointmentCancelledIntegrationEvent");
        events[2].Payload.Should().Contain("viaje inesperado");
    }

    [Fact]
    public async Task RejectedRequests_PublishNothing()
    {
        var (doctor, center) = await NewDoctorAsync();
        var ownerToken = TestJwt.Create(Guid.NewGuid(), Citizen);
        var intruderToken = TestJwt.Create(Guid.NewGuid(), Citizen);
        var id = await CreateAppointmentAsync(ownerToken, doctor, center);
        var before = await _api.EventStreamLengthAsync();

        await SendAsync(HttpMethod.Post, "/appointments", ownerToken, NewAppointment(doctor, center, patientName: "")); // 400
        await SendAsync(HttpMethod.Post, "/appointments", ownerToken, NewAppointment(doctor, center)); // 409 (mismo horario)
        await SendAsync(HttpMethod.Post, $"/appointments/{id}/confirm", intruderToken); // 404
        await SendAsync(HttpMethod.Post, $"/appointments/{id}/cancel", intruderToken, new { reason = "x" }); // 404
        await SendAsync(HttpMethod.Post, $"/appointments/{id}/cancel", ownerToken, new { reason = "" }); // 400

        (await _api.EventStreamLengthAsync()).Should().Be(before);
    }

    // ---- helpers de agenda ----

    /// <summary>Próxima fecha (a partir de dentro de una semana) que cae en el día de la semana indicado.</summary>
    private static DateTime NextWeekday(DayOfWeek day)
    {
        var date = DateTime.Today.AddDays(7);
        while (date.DayOfWeek != day)
            date = date.AddDays(1);
        return date;
    }

    private async Task<List<JsonElement>> SlotsAsync(string token, Guid doctorId, Guid healthCenterId, DateTime date)
    {
        var response = await SendAsync(
            HttpMethod.Get, $"/appointments/available-slots?doctorId={doctorId}&healthCenterId={healthCenterId}&date={date:yyyy-MM-dd}", token);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await ReadJsonAsync(response)).EnumerateArray().ToList();
    }

    private Task<HttpResponseMessage> BookDemoAsync(
        string token, Guid doctorId, Guid centerId, int specialty, DateTime date, string start) =>
        SendAsync(HttpMethod.Post, "/appointments", token, new
        {
            patientName = "Demo",
            patientDocumentNumber = "12345678",
            doctorId,
            healthCenterId = centerId,
            specialty,
            scheduledDate = date.ToString("yyyy-MM-ddTHH:mm:ss"),
            startTime = start,
            attentionType = 0
        });

    private static async Task<string> MessageAsync(HttpResponseMessage response) =>
        (await ReadJsonAsync(response)).GetProperty("message").GetString()!;

    // ---- médicos ----

    [Fact]
    public async Task Doctors_RequireAuthentication() =>
        (await SendAsync(HttpMethod.Get, "/doctors")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

    [Fact]
    public async Task Doctors_CanBeFilteredBySpecialtyAndHealthCenter()
    {
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);

        var cardiologists = await ReadJsonAsync(await SendAsync(HttpMethod.Get, "/doctors?specialty=2", token));
        var atSur = await ReadJsonAsync(await SendAsync(HttpMethod.Get, $"/doctors?healthCenterId={DemoData.HealthCenterSurId}", token));

        cardiologists.EnumerateArray().Select(d => d.GetProperty("id").GetGuid()).Should().Contain(DemoData.DoctorCardiologyId)
            .And.NotContain(DemoData.DoctorDermatologyId);
        atSur.EnumerateArray().Select(d => d.GetProperty("id").GetGuid()).Should()
            .Contain(new[] { DemoData.DoctorGeneralId, DemoData.DoctorDermatologyId }).And.NotContain(DemoData.DoctorCardiologyId);
        cardiologists.EnumerateArray().First().GetProperty("healthCenterIds").EnumerateArray().Select(x => x.GetGuid())
            .Should().Contain(DemoData.HealthCenterNorteId);
    }

    // ---- franjas libres ----

    [Fact]
    public async Task AvailableSlots_ListTheScheduleCutIntoTheDoctorsDuration()
    {
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);

        var slots = await SlotsAsync(token, DemoData.DoctorCardiologyId, DemoData.HealthCenterNorteId, NextWeekday(DayOfWeek.Thursday));

        // Horario de la cardióloga: 08:00-13:00 con franjas de 30 minutos
        slots.Select(s => s.GetProperty("startTime").GetString()).Should().Equal(
            "08:00", "08:30", "09:00", "09:30", "10:00", "10:30", "11:00", "11:30", "12:00", "12:30");
        slots[0].GetProperty("endTime").GetString().Should().Be("08:30");
        slots[0].GetProperty("doctorName").GetString().Should().Contain("Ruiz");
        slots[0].GetProperty("healthCenterName").GetString().Should().Be("Centro de Salud Norte");
    }

    [Fact]
    public async Task AvailableSlots_ARequestedSlotDisappearsOnceBooked()
    {
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);
        var thursday = NextWeekday(DayOfWeek.Thursday).AddDays(7);

        (await BookDemoAsync(token, DemoData.DoctorCardiologyId, DemoData.HealthCenterNorteId, 2, thursday, "09:30:00"))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        var slots = await SlotsAsync(token, DemoData.DoctorCardiologyId, DemoData.HealthCenterNorteId, thursday);
        slots.Select(s => s.GetProperty("startTime").GetString()).Should().NotContain("09:30").And.Contain("09:00").And.Contain("10:00");
    }

    [Fact]
    public async Task AvailableSlots_AreEmptyOnADayTheDoctorDoesNotWork()
    {
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);

        (await SlotsAsync(token, DemoData.DoctorCardiologyId, DemoData.HealthCenterNorteId, NextWeekday(DayOfWeek.Wednesday)))
            .Should().BeEmpty();
    }

    [Fact]
    public async Task AvailableSlots_AreEmptyForADoctorWhoDoesNotWorkAtTheCenter()
    {
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);

        (await SlotsAsync(token, DemoData.DoctorCardiologyId, DemoData.HealthCenterSurId, NextWeekday(DayOfWeek.Tuesday)))
            .Should().BeEmpty();
    }

    [Fact]
    public async Task AvailableSlots_ForAnUnknownDoctorOrCenter_ReturnNotFound()
    {
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);
        var date = NextWeekday(DayOfWeek.Tuesday).ToString("yyyy-MM-dd");

        (await SendAsync(HttpMethod.Get, $"/appointments/available-slots?doctorId={Guid.NewGuid()}&healthCenterId={DemoData.HealthCenterNorteId}&date={date}", token))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await SendAsync(HttpMethod.Get, $"/appointments/available-slots?doctorId={DemoData.DoctorCardiologyId}&healthCenterId={Guid.NewGuid()}&date={date}", token))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AvailableSlots_RequireAuthentication() =>
        (await SendAsync(HttpMethod.Get, $"/appointments/available-slots?doctorId={DemoData.DoctorCardiologyId}&healthCenterId={DemoData.HealthCenterNorteId}&date=2030-01-01"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

    // ---- reglas de reserva ----

    [Fact]
    public async Task Booking_OutsideTheDoctorsSchedule_IsRejected()
    {
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);

        var onAnotherWeekday = await BookDemoAsync(token, DemoData.DoctorCardiologyId, DemoData.HealthCenterNorteId, 2, NextWeekday(DayOfWeek.Wednesday), "09:00:00");
        var tooLate = await BookDemoAsync(token, DemoData.DoctorCardiologyId, DemoData.HealthCenterNorteId, 2, NextWeekday(DayOfWeek.Tuesday), "15:00:00");

        onAnotherWeekday.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await MessageAsync(onAnotherWeekday)).Should().Contain("horario de atención");
        tooLate.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Booking_AtADoctorWhoDoesNotWorkAtTheCenter_IsRejected()
    {
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);

        var response = await BookDemoAsync(token, DemoData.DoctorCardiologyId, DemoData.HealthCenterSurId, 2, NextWeekday(DayOfWeek.Tuesday), "09:00:00");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await MessageAsync(response)).Should().Contain("no atiende en el centro");
    }

    [Fact]
    public async Task Booking_ASpecialtyTheDoctorDoesNotHandle_IsRejected()
    {
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);

        var response = await BookDemoAsync(token, DemoData.DoctorCardiologyId, DemoData.HealthCenterNorteId, 1, NextWeekday(DayOfWeek.Tuesday), "09:00:00");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await MessageAsync(response)).Should().Contain("especialidad");
    }

    [Fact]
    public async Task Booking_AStartThatIsNotOnTheSlotGrid_IsRejected()
    {
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);

        var response = await BookDemoAsync(token, DemoData.DoctorCardiologyId, DemoData.HealthCenterNorteId, 2, NextWeekday(DayOfWeek.Tuesday), "09:10:00");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await MessageAsync(response)).Should().Contain("franja");
    }

    [Fact]
    public async Task Booking_InThePastOrTooFarAhead_IsRejected()
    {
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);

        var past = await BookDemoAsync(token, DemoData.DoctorGeneralId, DemoData.HealthCenterNorteId, 0, DateTime.Today.AddDays(-5), "09:00:00");
        var farAhead = await BookDemoAsync(token, DemoData.DoctorGeneralId, DemoData.HealthCenterNorteId, 0, DateTime.Today.AddDays(200), "09:00:00");

        past.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        farAhead.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await MessageAsync(farAhead)).Should().Contain("anticipación");
    }

    [Fact]
    public async Task Booking_TwoOverlappingAppointmentsWithDifferentDoctors_IsAConflictForThePatient()
    {
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);
        var monday = NextWeekday(DayOfWeek.Monday).AddDays(14);
        var (otherDoctor, otherCenter) = await NewDoctorAsync();

        (await BookDemoAsync(token, DemoData.DoctorGeneralId, DemoData.HealthCenterNorteId, 0, monday, "09:00:00"))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // El otro médico está libre a esa hora; el que está ocupado es el paciente.
        var overlapping = await SendAsync(HttpMethod.Post, "/appointments", token,
            NewAppointment(otherDoctor, otherCenter, "09:00:00", date: monday));
        var adjacent = await SendAsync(HttpMethod.Post, "/appointments", token,
            NewAppointment(otherDoctor, otherCenter, "09:30:00", date: monday));

        overlapping.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await MessageAsync(overlapping)).Should().Contain("paciente");
        adjacent.StatusCode.Should().Be(HttpStatusCode.Created); // consecutivo, sin superposición
    }

    // ---- datos de demostración ----

    [Fact]
    public async Task DemoData_IsLoadedAtStartupWithKnownIds()
    {
        var response = await SendAsync(HttpMethod.Get, "/healthcenters");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var centers = (await ReadJsonAsync(response)).EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).ToList();
        centers.Should().Contain(new[] { DemoData.HealthCenterNorteId, DemoData.HealthCenterSurId });
    }

    [Fact]
    public async Task DemoData_CanBeBookedWithTheDocumentedIds_ThroughTheAvailableSlots()
    {
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);
        var tuesday = NextWeekday(DayOfWeek.Tuesday); // la cardióloga atiende martes y jueves por la mañana

        var slots = await SlotsAsync(token, DemoData.DoctorCardiologyId, DemoData.HealthCenterNorteId, tuesday);
        slots.Should().NotBeEmpty();
        var first = slots.First();

        var response = await SendAsync(HttpMethod.Post, "/appointments", token, new
        {
            patientName = "Demo",
            patientDocumentNumber = "12345678",
            doctorId = DemoData.DoctorCardiologyId,
            healthCenterId = DemoData.HealthCenterNorteId,
            specialty = 2,
            scheduledDate = tuesday.ToString("yyyy-MM-ddTHH:mm:ss"),
            startTime = first.GetProperty("startTime").GetString() + ":00",
            attentionType = 0
        });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        (await ReadJsonAsync(response)).GetProperty("doctorName").GetString().Should().Contain("Ruiz");
    }

    [Fact]
    public async Task DemoDataSeeder_IsIdempotent()
    {
        (await _api.RunDemoSeedAgainAsync()).Should().BeFalse("ya había centros de salud");
    }

    [Fact]
    public async Task DemoDataSeeder_RestoresSchedulesMissingFromAnOlderDatabase()
    {
        await _api.RemoveSchedulesOfAsync(DemoData.DoctorPediatricsId);
        (await _api.CountSchedulesOfAsync(DemoData.DoctorPediatricsId)).Should().Be(0);

        (await _api.RunDemoSeedAgainAsync()).Should().BeTrue("faltaban horarios");

        (await _api.CountSchedulesOfAsync(DemoData.DoctorPediatricsId)).Should().Be(5); // lunes a viernes
        (await _api.RunDemoSeedAgainAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task HealthCenters_AreListedWithoutAuthentication()
    {
        await NewDoctorAsync();

        var response = await SendAsync(HttpMethod.Get, "/healthcenters");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadJsonAsync(response)).GetArrayLength().Should().BeGreaterThan(0);
    }
}
