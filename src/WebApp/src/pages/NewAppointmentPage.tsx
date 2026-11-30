import React from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useForm } from 'react-hook-form';
import { zodResolver } from '@hookform/resolvers/zod';
import { z } from 'zod';
import { appointmentsService } from '../services/appointmentsService';
import { SlotPicker } from '../components/appointments/SlotPicker';
import { useAuthStore } from '../store/authStore';
import {
  apiDate, apiTime, ATTENTION_TYPES, formatDate, shortTime, SPECIALTIES, specialtyLabel, specialtyValue,
} from '../lib/appointments';
import { getErrorMessage, isConflict } from '../lib/errors';

const detailsSchema = z.object({
  patientName: z.string().trim().min(1, 'Ingresá tu nombre').max(200, 'Máximo 200 caracteres'),
  patientDocumentNumber: z.string().trim().min(1, 'Ingresá tu documento').max(20, 'Máximo 20 caracteres'),
  patientPhoneNumber: z.string().trim().max(50, 'Máximo 50 caracteres').optional(),
  patientEmail: z.union([z.literal(''), z.string().trim().email('Email no válido').max(256)]).optional(),
  attentionType: z.coerce.number().int().min(0).max(2),
  reason: z.string().trim().max(1000, 'Máximo 1000 caracteres').optional(),
});

type DetailsForm = z.input<typeof detailsSchema>;

const StepTitle: React.FC<{ n: number; title: string; done?: boolean }> = ({ n, title, done }) => (
  <h2 className="text-lg font-semibold text-gray-900 mb-3 flex items-center gap-2">
    <span className={`w-7 h-7 rounded-full text-sm flex items-center justify-center ${
      done ? 'bg-green-100 text-green-700' : 'bg-primary-100 text-primary-700'}`}>{done ? '✓' : n}</span>
    {title}
  </h2>
);

