import { describe, expect, it } from 'vitest';
import {
  addDays, apiDate, apiTime, canCancel, canConfirm, canReschedule, formatDate, parseCalendarDate, shortTime,
  specialtyLabel, specialtyValue, statusLabel, toDateInputValue,
} from './appointments';

describe('fechas de calendario', () => {
  it('toma solo el día de lo que manda el servidor, sin correrlo por la zona horaria', () => {
    const d = parseCalendarDate('2026-12-15T00:00:00');
    expect([d.getFullYear(), d.getMonth(), d.getDate()]).toEqual([2026, 11, 15]);
  });

  it('formatea para el usuario en español', () => {
    expect(formatDate('2026-12-15T00:00:00')).toMatch(/15 de diciembre de 2026/);
  });

  it('arma los valores que espera el servidor', () => {
    expect(apiDate('2026-12-15')).toBe('2026-12-15T00:00:00');
    expect(apiTime('09:30')).toBe('09:30:00');
    expect(apiTime('09:30:00')).toBe('09:30:00');
    expect(shortTime('09:30:00')).toBe('09:30');
  });

  it('toDateInputValue y addDays trabajan con el día local', () => {
    expect(toDateInputValue(new Date(2026, 0, 5))).toBe('2026-01-05');
    expect(toDateInputValue(addDays(new Date(2026, 0, 30), 3))).toBe('2026-02-02');
  });
});

describe('especialidades', () => {
  it('traduce el nombre del enum a etiqueta y número', () => {
    expect(specialtyLabel('Cardiology')).toBe('Cardiología');
    expect(specialtyValue('Cardiology')).toBe(2);
    expect(specialtyLabel('Desconocida')).toBe('Desconocida');
    expect(specialtyValue('Desconocida')).toBeUndefined();
  });
});

describe('estados del turno', () => {
  it('etiqueta cada estado', () => {
    expect(statusLabel('NoShow')).toBe('No se presentó');
    expect(statusLabel('Rescheduled')).toBe('Reprogramado');
  });

  it('ofrece al paciente solo las acciones que el servidor admite', () => {
    expect(canConfirm('Scheduled')).toBe(true);
    expect(canConfirm('Rescheduled')).toBe(true);
    expect(canConfirm('Confirmed')).toBe(false);
    for (const s of ['Scheduled', 'Confirmed', 'Rescheduled']) {
      expect(canCancel(s)).toBe(true);
      expect(canReschedule(s)).toBe(true);
    }
    for (const s of ['InProgress', 'Completed', 'Cancelled', 'NoShow']) {
      expect(canCancel(s)).toBe(false);
      expect(canReschedule(s)).toBe(false);
      expect(canConfirm(s)).toBe(false);
    }
  });
});
