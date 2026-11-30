using System.Net;
using System.Text.Json;
using CityServicesHub.IntegrationTests;
using MedicalAppointments.Infrastructure.Data;

namespace MedicalAppointments.IntegrationTests;

/// <summary>
/// Administración del catálogo de turnos (centros de salud, médicos y horarios) y búsqueda de turnos:
/// autorización por rol, validación, reglas de negocio y que lo creado sea realmente reservable.
/// </summary>
public partial class AppointmentsApiTests
{
    private const string AdminHealthCenters = "/admin/appointments/health-centers";
    private const string AdminDoctors = "/admin/appointments/doctors";

    private static string AdminToken() => TestJwt.Create(Guid.NewGuid(), Administrator);

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}"[..20];

    private static object CenterBody(string? code = null, string name = "Centro Admin", double? latitude = -31.4, double? longitude = -64.18,
        int[]? specialties = null, string? email = "centro@example.com") => new
    {
        name,
        code = code ?? Unique("CA"),
        address = "Calle 123",
        city = "Córdoba",
        province = "Córdoba",
        phoneNumber = "351-5550000",
        email,
        latitude,
        longitude,
        specialties = specialties ?? new[] { 0 }
    };

    private static object DoctorBody(string? license = null, Guid[]? centers = null, int? duration = 30, string firstName = "Julia") => new
    {
        firstName,
        lastName = "Admin",
        licenseNumber = license ?? Unique("MP"),
        primarySpecialty = 0,
        email = "julia@example.com",
        phoneNumber = "351-5551111",
        defaultAppointmentDuration = duration,
        healthCenterIds = centers ?? Array.Empty<Guid>()
    };

    private async Task<Guid> CreateCenterAsync(object? body = null)
    {
        var response = await SendAsync(HttpMethod.Post, AdminHealthCenters, AdminToken(), body ?? CenterBody());
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> CreateDoctorAsync(Guid[]? centers = null, object? body = null)
    {
        var response = await SendAsync(HttpMethod.Post, AdminDoctors, AdminToken(), body ?? DoctorBody(centers: centers));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
    }

    private async Task<Guid> AddScheduleAsync(Guid doctorId, Guid centerId, string day, string start = "08:00:00", string end = "12:00:00")
    {
        var response = await SendAsync(HttpMethod.Post, $"{AdminDoctors}/{doctorId}/schedules", AdminToken(),
            new { healthCenterId = centerId, dayOfWeek = day, startTime = start, endTime = end });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await ReadJsonAsync(response)).GetProperty("id").GetGuid();
    }

    private async Task<JsonElement> DoctorAsync(Guid id) =>
        await ReadJsonAsync(await SendAsync(HttpMethod.Get, $"{AdminDoctors}/{id}", AdminToken()));

    // ---- autorización por rol ----

    [Fact]
    public async Task AdminCatalog_WithoutToken_IsUnauthorized()
    {
        foreach (var path in new[] { AdminHealthCenters, AdminDoctors })
            (await SendAsync(HttpMethod.Get, path)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData(Citizen)]
    [InlineData(HealthWorker)]
    public async Task AdminCatalog_AsCitizenOrHealthWorker_IsForbidden(string role)
    {
        var token = TestJwt.Create(Guid.NewGuid(), role);

        (await SendAsync(HttpMethod.Get, AdminHealthCenters, token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendAsync(HttpMethod.Post, AdminHealthCenters, token, CenterBody())).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendAsync(HttpMethod.Get, AdminDoctors, token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendAsync(HttpMethod.Post, AdminDoctors, token, DoctorBody())).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendAsync(HttpMethod.Post, $"{AdminDoctors}/{Guid.NewGuid()}/schedules", token,
            new { healthCenterId = Guid.NewGuid(), dayOfWeek = "Monday", startTime = "08:00:00", endTime = "12:00:00" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task AdminCatalog_AsSuperAdmin_IsAllowed() =>
        (await SendAsync(HttpMethod.Get, AdminHealthCenters, TestJwt.Create(Guid.NewGuid(), "SuperAdmin"))).StatusCode.Should().Be(HttpStatusCode.OK);

    // ---- centros de salud ----

    [Fact]
    public async Task HealthCenter_CanBeCreatedReadUpdatedAndKeepsItsCode()
    {
        var code = Unique("HC");
        var id = await CreateCenterAsync(CenterBody(code, name: "Centro Original", specialties: new[] { 0, 1 }));

        var created = await ReadJsonAsync(await SendAsync(HttpMethod.Get, $"{AdminHealthCenters}/{id}", AdminToken()));
        created.GetProperty("code").GetString().Should().Be(code);
        created.GetProperty("isActive").GetBoolean().Should().BeTrue();
        created.GetProperty("specialties").EnumerateArray().Select(s => s.GetString())
            .Should().BeEquivalentTo("GeneralMedicine", "Pediatrics");
        created.GetProperty("latitude").GetDouble().Should().BeApproximately(-31.4, 0.0001);

        var update = await SendAsync(HttpMethod.Put, $"{AdminHealthCenters}/{id}", AdminToken(),
            CenterBody(code: "IGNORED", name: "Centro Renombrado"));

        update.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await ReadJsonAsync(await SendAsync(HttpMethod.Get, $"{AdminHealthCenters}/{id}", AdminToken()));
        updated.GetProperty("name").GetString().Should().Be("Centro Renombrado");
        updated.GetProperty("code").GetString().Should().Be(code);
    }

    [Fact]
    public async Task HealthCenter_WithADuplicateCode_IsAConflict()
    {
        var code = Unique("DUP");
        await CreateCenterAsync(CenterBody(code));

        (await SendAsync(HttpMethod.Post, AdminHealthCenters, AdminToken(), CenterBody(code))).StatusCode
            .Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task HealthCenter_WithInvalidData_IsRejectedWithTheReasons()
    {
        var empty = await SendAsync(HttpMethod.Post, AdminHealthCenters, AdminToken(), CenterBody(name: ""));
        var badEmail = await SendAsync(HttpMethod.Post, AdminHealthCenters, AdminToken(), CenterBody(email: "no-es-email"));
        var halfLocation = await SendAsync(HttpMethod.Post, AdminHealthCenters, AdminToken(), CenterBody(latitude: -31.4, longitude: null));
        var outOfRange = await SendAsync(HttpMethod.Post, AdminHealthCenters, AdminToken(), CenterBody(latitude: 95, longitude: 10));
        var badCode = await SendAsync(HttpMethod.Post, AdminHealthCenters, AdminToken(), CenterBody("con espacios"));
        var badSpecialty = await SendAsync(HttpMethod.Post, AdminHealthCenters, AdminToken(), CenterBody(specialties: new[] { 999 }));

        foreach (var response in new[] { empty, badEmail, halfLocation, outOfRange, badCode, badSpecialty })
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await MessageAsync(empty)).Should().Contain("nombre");
        (await MessageAsync(halfLocation)).Should().Contain("juntas");
    }

    [Fact]
    public async Task HealthCenter_Unknown_IsNotFound()
    {
        (await SendAsync(HttpMethod.Get, $"{AdminHealthCenters}/{Guid.NewGuid()}", AdminToken())).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await SendAsync(HttpMethod.Put, $"{AdminHealthCenters}/{Guid.NewGuid()}", AdminToken(), CenterBody())).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await SendAsync(HttpMethod.Post, $"{AdminHealthCenters}/{Guid.NewGuid()}/deactivate", AdminToken())).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task HealthCenter_Deactivated_DisappearsFromThePublicListAndCannotBeBooked_UntilReactivated()
    {
        var centerId = await CreateCenterAsync();
        var doctorId = await CreateDoctorAsync(new[] { centerId });
        await AddScheduleAsync(doctorId, centerId, "Monday", "08:00:00", "12:00:00");
        var monday = NextWeekday(DayOfWeek.Monday);
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);

        (await SendAsync(HttpMethod.Post, $"{AdminHealthCenters}/{centerId}/deactivate", AdminToken())).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var publicList = await ReadJsonAsync(await SendAsync(HttpMethod.Get, "/healthcenters"));
        publicList.EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).Should().NotContain(centerId);
        var blocked = await BookDemoAsync(token, doctorId, centerId, 0, monday, "09:00:00");
        blocked.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await MessageAsync(blocked)).Should().Contain("centro de salud no está disponible");

        (await SendAsync(HttpMethod.Post, $"{AdminHealthCenters}/{centerId}/activate", AdminToken())).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await BookDemoAsync(token, doctorId, centerId, 0, monday, "09:00:00")).StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task HealthCenter_SpecialtiesCanBeAddedAndRemoved_AndAreKept()
    {
        var id = await CreateCenterAsync(CenterBody(specialties: new[] { 0 }));

        (await SendAsync(HttpMethod.Put, $"{AdminHealthCenters}/{id}/specialties/2", AdminToken())).StatusCode.Should().Be(HttpStatusCode.OK);
        (await SendAsync(HttpMethod.Put, $"{AdminHealthCenters}/{id}/specialties/2", AdminToken())).StatusCode.Should().Be(HttpStatusCode.OK); // idempotente
        (await SendAsync(HttpMethod.Delete, $"{AdminHealthCenters}/{id}/specialties/0", AdminToken())).StatusCode.Should().Be(HttpStatusCode.OK);

        var center = await ReadJsonAsync(await SendAsync(HttpMethod.Get, $"{AdminHealthCenters}/{id}", AdminToken()));
        center.GetProperty("specialties").EnumerateArray().Select(s => s.GetString()).Should().Equal("Cardiology");
    }

    [Fact]
    public async Task HealthCenters_List_IncludesInactiveOnes()
    {
        var id = await CreateCenterAsync();
        await SendAsync(HttpMethod.Post, $"{AdminHealthCenters}/{id}/deactivate", AdminToken());

        var all = await ReadJsonAsync(await SendAsync(HttpMethod.Get, AdminHealthCenters, AdminToken()));

        all.EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == id).GetProperty("isActive").GetBoolean().Should().BeFalse();
    }

    // ---- médicos ----

    [Fact]
    public async Task Doctor_CanBeCreatedWithCentersAndRead()
    {
        var center = await CreateCenterAsync();
        var license = Unique("MP");

        var id = await CreateDoctorAsync(body: DoctorBody(license, new[] { center }, duration: 40));

        var doctor = await DoctorAsync(id);
        doctor.GetProperty("licenseNumber").GetString().Should().Be(license);
        doctor.GetProperty("defaultAppointmentDuration").GetInt32().Should().Be(40);
        doctor.GetProperty("healthCenterIds").EnumerateArray().Select(x => x.GetGuid()).Should().Equal(center);
        doctor.GetProperty("isActive").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Doctor_WithADuplicateLicense_IsAConflict_AndUnknownCenterIsNotFound()
    {
        var license = Unique("MP");
        await CreateDoctorAsync(body: DoctorBody(license));

        (await SendAsync(HttpMethod.Post, AdminDoctors, AdminToken(), DoctorBody(license))).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await SendAsync(HttpMethod.Post, AdminDoctors, AdminToken(), DoctorBody(centers: new[] { Guid.NewGuid() }))).StatusCode
            .Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Doctor_WithInvalidData_IsRejected()
    {
        foreach (var body in new object[]
                 {
                     DoctorBody(firstName: ""),
                     DoctorBody(duration: 2),
                     DoctorBody(duration: 500),
                     new { firstName = "A", lastName = "B", licenseNumber = "X", primarySpecialty = 999 },
                     new { firstName = "A", lastName = "B", licenseNumber = "X", primarySpecialty = 0, email = "no-es-email" }
                 })
            (await SendAsync(HttpMethod.Post, AdminDoctors, AdminToken(), body)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Doctor_CanBeUpdated_ButNotToAnotherDoctorsLicense()
    {
        var other = Unique("MP");
        await CreateDoctorAsync(body: DoctorBody(other));
        var id = await CreateDoctorAsync();

        var ok = await SendAsync(HttpMethod.Put, $"{AdminDoctors}/{id}", AdminToken(),
            new { firstName = "Nuevo", lastName = "Nombre", licenseNumber = Unique("MP"), primarySpecialty = 1, email = "n@example.com", phoneNumber = "1", defaultAppointmentDuration = 45 });
        var clash = await SendAsync(HttpMethod.Put, $"{AdminDoctors}/{id}", AdminToken(),
            new { firstName = "X", lastName = "Y", licenseNumber = other, primarySpecialty = 0, defaultAppointmentDuration = 30 });

        ok.StatusCode.Should().Be(HttpStatusCode.OK);
        clash.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var doctor = await DoctorAsync(id);
        doctor.GetProperty("firstName").GetString().Should().Be("Nuevo");
        doctor.GetProperty("primarySpecialty").GetString().Should().Be("Pediatrics");
        doctor.GetProperty("defaultAppointmentDuration").GetInt32().Should().Be(45);
    }

    [Fact]
    public async Task Doctor_Deactivated_IsHiddenFromThePublicListAndCannotBeBooked()
    {
        var center = await CreateCenterAsync();
        var id = await CreateDoctorAsync(new[] { center });
        await AddScheduleAsync(id, center, "Monday");
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);

        (await SendAsync(HttpMethod.Post, $"{AdminDoctors}/{id}/deactivate", AdminToken())).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await ReadJsonAsync(await SendAsync(HttpMethod.Get, $"/doctors?healthCenterId={center}", token))).GetArrayLength().Should().Be(0);
        (await BookDemoAsync(token, id, center, 0, NextWeekday(DayOfWeek.Monday), "09:00:00")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await SlotsAsync(token, id, center, NextWeekday(DayOfWeek.Monday))).Should().BeEmpty();
        (await DoctorAsync(id)).GetProperty("isActive").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Doctor_SecondarySpecialty_MakesThatSpecialtyBookable()
    {
        var center = await CreateCenterAsync(CenterBody(specialties: Array.Empty<int>()));
        var id = await CreateDoctorAsync(new[] { center });
        await AddScheduleAsync(id, center, "Monday");
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);
        var monday = NextWeekday(DayOfWeek.Monday);

        (await BookDemoAsync(token, id, center, 1, monday, "09:00:00")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await SendAsync(HttpMethod.Put, $"{AdminDoctors}/{id}/specialties/1", AdminToken())).StatusCode.Should().Be(HttpStatusCode.OK);

        (await BookDemoAsync(token, id, center, 1, monday, "09:00:00")).StatusCode.Should().Be(HttpStatusCode.Created);
        (await DoctorAsync(id)).GetProperty("secondarySpecialties").EnumerateArray().Select(s => s.GetString()).Should().Equal("Pediatrics");
    }

    [Fact]
    public async Task Doctor_AssignedToACenter_AndRemovedFromIt_LosesItsSchedules()
    {
        var center = await CreateCenterAsync();
        var id = await CreateDoctorAsync();
        (await SendAsync(HttpMethod.Put, $"{AdminDoctors}/{id}/health-centers/{center}", AdminToken())).StatusCode.Should().Be(HttpStatusCode.OK);
        await AddScheduleAsync(id, center, "Tuesday");
        (await DoctorAsync(id)).GetProperty("schedules").GetArrayLength().Should().Be(1);

        var removed = await SendAsync(HttpMethod.Delete, $"{AdminDoctors}/{id}/health-centers/{center}", AdminToken());

        removed.StatusCode.Should().Be(HttpStatusCode.OK);
        var doctor = await DoctorAsync(id);
        doctor.GetProperty("healthCenterIds").GetArrayLength().Should().Be(0);
        doctor.GetProperty("schedules").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Doctor_CannotBeRemovedFromACenterWhereTheyHaveUpcomingAppointments()
    {
        var center = await CreateCenterAsync();
        var id = await CreateDoctorAsync(new[] { center });
        await AddScheduleAsync(id, center, "Monday");
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);
        var booked = await BookDemoAsync(token, id, center, 0, NextWeekday(DayOfWeek.Monday), "09:00:00");
        var appointmentId = (await ReadJsonAsync(booked)).GetProperty("id").GetGuid();

        var blocked = await SendAsync(HttpMethod.Delete, $"{AdminDoctors}/{id}/health-centers/{center}", AdminToken());

        blocked.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await MessageAsync(blocked)).Should().Contain("turnos pendientes");

        // Una vez cancelado el turno, ya se puede quitar
        await SendAsync(HttpMethod.Post, $"/appointments/{appointmentId}/cancel", token, new { reason = "x" });
        (await SendAsync(HttpMethod.Delete, $"{AdminDoctors}/{id}/health-centers/{center}", AdminToken())).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Doctors_List_FiltersAndCanHideInactive()
    {
        var center = await CreateCenterAsync();
        var active = await CreateDoctorAsync(new[] { center });
        var inactive = await CreateDoctorAsync(new[] { center });
        await SendAsync(HttpMethod.Post, $"{AdminDoctors}/{inactive}/deactivate", AdminToken());

        var withInactive = await ReadJsonAsync(await SendAsync(HttpMethod.Get, $"{AdminDoctors}?healthCenterId={center}", AdminToken()));
        var onlyActive = await ReadJsonAsync(await SendAsync(HttpMethod.Get, $"{AdminDoctors}?healthCenterId={center}&includeInactive=false", AdminToken()));

        withInactive.EnumerateArray().Select(d => d.GetProperty("id").GetGuid()).Should().BeEquivalentTo(new[] { active, inactive });
        onlyActive.EnumerateArray().Select(d => d.GetProperty("id").GetGuid()).Should().Equal(active);
    }

    [Fact]
    public async Task Doctor_Unknown_IsNotFoundInEveryDoctorEndpoint()
    {
        var id = Guid.NewGuid();

        (await SendAsync(HttpMethod.Get, $"{AdminDoctors}/{id}", AdminToken())).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await SendAsync(HttpMethod.Post, $"{AdminDoctors}/{id}/activate", AdminToken())).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await SendAsync(HttpMethod.Put, $"{AdminDoctors}/{id}/health-centers/{Guid.NewGuid()}", AdminToken())).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await SendAsync(HttpMethod.Put, $"{AdminDoctors}/{id}/specialties/1", AdminToken())).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await SendAsync(HttpMethod.Delete, $"{AdminDoctors}/{id}/schedules/{Guid.NewGuid()}", AdminToken())).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ---- horarios ----

    [Fact]
    public async Task Schedule_AddedByAnAdministrator_ProducesSlotsAndTheDoctorBecomesBookable()
    {
        // El recorrido completo del catálogo: centro -> médico -> horario -> el paciente ve franjas y reserva.
        var center = await CreateCenterAsync();
        var doctor = await CreateDoctorAsync(new[] { center }, DoctorBody(centers: new[] { center }, duration: 30));
        await AddScheduleAsync(doctor, center, "Wednesday", "09:00:00", "11:00:00");
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);
        var wednesday = NextWeekday(DayOfWeek.Wednesday);

        var slots = await SlotsAsync(token, doctor, center, wednesday);
        slots.Select(s => s.GetProperty("startTime").GetString()).Should().Equal("09:00", "09:30", "10:00", "10:30");

        (await BookDemoAsync(token, doctor, center, 0, wednesday, "10:00:00")).StatusCode.Should().Be(HttpStatusCode.Created);
        (await SlotsAsync(token, doctor, center, wednesday)).Select(s => s.GetProperty("startTime").GetString())
            .Should().Equal("09:00", "09:30", "10:30");
    }

    [Fact]
    public async Task Schedule_AcceptsTheDayAsANameOrANumber()
    {
        var center = await CreateCenterAsync();
        var doctor = await CreateDoctorAsync(new[] { center });

        var byNumber = await SendAsync(HttpMethod.Post, $"{AdminDoctors}/{doctor}/schedules", AdminToken(),
            new { healthCenterId = center, dayOfWeek = 5, startTime = "08:00:00", endTime = "12:00:00" });

        byNumber.StatusCode.Should().Be(HttpStatusCode.Created);
        (await ReadJsonAsync(byNumber)).GetProperty("dayOfWeek").GetString().Should().Be("Friday");
    }

    [Fact]
    public async Task Schedule_OverlappingAnotherOne_IsAConflict_ButAdjacentIsAllowed()
    {
        var center = await CreateCenterAsync();
        var doctor = await CreateDoctorAsync(new[] { center });
        await AddScheduleAsync(doctor, center, "Monday", "08:00:00", "12:00:00");

        var overlapping = await SendAsync(HttpMethod.Post, $"{AdminDoctors}/{doctor}/schedules", AdminToken(),
            new { healthCenterId = center, dayOfWeek = "Monday", startTime = "11:00:00", endTime = "14:00:00" });
        var adjacent = await SendAsync(HttpMethod.Post, $"{AdminDoctors}/{doctor}/schedules", AdminToken(),
            new { healthCenterId = center, dayOfWeek = "Monday", startTime = "12:00:00", endTime = "14:00:00" });
        var otherDay = await SendAsync(HttpMethod.Post, $"{AdminDoctors}/{doctor}/schedules", AdminToken(),
            new { healthCenterId = center, dayOfWeek = "Tuesday", startTime = "08:00:00", endTime = "12:00:00" });

        overlapping.StatusCode.Should().Be(HttpStatusCode.Conflict);
        adjacent.StatusCode.Should().Be(HttpStatusCode.Created);
        otherDay.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Schedule_WithInvalidData_IsRejected()
    {
        var center = await CreateCenterAsync();
        var elsewhere = await CreateCenterAsync();
        var doctor = await CreateDoctorAsync(new[] { center }, DoctorBody(centers: new[] { center }, duration: 30));
        string Path() => $"{AdminDoctors}/{doctor}/schedules";

        var endBeforeStart = await SendAsync(HttpMethod.Post, Path(), AdminToken(),
            new { healthCenterId = center, dayOfWeek = "Monday", startTime = "12:00:00", endTime = "08:00:00" });
        var tooShort = await SendAsync(HttpMethod.Post, Path(), AdminToken(),
            new { healthCenterId = center, dayOfWeek = "Monday", startTime = "08:00:00", endTime = "08:20:00" });
        var notAtCenter = await SendAsync(HttpMethod.Post, Path(), AdminToken(),
            new { healthCenterId = elsewhere, dayOfWeek = "Monday", startTime = "08:00:00", endTime = "12:00:00" });
        var badMax = await SendAsync(HttpMethod.Post, Path(), AdminToken(),
            new { healthCenterId = center, dayOfWeek = "Monday", startTime = "08:00:00", endTime = "12:00:00", maxAppointmentsPerSlot = 0 });

        endBeforeStart.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        tooShort.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await MessageAsync(tooShort)).Should().Contain("más corto");
        notAtCenter.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await MessageAsync(notAtCenter)).Should().Contain("no está asignado");
        badMax.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Schedule_WithUpcomingAppointments_CannotBeRemovedOrDeactivated_UntilTheyAreCancelled()
    {
        var center = await CreateCenterAsync();
        var doctor = await CreateDoctorAsync(new[] { center });
        var schedule = await AddScheduleAsync(doctor, center, "Monday");
        var token = TestJwt.Create(Guid.NewGuid(), Citizen);
        var appointment = (await ReadJsonAsync(await BookDemoAsync(token, doctor, center, 0, NextWeekday(DayOfWeek.Monday), "09:00:00")))
            .GetProperty("id").GetGuid();

        (await SendAsync(HttpMethod.Delete, $"{AdminDoctors}/{doctor}/schedules/{schedule}", AdminToken())).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await SendAsync(HttpMethod.Post, $"{AdminDoctors}/{doctor}/schedules/{schedule}/deactivate", AdminToken())).StatusCode.Should().Be(HttpStatusCode.Conflict);

        await SendAsync(HttpMethod.Post, $"/appointments/{appointment}/cancel", token, new { reason = "x" });

        (await SendAsync(HttpMethod.Post, $"{AdminDoctors}/{doctor}/schedules/{schedule}/deactivate", AdminToken())).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await SlotsAsync(token, doctor, center, NextWeekday(DayOfWeek.Monday))).Should().BeEmpty("el horario está desactivado");
        (await SendAsync(HttpMethod.Post, $"{AdminDoctors}/{doctor}/schedules/{schedule}/activate", AdminToken())).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await SlotsAsync(token, doctor, center, NextWeekday(DayOfWeek.Monday))).Should().NotBeEmpty();
        (await SendAsync(HttpMethod.Delete, $"{AdminDoctors}/{doctor}/schedules/{schedule}", AdminToken())).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DoctorAsync(doctor)).GetProperty("schedules").GetArrayLength().Should().Be(0);
    }

    // ---- búsqueda de turnos ----

    [Fact]
    public async Task Search_RequiresStaff_AndPaginatesAndFilters()
    {
        var (doctor, center) = await NewDoctorAsync();
        var patient = Guid.NewGuid();
        var patientToken = TestJwt.Create(patient, Citizen);
        var first = await CreateAppointmentAsync(patientToken, doctor, center, "09:00:00");
        await CreateAppointmentAsync(patientToken, doctor, center, "10:00:00");
        var third = await CreateAppointmentAsync(patientToken, doctor, center, "11:00:00");
        await SendAsync(HttpMethod.Post, $"/appointments/{third}/cancel", patientToken, new { reason = "x" });
        var staff = TestJwt.Create(Guid.NewGuid(), HealthWorker);

        (await SendAsync(HttpMethod.Get, AdminPath, patientToken)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendAsync(HttpMethod.Get, AdminPath)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var all = await ReadJsonAsync(await SendAsync(HttpMethod.Get, $"{AdminPath}?doctorId={doctor}&pageSize=2", staff));
        all.GetProperty("totalCount").GetInt32().Should().Be(3);
        all.GetProperty("totalPages").GetInt32().Should().Be(2);
        all.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("startTime").GetString()).Should().Equal("09:00", "10:00");

        var page2 = await ReadJsonAsync(await SendAsync(HttpMethod.Get, $"{AdminPath}?doctorId={doctor}&pageSize=2&page=2", staff));
        page2.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("startTime").GetString()).Should().Equal("11:00");

        var cancelled = await ReadJsonAsync(await SendAsync(HttpMethod.Get, $"{AdminPath}?doctorId={doctor}&status=Cancelled", staff));
        cancelled.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).Should().Equal(third);

        var byPatient = await ReadJsonAsync(await SendAsync(HttpMethod.Get, $"{AdminPath}?patientId={patient}&doctorId={doctor}", staff));
        byPatient.GetProperty("totalCount").GetInt32().Should().Be(3);
        byPatient.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).Should().Contain(first);
    }

    [Fact]
    public async Task Search_ByDateRange_AndWithAnInvalidRange_IsRejected()
    {
        var (doctor, center) = await NewDoctorAsync();
        await CreateAppointmentAsync(TestJwt.Create(Guid.NewGuid(), Citizen), doctor, center);
        var staff = TestJwt.Create(Guid.NewGuid(), Administrator);
        var date = DateTime.Today.AddDays(5);

        var inside = await ReadJsonAsync(await SendAsync(HttpMethod.Get,
            $"{AdminPath}?doctorId={doctor}&from={date:yyyy-MM-dd}&to={date:yyyy-MM-dd}", staff));
        var outside = await ReadJsonAsync(await SendAsync(HttpMethod.Get,
            $"{AdminPath}?doctorId={doctor}&from={date.AddDays(1):yyyy-MM-dd}&to={date.AddDays(3):yyyy-MM-dd}", staff));
        var inverted = await SendAsync(HttpMethod.Get, $"{AdminPath}?from={date.AddDays(3):yyyy-MM-dd}&to={date:yyyy-MM-dd}", staff);

        inside.GetProperty("totalCount").GetInt32().Should().Be(1);
        outside.GetProperty("totalCount").GetInt32().Should().Be(0);
        inverted.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