export const NewAppointmentPage: React.FC = () => {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const user = useAuthStore((s) => s.user);

  const [specialty, setSpecialty] = React.useState<string>('');
  const [centerId, setCenterId] = React.useState<string>('');
  const [doctorId, setDoctorId] = React.useState<string>('');
  const [date, setDate] = React.useState<string>('');
  const [startTime, setStartTime] = React.useState<string | null>(null);
  const [submitError, setSubmitError] = React.useState<string | null>(null);

  const specialtyNumber = specialty ? specialtyValue(specialty) : undefined;

  const { data: centers, isLoading: loadingCenters, error: centersError } = useQuery({
    queryKey: ['health-centers'],
    queryFn: () => appointmentsService.getHealthCenters(),
  });

  // Un centro sin especialidades declaradas atiende cualquiera (regla del servidor)
  const offers = (declared: string[], name: string) => declared.length === 0 || declared.includes(name);

  const specialtyOptions = React.useMemo(() => {
    if (!centers) return [];
    const open = centers.some((c) => c.specialties.length === 0);
    return SPECIALTIES.filter((s) => open || centers.some((c) => c.specialties.includes(s.name)));
  }, [centers]);

  const centersForSpecialty = React.useMemo(
    () => (centers ?? []).filter((c) => !specialty || offers(c.specialties, specialty)),
    [centers, specialty],
  );

  const { data: doctors, isLoading: loadingDoctors } = useQuery({
    queryKey: ['doctors', specialtyNumber, centerId],
    queryFn: () => appointmentsService.getDoctors(specialtyNumber, centerId),
    enabled: specialtyNumber !== undefined && !!centerId,
  });

  const selectedCenter = centers?.find((c) => c.id === centerId);
  const selectedDoctor = doctors?.find((d) => d.id === doctorId);

  const { register, handleSubmit, formState: { errors } } = useForm<DetailsForm>({
    resolver: zodResolver(detailsSchema),
    defaultValues: {
      patientName: user?.fullName ?? '',
      patientDocumentNumber: user?.documentNumber ?? '',
      patientPhoneNumber: user?.phoneNumber ?? '',
      patientEmail: user?.email ?? '',
      attentionType: 0,
      reason: '',
    },
  });

  const createMutation = useMutation({
    mutationFn: appointmentsService.createAppointment,
    onSuccess: (appointment) => {
      queryClient.invalidateQueries({ queryKey: ['appointments'] });
      queryClient.invalidateQueries({ queryKey: ['slots'] });
      navigate(`/appointments/${appointment.id}`, { state: { created: true } });
    },
    onError: (error) => {
      setSubmitError(getErrorMessage(error, 'No pudimos reservar el turno.'));
      if (isConflict(error)) {
        // Otra persona tomó el horario: se vuelve a pedir la lista y se elige otro
        setStartTime(null);
        queryClient.invalidateQueries({ queryKey: ['slots'] });
      }
    },
  });

  const onSubmit = (values: DetailsForm) => {
    if (specialtyNumber === undefined || !doctorId || !centerId || !date || !startTime) return;
    setSubmitError(null);
    const parsed = detailsSchema.parse(values);
    createMutation.mutate({
      patientName: parsed.patientName,
      patientDocumentNumber: parsed.patientDocumentNumber,
      patientPhoneNumber: parsed.patientPhoneNumber || undefined,
      patientEmail: parsed.patientEmail || undefined,
      doctorId,
      healthCenterId: centerId,
      specialty: specialtyNumber,
      scheduledDate: apiDate(date),
      startTime: apiTime(startTime),
      attentionType: parsed.attentionType,
      reason: parsed.reason || undefined,
    });
  };

  const resetBelow = (level: 'specialty' | 'center' | 'doctor' | 'date') => {
    if (level === 'specialty') setCenterId('');
    if (level === 'specialty' || level === 'center') setDoctorId('');
    if (level !== 'date') setDate('');
    setStartTime(null);
    setSubmitError(null);
  };

  return (
    <div className="max-w-3xl mx-auto px-4 sm:px-6 lg:px-8 py-8">
      <Link to="/appointments" className="text-sm text-primary-600 hover:underline">← Mis turnos</Link>
      <h1 className="text-3xl font-bold text-gray-900 mt-2 mb-1">Nuevo turno médico</h1>
      <p className="text-gray-600 mb-6">Elegí especialidad, centro, médico y horario.</p>

      {submitError && (
        <div role="alert" className="mb-6 text-sm text-red-700 bg-red-50 border border-red-200 rounded-lg p-3">
          {submitError}
          {!startTime && date && <span className="block mt-1">Elegí otro horario.</span>}
        </div>
      )}

      {centersError ? (
        <div className="card text-red-600" role="alert">{getErrorMessage(centersError, 'No pudimos cargar los centros de salud.')}</div>
      ) : loadingCenters ? (
        <div className="card text-gray-600">Cargando…</div>
      ) : (
        <div className="space-y-6">
          <section className="card">
            <StepTitle n={1} title="Especialidad" done={!!specialty} />
            <label htmlFor="specialty" className="sr-only">Especialidad</label>
            <select
              id="specialty" className="input-field" value={specialty}
              onChange={(e) => { setSpecialty(e.target.value); resetBelow('specialty'); }}
            >
              <option value="">Elegí una especialidad</option>
              {specialtyOptions.map((s) => <option key={s.name} value={s.name}>{s.label}</option>)}
            </select>
          </section>

          {specialty && (
            <section className="card">
              <StepTitle n={2} title="Centro de salud" done={!!centerId} />
              {centersForSpecialty.length === 0 ? (
                <p className="text-sm text-gray-600">Ningún centro atiende esta especialidad por ahora.</p>
              ) : (
                <div className="space-y-2">
                  {centersForSpecialty.map((c) => (
                    <label key={c.id} className={`flex items-start gap-3 p-3 border rounded-lg cursor-pointer ${
                      centerId === c.id ? 'border-primary-500 bg-primary-50' : 'border-gray-200 hover:border-gray-300'}`}>
                      <input type="radio" name="center" className="mt-1" checked={centerId === c.id}
                        onChange={() => { setCenterId(c.id); resetBelow('center'); }} />
                      <span>
                        <span className="font-medium text-gray-900">{c.name}</span>
                        <span className="block text-sm text-gray-600">{c.address}, {c.city}</span>
                      </span>
                    </label>
                  ))}
                </div>
              )}
            </section>
          )}

          {centerId && (
            <section className="card">
              <StepTitle n={3} title="Médico" done={!!doctorId} />
              {loadingDoctors ? (
                <p className="text-sm text-gray-600">Buscando médicos…</p>
              ) : doctors && doctors.length > 0 ? (
                <div className="space-y-2">
                  {doctors.map((d) => (
                    <label key={d.id} className={`flex items-start gap-3 p-3 border rounded-lg cursor-pointer ${
                      doctorId === d.id ? 'border-primary-500 bg-primary-50' : 'border-gray-200 hover:border-gray-300'}`}>
                      <input type="radio" name="doctor" className="mt-1" checked={doctorId === d.id}
                        onChange={() => { setDoctorId(d.id); resetBelow('doctor'); }} />
                      <span>
                        <span className="font-medium text-gray-900">{d.fullName}</span>
                        <span className="block text-sm text-gray-600">
                          {specialtyLabel(d.primarySpecialty)} · turnos de {d.defaultAppointmentDuration} min
                        </span>
                      </span>
                    </label>
                  ))}
                </div>
              ) : (
                <p className="text-sm text-gray-600">No hay médicos de esta especialidad en este centro.</p>
              )}
            </section>
          )}

          {doctorId && (
            <section className="card">
              <StepTitle n={4} title="Día y horario" done={!!startTime} />
              <SlotPicker
                doctorId={doctorId}
                healthCenterId={centerId}
                specialty={specialtyNumber}
                date={date}
                startTime={startTime}
                onDateChange={(d) => { setDate(d); setStartTime(null); setSubmitError(null); }}
                onSelect={setStartTime}
              />
            </section>
          )}

          {startTime && selectedDoctor && selectedCenter && (
            <form className="card space-y-4" onSubmit={handleSubmit(onSubmit)} noValidate>
              <StepTitle n={5} title="Tus datos" />
              <p className="text-sm text-gray-700 bg-gray-50 rounded-lg p-3">
                <strong>{specialtyLabel(specialty)}</strong> con {selectedDoctor.fullName} en {selectedCenter.name},{' '}
                {formatDate(apiDate(date))} a las {shortTime(startTime)}.
              </p>

              <div>
                <label htmlFor="patientName" className="block text-sm font-medium text-gray-700 mb-1">Nombre y apellido</label>
                <input id="patientName" className="input-field" {...register('patientName')} />
                {errors.patientName && <p className="text-sm text-red-600 mt-1">{errors.patientName.message}</p>}
              </div>
              <div className="grid sm:grid-cols-2 gap-4">
                <div>
                  <label htmlFor="doc" className="block text-sm font-medium text-gray-700 mb-1">Documento</label>
                  <input id="doc" className="input-field" {...register('patientDocumentNumber')} />
                  {errors.patientDocumentNumber && <p className="text-sm text-red-600 mt-1">{errors.patientDocumentNumber.message}</p>}
                </div>
                <div>
                  <label htmlFor="phone" className="block text-sm font-medium text-gray-700 mb-1">Teléfono (opcional)</label>
                  <input id="phone" className="input-field" {...register('patientPhoneNumber')} />
                  {errors.patientPhoneNumber && <p className="text-sm text-red-600 mt-1">{errors.patientPhoneNumber.message}</p>}
                </div>
              </div>
              <div className="grid sm:grid-cols-2 gap-4">
                <div>
                  <label htmlFor="email" className="block text-sm font-medium text-gray-700 mb-1">Email para avisos (opcional)</label>
                  <input id="email" type="email" className="input-field" {...register('patientEmail')} />
                  {errors.patientEmail && <p className="text-sm text-red-600 mt-1">{errors.patientEmail.message}</p>}
                </div>
                <div>
                  <label htmlFor="attention" className="block text-sm font-medium text-gray-700 mb-1">Tipo de atención</label>
                  <select id="attention" className="input-field" {...register('attentionType')}>
                    {ATTENTION_TYPES.map((t) => <option key={t.value} value={t.value}>{t.label}</option>)}
                  </select>
                </div>
              </div>
              <div>
                <label htmlFor="reason" className="block text-sm font-medium text-gray-700 mb-1">Motivo de la consulta (opcional)</label>
                <textarea id="reason" rows={3} className="input-field" {...register('reason')} />
                {errors.reason && <p className="text-sm text-red-600 mt-1">{errors.reason.message}</p>}
              </div>

              <button type="submit" className="btn-primary disabled:opacity-60" disabled={createMutation.isPending}>
                {createMutation.isPending ? 'Reservando…' : 'Confirmar reserva'}
              </button>
            </form>
          )}
        </div>
      )}
    </div>
  );
};
