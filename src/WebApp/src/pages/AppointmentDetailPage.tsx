import React from 'react';
import { Link, useLocation, useParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { appointmentsService } from '../services/appointmentsService';
import { SlotPicker } from '../components/appointments/SlotPicker';
import {
  apiDate, apiTime, canCancel, canConfirm, canReschedule, formatDate, shortTime, specialtyLabel,
  specialtyValue, statusColor, statusLabel,
} from '../lib/appointments';
import { getErrorMessage, isConflict } from '../lib/errors';

type Panel = 'none' | 'cancel' | 'reschedule';

export const AppointmentDetailPage: React.FC = () => {
  const { id = '' } = useParams();
  const location = useLocation();
  const justCreated = (location.state as { created?: boolean } | null)?.created === true;
  const queryClient = useQueryClient();

  const [panel, setPanel] = React.useState<Panel>('none');
  const [reason, setReason] = React.useState('');
  const [newDate, setNewDate] = React.useState('');
  const [newTime, setNewTime] = React.useState<string | null>(null);
  const [feedback, setFeedback] = React.useState<{ kind: 'ok' | 'error'; text: string } | null>(null);

  const { data: appointment, isLoading, error } = useQuery({
    queryKey: ['appointment', id],
    queryFn: () => appointmentsService.getAppointment(id),
    enabled: !!id,
  });

  const refresh = () => {
    queryClient.invalidateQueries({ queryKey: ['appointment', id] });
    queryClient.invalidateQueries({ queryKey: ['appointments'] });
    queryClient.invalidateQueries({ queryKey: ['slots'] });
  };

  const confirmMutation = useMutation({
    mutationFn: () => appointmentsService.confirmAppointment(id),
    onSuccess: () => { setFeedback({ kind: 'ok', text: 'Turno confirmado.' }); refresh(); },
    onError: (e) => setFeedback({ kind: 'error', text: getErrorMessage(e, 'No pudimos confirmar el turno.') }),
  });

  const cancelMutation = useMutation({
    mutationFn: () => appointmentsService.cancelAppointment(id, reason.trim()),
    onSuccess: () => { setPanel('none'); setReason(''); setFeedback({ kind: 'ok', text: 'Turno cancelado.' }); refresh(); },
    onError: (e) => setFeedback({ kind: 'error', text: getErrorMessage(e, 'No pudimos cancelar el turno.') }),
  });

  const rescheduleMutation = useMutation({
    mutationFn: () => appointmentsService.rescheduleAppointment(id, {
      newDate: apiDate(newDate), newStartTime: apiTime(newTime ?? ''),
    }),
    onSuccess: () => {
      setPanel('none'); setNewDate(''); setNewTime(null);
      setFeedback({ kind: 'ok', text: 'Turno reprogramado. Tenés que confirmarlo de nuevo.' });
      refresh();
    },
    onError: (e) => {
      setFeedback({ kind: 'error', text: getErrorMessage(e, 'No pudimos reprogramar el turno.') });
      if (isConflict(e)) { setNewTime(null); queryClient.invalidateQueries({ queryKey: ['slots'] }); }
    },
  });

  if (isLoading) return <div className="max-w-3xl mx-auto px-4 py-12 text-center text-gray-600">Cargando turno…</div>;

  if (error || !appointment) {
    return (
      <div className="max-w-3xl mx-auto px-4 py-12 text-center">
        <p className="text-gray-700 mb-4" role="alert">{getErrorMessage(error, 'No encontramos este turno.')}</p>
        <Link to="/appointments" className="btn-primary">Volver a mis turnos</Link>
      </div>
    );
  }

  const busy = confirmMutation.isPending || cancelMutation.isPending || rescheduleMutation.isPending;

  return (
    <div className="max-w-3xl mx-auto px-4 sm:px-6 lg:px-8 py-8">
      <Link to="/appointments" className="text-sm text-primary-600 hover:underline">← Mis turnos</Link>

      {justCreated && !feedback && (
        <div role="status" className="mt-4 text-sm text-green-800 bg-green-50 border border-green-200 rounded-lg p-3">
          ¡Turno reservado! Te avisaremos por notificación. Confirmalo para asegurar tu lugar.
        </div>
      )}
      {feedback && (
        <div role={feedback.kind === 'error' ? 'alert' : 'status'} className={`mt-4 text-sm rounded-lg p-3 border ${
          feedback.kind === 'ok' ? 'text-green-800 bg-green-50 border-green-200' : 'text-red-700 bg-red-50 border-red-200'}`}>
          {feedback.text}
        </div>
      )}

      <div className="card mt-4">
        <div className="flex items-start justify-between gap-4">
          <div>
            <h1 className="text-2xl font-bold text-gray-900">{specialtyLabel(appointment.specialty)}</h1>
            <p className="text-gray-700">{appointment.doctorName}</p>
          </div>
          <span className={`px-3 py-1 rounded-full text-xs font-medium whitespace-nowrap ${statusColor(appointment.status)}`}>
            {statusLabel(appointment.status)}
          </span>
        </div>

        <dl className="mt-6 grid sm:grid-cols-2 gap-4 text-sm">
          <div><dt className="text-gray-500">Día</dt><dd className="font-medium text-gray-900 capitalize">{formatDate(appointment.scheduledDate)}</dd></div>
          <div><dt className="text-gray-500">Horario</dt><dd className="font-medium text-gray-900">{shortTime(appointment.startTime)} – {shortTime(appointment.endTime)}</dd></div>
          <div><dt className="text-gray-500">Centro de salud</dt><dd className="font-medium text-gray-900">{appointment.healthCenterName}</dd></div>
          <div><dt className="text-gray-500">Duración</dt><dd className="font-medium text-gray-900">{appointment.durationMinutes} min</dd></div>
          {appointment.reason && <div className="sm:col-span-2"><dt className="text-gray-500">Motivo</dt><dd className="text-gray-900">{appointment.reason}</dd></div>}
          {appointment.cancellationReason && <div className="sm:col-span-2"><dt className="text-gray-500">Motivo de la cancelación</dt><dd className="text-gray-900">{appointment.cancellationReason}</dd></div>}
        </dl>

        {(canConfirm(appointment.status) || canReschedule(appointment.status) || canCancel(appointment.status)) && (
          <div className="mt-6 flex flex-wrap gap-3 border-t border-gray-100 pt-4">
            {canConfirm(appointment.status) && (
              <button className="btn-primary disabled:opacity-60" disabled={busy} onClick={() => { setFeedback(null); confirmMutation.mutate(); }}>
                Confirmar turno
              </button>
            )}
            {canReschedule(appointment.status) && (
              <button className="btn-outline" disabled={busy} onClick={() => { setFeedback(null); setPanel(panel === 'reschedule' ? 'none' : 'reschedule'); }}>
                Reprogramar
              </button>
            )}
            {canCancel(appointment.status) && (
              <button className="border border-red-300 text-red-700 px-4 py-2 rounded-lg hover:bg-red-50 font-medium" disabled={busy}
                onClick={() => { setFeedback(null); setPanel(panel === 'cancel' ? 'none' : 'cancel'); }}>
                Cancelar turno
              </button>
            )}
          </div>
        )}
      </div>

      {panel === 'cancel' && (
        <form className="card mt-4" onSubmit={(e) => { e.preventDefault(); if (reason.trim()) cancelMutation.mutate(); }}>
          <label htmlFor="cancel-reason" className="block text-sm font-medium text-gray-700 mb-1">Motivo de la cancelación</label>
          <textarea id="cancel-reason" rows={3} maxLength={500} className="input-field" value={reason} onChange={(e) => setReason(e.target.value)} required />
          <div className="mt-3 flex gap-3">
            <button type="submit" disabled={busy || !reason.trim()} className="bg-red-600 text-white px-4 py-2 rounded-lg hover:bg-red-700 font-medium disabled:opacity-60">
              {cancelMutation.isPending ? 'Cancelando…' : 'Cancelar el turno'}
            </button>
            <button type="button" className="text-gray-600 px-4 py-2" onClick={() => setPanel('none')}>Volver</button>
          </div>
        </form>
      )}

      {panel === 'reschedule' && (
        <div className="card mt-4">
          <h2 className="text-lg font-semibold text-gray-900 mb-3">Elegí el nuevo horario</h2>
          <SlotPicker
            doctorId={appointment.doctorId}
            healthCenterId={appointment.healthCenterId}
            specialty={specialtyValue(appointment.specialty)}
            date={newDate}
            startTime={newTime}
            onDateChange={(d) => { setNewDate(d); setNewTime(null); }}
            onSelect={setNewTime}
          />
          <div className="mt-4 flex gap-3">
            <button className="btn-primary disabled:opacity-60" disabled={busy || !newDate || !newTime} onClick={() => rescheduleMutation.mutate()}>
              {rescheduleMutation.isPending ? 'Reprogramando…' : 'Reprogramar turno'}
            </button>
            <button className="text-gray-600 px-4 py-2" onClick={() => setPanel('none')}>Volver</button>
          </div>
        </div>
      )}
    </div>
  );
};
