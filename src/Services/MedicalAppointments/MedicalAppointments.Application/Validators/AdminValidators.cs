using FluentValidation;
using MedicalAppointments.Application.Admin;

namespace MedicalAppointments.Application.Validators;

/// <summary>Reglas comunes de los datos de un centro de salud (los largos coinciden con la base).</summary>
internal static class HealthCenterRules
{
    public static void Apply<T>(
        AbstractValidator<T> validator,
        Func<T, string> name, Func<T, string> address, Func<T, string> city, Func<T, string> province,
        Func<T, string?> phone, Func<T, string?> email, Func<T, double?> latitude, Func<T, double?> longitude)
    {
        validator.RuleFor(x => name(x)).NotEmpty().WithMessage("El nombre es requerido.")
            .MaximumLength(200).WithMessage("El nombre no puede exceder los 200 caracteres.");
        validator.RuleFor(x => address(x)).NotEmpty().WithMessage("La dirección es requerida.")
            .MaximumLength(500).WithMessage("La dirección no puede exceder los 500 caracteres.");
        validator.RuleFor(x => city(x)).NotEmpty().WithMessage("La ciudad es requerida.")
            .MaximumLength(100).WithMessage("La ciudad no puede exceder los 100 caracteres.");
        validator.RuleFor(x => province(x)).NotEmpty().WithMessage("La provincia es requerida.")
            .MaximumLength(100).WithMessage("La provincia no puede exceder los 100 caracteres.");
        validator.RuleFor(x => phone(x)).MaximumLength(50).WithMessage("El teléfono no puede exceder los 50 caracteres.");
        validator.RuleFor(x => email(x)).EmailAddress().WithMessage("El formato del email no es válido.")
            .MaximumLength(256).WithMessage("El email no puede exceder los 256 caracteres.")
            .When(x => !string.IsNullOrEmpty(email(x)));
        validator.RuleFor(x => latitude(x)!.Value).InclusiveBetween(-90, 90).WithMessage("La latitud debe estar entre -90 y 90.")
            .When(x => latitude(x).HasValue);
        validator.RuleFor(x => longitude(x)!.Value).InclusiveBetween(-180, 180).WithMessage("La longitud debe estar entre -180 y 180.")
            .When(x => longitude(x).HasValue);
        validator.RuleFor(x => x).Must(x => latitude(x).HasValue == longitude(x).HasValue)
            .WithMessage("La latitud y la longitud se informan juntas.");
    }
}

public class CreateHealthCenterCommandValidator : AbstractValidator<CreateHealthCenterCommand>
{
    public CreateHealthCenterCommandValidator()
    {
        HealthCenterRules.Apply(this, x => x.Name, x => x.Address, x => x.City, x => x.Province,
            x => x.PhoneNumber, x => x.Email, x => x.Latitude, x => x.Longitude);

        RuleFor(x => x.Code).NotEmpty().WithMessage("El código es requerido.")
            .MaximumLength(50).WithMessage("El código no puede exceder los 50 caracteres.")
            .Matches(@"^[A-Za-z0-9._-]+$").WithMessage("El código solo admite letras, números, punto, guion y guion bajo.");

        RuleForEach(x => x.Specialties).IsInEnum().WithMessage("Alguna especialidad no es válida.");
    }
}

public class UpdateHealthCenterCommandValidator : AbstractValidator<UpdateHealthCenterCommand>
{
    public UpdateHealthCenterCommandValidator()
    {
        HealthCenterRules.Apply(this, x => x.Name, x => x.Address, x => x.City, x => x.Province,
            x => x.PhoneNumber, x => x.Email, x => x.Latitude, x => x.Longitude);
    }
}

public class ChangeHealthCenterSpecialtyCommandValidator : AbstractValidator<ChangeHealthCenterSpecialtyCommand>
{
    public ChangeHealthCenterSpecialtyCommandValidator()
    {
        RuleFor(x => x.Specialty).IsInEnum().WithMessage("La especialidad no es válida.");
    }
}

/// <summary>Reglas comunes de los datos de un médico.</summary>
internal static class DoctorRules
{
    public const int MinDurationMinutes = 5;
    public const int MaxDurationMinutes = 120;

