import { AxiosError, type AxiosResponse } from 'axios';
import { describe, expect, it } from 'vitest';
import { getErrorMessage, isConflict } from './errors';

const axiosError = (status?: number, data?: unknown) => {
  const error = new AxiosError('fallo');
  if (status !== undefined) error.response = { status, data } as AxiosResponse;
  return error;
};

describe('getErrorMessage', () => {
  it('usa el mensaje del servidor', () => {
    expect(getErrorMessage(axiosError(409, { message: 'El horario ya está ocupado.' }))).toBe('El horario ya está ocupado.');
  });

  it('usa el primer error de validación', () => {
    expect(getErrorMessage(axiosError(400, { errors: { Email: ['Email no válido'] } }))).toBe('Email no válido');
  });

  it('explica la falta de conexión sin mostrar detalles técnicos', () => {
    expect(getErrorMessage(axiosError())).toMatch(/conectarnos/);
  });

  it('usa un texto por estado cuando no hay mensaje', () => {
    expect(getErrorMessage(axiosError(403))).toMatch(/permiso/);
    expect(getErrorMessage(axiosError(429))).toMatch(/Demasiados intentos/);
  });

  it('cae al texto por defecto con errores desconocidos', () => {
    expect(getErrorMessage(new Error('interno'), 'No se pudo')).toBe('No se pudo');
  });
});

describe('isConflict', () => {
  it('reconoce el 409', () => {
    expect(isConflict(axiosError(409))).toBe(true);
    expect(isConflict(axiosError(400))).toBe(false);
    expect(isConflict(new Error('x'))).toBe(false);
  });
});
