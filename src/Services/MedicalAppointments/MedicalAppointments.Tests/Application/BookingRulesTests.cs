using CityServicesHub.BuildingBlocks.Common.Application;
using MedicalAppointments.Application.Booking;
using MedicalAppointments.Domain.Entities;
using MedicalAppointments.Domain.Enums;
using MedicalAppointments.Domain.ValueObjects;

namespace MedicalAppointments.Tests.Application;

/// <summary>
/// Reglas para poder reservar un turno y cálculo de franjas libres. Son funciones puras: reciben la
/// hora "actual" como parámetro, así que los resultados no dependen del reloj.
/// </summary>
public class BookingRulesTests
{
    // Lunes 2030-01-07, 08:00 hora local. Los turnos de las pruebas son posteriores.
    private static readonly DateTime Now = new(2030, 1, 7, 8, 0, 0);
    private static readonly DateTime NextMonday = new(2030, 1, 14);   // lunes
    private static readonly DateTime NextSunday = new(2030, 1, 13);   // domingo

    private readonly HealthCenter _center = HealthCenter.Create("Centro 1", "C1", "Calle 1", "Córdoba", "Córdoba");
    private readonly Doctor _doctor;

    public BookingRulesTests()
    {
        _doctor = Doctor.Create("Ana", "García", "MP-1", MedicalSpecialty.GeneralMedicine);
        _doctor.SetDefaultAppointmentDuration(30);
        _doctor.AssignToHealthCenter(_center.Id);
        _doctor.AddSchedule(new DoctorSchedule(_doctor.Id, _center.Id, DayOfWeek.Monday, TimeSlot.Create(9, 0, 12, 0)));
    }

    private Error? Validate(
        DateTime? date = null, string start = "10:00", int duration = 30,
        MedicalSpecialty specialty = MedicalSpecialty.GeneralMedicine, DateTime? now = null) =>
        BookingRules.Validate(_doctor, _center, specialty, date ?? NextMonday, TimeOnly.Parse(start), duration, now ?? Now);

    [Fact]
    public void ASlotInsideTheSchedule_IsAccepted() => Validate().Should().BeNull();

    [Theory]
    [InlineData("09:00")]
    [InlineData("11:30")]
    public void TheFirstAndLastSlotsOfTheSchedule_AreAccepted(string start) => Validate(start: start).Should().BeNull();

    [Fact]
    public void AnInactiveDoctor_CannotBeBooked()
    {
        _doctor.Deactivate();

        Validate().Should().Be(BookingRules.DoctorInactive);
    }

    [Fact]
    public void AnInactiveHealthCenter_CannotBeBooked()
    {
        _center.Deactivate();

        Validate().Should().Be(BookingRules.HealthCenterInactive);
    }

    [Fact]
    public void ADoctorWhoDoesNotWorkAtTheCenter_CannotBeBooked()
    {
        _doctor.RemoveFromHealthCenter(_center.Id);

        Validate().Should().Be(BookingRules.DoctorNotAtHealthCenter);
    }

    [Fact]
    public void ASpecialtyTheDoctorDoesNotHandle_IsRejected() =>
        Validate(specialty: MedicalSpecialty.Cardiology).Should().Be(BookingRules.SpecialtyNotHandledByDoctor);

    [Fact]
    public void ASecondarySpecialtyOfTheDoctor_IsAccepted()
    {
        _doctor.AddSecondarySpecialty(MedicalSpecialty.Pediatrics);

        Validate(specialty: MedicalSpecialty.Pediatrics).Should().BeNull();
    }

    [Fact]
    public void ASpecialtyTheCenterDoesNotOffer_IsRejected_WhenTheCenterDeclaresItsSpecialties()
    {
        _center.AddSpecialty(MedicalSpecialty.Cardiology); // el centro declara solo cardiología

        Validate().Should().Be(BookingRules.SpecialtyNotOfferedByCenter);
    }

    [Fact]
    public void ACenterWithoutDeclaredSpecialties_AcceptsAnySpecialtyTheDoctorHandles() =>
        Validate().Should().BeNull();

    [Fact]
    public void ATimeInThePast_IsRejected() =>
        Validate(now: new DateTime(2030, 1, 14, 10, 30, 0)).Should().Be(BookingRules.InThePast);

    [Fact]
    public void TheCurrentInstant_IsRejected() =>
        Validate(now: new DateTime(2030, 1, 14, 10, 0, 0)).Should().Be(BookingRules.InThePast);

    [Fact]
    public void ALaterTimeToday_IsAccepted() =>
        Validate(now: new DateTime(2030, 1, 14, 9, 30, 0)).Should().BeNull();

    [Fact]
    public void ADateBeyondTheBookingHorizon_IsRejected() =>
        Validate(date: Now.Date.AddDays(BookingRules.MaxAdvanceDays + 7 - (int)Now.Date.AddDays(BookingRules.MaxAdvanceDays + 7).DayOfWeek + 1))
            .Should().Be(BookingRules.TooFarAhead);

    [Fact]
    public void ADayWithoutSchedule_IsRejected() =>
        Validate(date: NextSunday).Should().Be(BookingRules.OutsideSchedule);

    [Theory]
    [InlineData("08:30")] // antes de abrir
    [InlineData("12:00")] // justo al cierre
    [InlineData("14:00")] // fuera del horario
    public void ATimeOutsideTheSchedule_IsRejected(string start) =>
        Validate(start: start).Should().Be(BookingRules.OutsideSchedule);