    public static void Apply<T>(
        AbstractValidator<T> validator,
        Func<T, string> firstName, Func<T, string> lastName, Func<T, string> license,
        Func<T, MedicalAppointments.Domain.Enums.MedicalSpecialty> specialty,
        Func<T, string?> email, Func<T, string?> phone)
    {
        validator.RuleFor(x => firstName(x)).NotEmpty().WithMessage("El nombre es requerido.")
            .MaximumLength(100).WithMessage("El nombre no puede exceder los 100 caracteres.");
        validator.RuleFor(x => lastName(x)).NotEmpty().WithMessage("El apellido es requerido.")
            .MaximumLength(100).WithMessage("El apellido no puede exceder los 100 caracteres.");
        validator.RuleFor(x => license(x)).NotEmpty().WithMessage("La matrícula es requerida.")
            .MaximumLength(50).WithMessage("La matrícula no puede exceder los 50 caracteres.");
        validator.RuleFor(x => specialty(x)).IsInEnum().WithMessage("La especialidad no es válida.");
        validator.RuleFor(x => email(x)).EmailAddress().WithMessage("El formato del email no es válido.")
            .MaximumLength(256).WithMessage("El email no puede exceder los 256 caracteres.")
            .When(x => !string.IsNullOrEmpty(email(x)));
        validator.RuleFor(x => phone(x)).MaximumLength(50).WithMessage("El teléfono no puede exceder los 50 caracteres.");
    }
}

public class CreateDoctorCommandValidator : AbstractValidator<CreateDoctorCommand>
{
    public CreateDoctorCommandValidator()
    {
        DoctorRules.Apply(this, x => x.FirstName, x => x.LastName, x => x.LicenseNumber, x => x.PrimarySpecialty, x => x.Email, x => x.PhoneNumber);

        RuleFor(x => x.DefaultAppointmentDuration!.Value)
            .InclusiveBetween(DoctorRules.MinDurationMinutes, DoctorRules.MaxDurationMinutes)
            .WithMessage($"La duración del turno debe estar entre {DoctorRules.MinDurationMinutes} y {DoctorRules.MaxDurationMinutes} minutos.")
            .When(x => x.DefaultAppointmentDuration.HasValue);
    }
}

public class UpdateDoctorCommandValidator : AbstractValidator<UpdateDoctorCommand>
{
    public UpdateDoctorCommandValidator()
    {
        DoctorRules.Apply(this, x => x.FirstName, x => x.LastName, x => x.LicenseNumber, x => x.PrimarySpecialty, x => x.Email, x => x.PhoneNumber);

        RuleFor(x => x.DefaultAppointmentDuration)
            .InclusiveBetween(DoctorRules.MinDurationMinutes, DoctorRules.MaxDurationMinutes)
            .WithMessage($"La duración del turno debe estar entre {DoctorRules.MinDurationMinutes} y {DoctorRules.MaxDurationMinutes} minutos.");
    }
}

public class ChangeDoctorSpecialtyCommandValidator : AbstractValidator<ChangeDoctorSpecialtyCommand>
{
    public ChangeDoctorSpecialtyCommandValidator()
    {
        RuleFor(x => x.Specialty).IsInEnum().WithMessage("La especialidad no es válida.");
    }
}

public class AddDoctorScheduleCommandValidator : AbstractValidator<AddDoctorScheduleCommand>
{
    public AddDoctorScheduleCommandValidator()
    {
        RuleFor(x => x.DayOfWeek).IsInEnum().WithMessage("El día de la semana no es válido.");
        RuleFor(x => x.EndTime).GreaterThan(x => x.StartTime).WithMessage("La hora de fin debe ser posterior a la de inicio.");
        RuleFor(x => x.MaxAppointmentsPerSlot).InclusiveBetween(1, 20).WithMessage("El máximo de turnos por franja debe estar entre 1 y 20.");
    }
}

public class SearchAppointmentsQueryValidator : AbstractValidator<SearchAppointmentsQuery>
{
    public SearchAppointmentsQueryValidator()
    {
        RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From!.Value)
            .WithMessage("La fecha final no puede ser anterior a la inicial.")
            .When(x => x.From.HasValue && x.To.HasValue);
        RuleFor(x => x.Status!.Value).IsInEnum().WithMessage("El estado no es válido.").When(x => x.Status.HasValue);
    }
}
