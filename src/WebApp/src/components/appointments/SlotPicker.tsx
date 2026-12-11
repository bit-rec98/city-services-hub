import React from 'react';
import { useQuery } from '@tanstack/react-query';
import { appointmentsService } from '../../services/appointmentsService';
import { addDays, MAX_ADVANCE_DAYS, shortTime, toDateInputValue } from '../../lib/appointments';
import { getErrorMessage } from '../../lib/errors';

interface SlotPickerProps {
  doctorId: string;
  healthCenterId: string;
  specialty?: number;
  date: string;
  startTime: string | null;
  onDateChange: (date: string) => void;
  onSelect: (startTime: string) => void;
}

/** Elige un día y una franja libre del médico en el centro. Las franjas las calcula el servidor. */
export const SlotPicker: React.FC<SlotPickerProps> = ({
  doctorId, healthCenterId, specialty, date, startTime, onDateChange, onSelect,
}) => {
  const today = new Date();
  const min = toDateInputValue(today);
  const max = toDateInputValue(addDays(today, MAX_ADVANCE_DAYS));

  const { data: slots, isLoading, error, refetch } = useQuery({
    queryKey: ['slots', doctorId, healthCenterId, date, specialty],
    queryFn: () => appointmentsService.getAvailableSlots(doctorId, healthCenterId, date, specialty),
    enabled: !!date,
    staleTime: 0, // las franjas cambian cuando otros reservan
  });

  return (
    <div>
      <label htmlFor="slot-date" className="block text-sm font-medium text-gray-700 mb-1">Día</label>
      <input
        id="slot-date"
        type="date"
        className="input-field max-w-xs"
        min={min}
        max={max}
        value={date}
        onChange={(e) => onDateChange(e.target.value)}
      />
      <p className="text-xs text-gray-500 mt-1">Podés reservar hasta {MAX_ADVANCE_DAYS} días de anticipación.</p>

      <div className="mt-4" aria-live="polite">
        {!date ? (
          <p className="text-sm text-gray-600">Elegí un día para ver los horarios.</p>
        ) : isLoading ? (
          <p className="text-sm text-gray-600">Buscando horarios…</p>
        ) : error ? (
          <div className="text-sm text-red-600">
            {getErrorMessage(error, 'No pudimos cargar los horarios.')}{' '}
            <button type="button" className="underline" onClick={() => refetch()}>Reintentar</button>
          </div>
        ) : slots && slots.length > 0 ? (
          <div role="radiogroup" aria-label="Horarios disponibles" className="flex flex-wrap gap-2">
            {slots.map((slot) => {
              const selected = startTime !== null && shortTime(slot.startTime) === shortTime(startTime);
              return (
                <button
                  key={slot.startTime}
                  type="button"
                  role="radio"
                  aria-checked={selected}
                  onClick={() => onSelect(shortTime(slot.startTime))}
                  className={`px-4 py-2 rounded-lg border text-sm font-medium transition-colors ${
                    selected
                      ? 'bg-primary-600 text-white border-primary-600'
                      : 'bg-white text-gray-700 border-gray-300 hover:border-primary-500'
                  }`}
                >
                  {shortTime(slot.startTime)}
                </button>
              );
            })}
          </div>
        ) : (
          <p className="text-sm text-gray-600">
            No hay horarios libres ese día. Probá con otro día u otro médico.
          </p>
        )}
      </div>
    </div>
  );
};