    [Fact]
    public void ATurnThatWouldEndAfterClosing_IsRejected() =>
        Validate(start: "11:30", duration: 60).Should().Be(BookingRules.OutsideSchedule);

    [Fact]
    public void ADeactivatedSchedule_DoesNotCount()
    {
        _doctor.Schedules.Single().Deactivate();

        Validate().Should().Be(BookingRules.OutsideSchedule);
    }

    [Fact]
    public void AScheduleAtAnotherCenter_DoesNotCount()
    {
        var other = HealthCenter.Create("Centro 2", "C2", "Calle 2", "Córdoba", "Córdoba");
        _doctor.AssignToHealthCenter(other.Id);

        BookingRules.Validate(_doctor, other, MedicalSpecialty.GeneralMedicine, NextMonday, new TimeOnly(10, 0), 30, Now)
            .Should().Be(BookingRules.OutsideSchedule);
    }

    [Theory]
    [InlineData("09:10")]
    [InlineData("10:45")]
    public void AStartThatIsNotOnTheSlotGrid_IsRejected(string start) =>
        Validate(start: start).Should().Be(BookingRules.NotOnSlotGrid);

    // ---- franjas libres ----

    private IReadOnlyList<(TimeOnly Start, TimeOnly End)> Slots(DateTime date, IEnumerable<Appointment>? appointments = null, DateTime? now = null) =>
        AvailableSlotsCalculator.Calculate(_doctor, _center.Id, date, appointments ?? Array.Empty<Appointment>(), now ?? Now);

    private Appointment Booked(string start, int minutes = 30, bool cancelled = false)
    {
        var appointment = Appointment.Create(
            Guid.NewGuid(), "P", "123", _doctor.Id, "Dr", MedicalSpecialty.GeneralMedicine, _center.Id, "C",
            NextMonday, TimeOnly.Parse(start), minutes);
        if (cancelled)
            appointment.Cancel("x");
        return appointment;
    }

    [Fact]
    public void SlotsAreTheScheduleCutIntoTheDoctorsStandardDuration() =>
        Slots(NextMonday).Select(s => s.Start.ToString("HH:mm")).Should().Equal("09:00", "09:30", "10:00", "10:30", "11:00", "11:30");

    [Fact]
    public void ASlotEndsOneDurationAfterItsStart() =>
        Slots(NextMonday).First().End.Should().Be(new TimeOnly(9, 30));

    [Fact]
    public void ADayWithoutSchedule_HasNoSlots() => Slots(NextSunday).Should().BeEmpty();

    [Fact]
    public void BookedSlots_AreRemoved() =>
        Slots(NextMonday, new[] { Booked("10:00") }).Select(s => s.Start.ToString("HH:mm"))
            .Should().Equal("09:00", "09:30", "10:30", "11:00", "11:30");

    [Fact]
    public void ACancelledAppointment_FreesItsSlot() =>
        Slots(NextMonday, new[] { Booked("10:00", cancelled: true) }).Should().Contain(s => s.Start == new TimeOnly(10, 0));

    [Fact]
    public void ALongerAppointment_RemovesEverySlotItOverlaps() =>
        Slots(NextMonday, new[] { Booked("09:30", minutes: 60) }).Select(s => s.Start.ToString("HH:mm"))
            .Should().Equal("09:00", "10:30", "11:00", "11:30"); // el turno 09:30-10:30 ocupa dos franjas

    [Fact]
    public void SlotsThatAlreadyStartedToday_AreRemoved() =>
        Slots(NextMonday, now: new DateTime(2030, 1, 14, 10, 0, 0)).Select(s => s.Start.ToString("HH:mm"))
            .Should().Equal("10:30", "11:00", "11:30");

    [Fact]
    public void ADurationThatDoesNotDivideTheScheduleEvenly_DropsTheIncompleteSlot()
    {
        _doctor.SetDefaultAppointmentDuration(50); // 09:00-12:00 = 180 min -> 3 slots de 50 (150), el resto no cabe

        Slots(NextMonday).Select(s => s.Start.ToString("HH:mm")).Should().Equal("09:00", "09:50", "10:40");
    }

    [Fact]
    public void ABookedSlotAndADeactivatedSchedule_LeaveNothingToOffer()
    {
        _doctor.Schedules.Single().Deactivate();

        Slots(NextMonday).Should().BeEmpty();
    }

    // ---- reloj ----

    [Fact]
    public void TheClock_ConvertsUtcToTheConfiguredZone()
    {
        var utc = new DateTimeOffset(2030, 1, 14, 2, 0, 0, TimeSpan.Zero);
        var clock = new BookingClock(new FixedTimeProvider(utc), TimeZoneInfo.CreateCustomTimeZone("UTC-3", TimeSpan.FromHours(-3), "UTC-3", "UTC-3"));

        clock.LocalNow.Should().Be(new DateTime(2030, 1, 13, 23, 0, 0));
        clock.Today.Should().Be(new DateTime(2030, 1, 13));
    }

    [Fact]
    public void AnUnknownTimeZone_FallsBackToUtc() =>
        BookingClock.ResolveTimeZone("Nowhere/Invalid").Should().Be(TimeZoneInfo.Utc);
}

internal sealed class FixedTimeProvider : TimeProvider
{
    private readonly DateTimeOffset _utcNow;

    public FixedTimeProvider(DateTimeOffset utcNow) => _utcNow = utcNow;

    public override DateTimeOffset GetUtcNow() => _utcNow;
}
