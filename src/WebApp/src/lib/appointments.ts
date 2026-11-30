import { AppointmentStatus } from '../types';

/** Especialidades: nombre del enum del servidor, número para enviar y etiqueta en español. */
export const SPECIALTIES = [
  { name: 'GeneralMedicine', value: 0, label: 'Medicina general' },
  { name: 'Pediatrics', value: 1, label: 'Pediatría' },
  { name: 'Cardiology', value: 2, label: 'Cardiología' },
  { name: 'Dermatology', value: 3, label: 'Dermatología' },
  { name: 'Gastroenterology', value: 4, label: 'Gastroenterología' },
  { name: 'Gynecology', value: 5, label: 'Ginecología' },
  { name: 'Neurology', value: 6, label: 'Neurología' },
  { name: 'Ophthalmology', value: 7, label: 'Oftalmología' },
  { name: 'Orthopedics', value: 8, label: 'Traumatología' },
  { name: 'Otolaryngology', value: 9, label: 'Otorrinolaringología' },
  { name: 'Psychiatry', value: 10, label: 'Psiquiatría' },
  { name: 'Psychology', value: 11, label: 'Psicología' },
  { name: 'Urology', value: 12, label: 'Urología' },
  { name: 'Dentistry', value: 13, label: 'Odontología' },
  { name: 'Endocrinology', value: 14, label: 'Endocrinología' },
  { name: 'Pulmonology', value: 15, label: 'Neumonología' },
  { name: 'Rheumatology', value: 16, label: 'Reumatología' },
  { name: 'Nephrology', value: 17, label: 'Nefrología' },
  { name: 'InfectiousDiseases', value: 18, label: 'Infectología' },
  { name: 'EmergencyMedicine', value: 19, label: 'Urgencias' },
  { name: 'Laboratory', value: 20, label: 'Laboratorio' },
  { name: 'Radiology', value: 21, label: 'Imágenes' },
] as const;

export const ATTENTION_TYPES = [
  { value: 0, label: 'Presencial' },
  { value: 1, label: 'Telemedicina' },
  { value: 2, label: 'Domiciliaria' },
] as const;

/** Días máximos de anticipación para reservar (regla del servidor). */
export const MAX_ADVANCE_DAYS = 90;

export const specialtyLabel = (name: string): string =>
  SPECIALTIES.find((s) => s.name === name)?.label ?? name;

export const specialtyValue = (name: string): number | undefined =>
  SPECIALTIES.find((s) => s.name === name)?.value;

const STATUS_LABELS: Record<string, string> = {
  [AppointmentStatus.Scheduled]: 'Agendado',
  [AppointmentStatus.Confirmed]: 'Confirmado',
  [AppointmentStatus.InProgress]: 'En atención',
  [AppointmentStatus.Completed]: 'Completado',
  [AppointmentStatus.Cancelled]: 'Cancelado',
  [AppointmentStatus.NoShow]: 'No se presentó',
  [AppointmentStatus.Rescheduled]: 'Reprogramado',
};

const STATUS_COLORS: Record<string, string> = {
  [AppointmentStatus.Scheduled]: 'bg-blue-100 text-blue-800',
  [AppointmentStatus.Confirmed]: 'bg-green-100 text-green-800',
  [AppointmentStatus.InProgress]: 'bg-purple-100 text-purple-800',
  [AppointmentStatus.Completed]: 'bg-gray-100 text-gray-800',
  [AppointmentStatus.Cancelled]: 'bg-red-100 text-red-800',
  [AppointmentStatus.NoShow]: 'bg-yellow-100 text-yellow-800',
  [AppointmentStatus.Rescheduled]: 'bg-orange-100 text-orange-800',
};

export const statusLabel = (status: string): string => STATUS_LABELS[status] ?? status;
export const statusColor = (status: string): string => STATUS_COLORS[status] ?? 'bg-gray-100 text-gray-800';

/** Acciones que el paciente puede hacer según el estado (espejo de las reglas del servidor, que decide). */
export const canConfirm = (status: string): boolean =>
  status === AppointmentStatus.Scheduled || status === AppointmentStatus.Rescheduled;

export const canCancel = (status: string): boolean =>
  status === AppointmentStatus.Scheduled ||
  status === AppointmentStatus.Confirmed ||
  status === AppointmentStatus.Rescheduled;

export const canReschedule = canCancel;

/** `YYYY-MM-DD` en la zona local (el servidor trabaja con fechas de calendario, sin hora). */
export const toDateInputValue = (date: Date): string => {
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
};

export const addDays = (date: Date, days: number): Date => {
  const copy = new Date(date);
  copy.setDate(copy.getDate() + days);
  return copy;
};

/** El servidor devuelve la fecha como `2026-12-15T00:00:00`; se toma solo el día para no desplazarla por la zona. */
export const parseCalendarDate = (value: string): Date => {
  const [y, m, d] = value.slice(0, 10).split('-').map(Number);
  return new Date(y, m - 1, d);
};

export const formatDate = (value: string): string =>
  parseCalendarDate(value).toLocaleDateString('es-AR', {
    weekday: 'long', day: 'numeric', month: 'long', year: 'numeric',
  });

/** `HH:mm` aunque el servidor mande `HH:mm:ss`. */
export const shortTime = (value: string): string => value.slice(0, 5);

/** Hora para enviar al servidor: `HH:mm:ss`. */
export const apiTime = (value: string): string => (value.length === 5 ? `${value}:00` : value);

/** Fecha para enviar al servidor: medianoche del día elegido, sin zona. */
export const apiDate = (dateInput: string): string => `${dateInput}T00:00:00`;
