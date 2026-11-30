import { fireEvent, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { AxiosError, type AxiosResponse } from 'axios';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { AppointmentDetailPage } from './AppointmentDetailPage';
import { appointmentsService } from '../services/appointmentsService';
import { renderPage } from '../test/render';
import type { Appointment } from '../types';

vi.mock('../services/appointmentsService');
const service = vi.mocked(appointmentsService);

const appointment = (status: string): Appointment => ({
  id: 'a1', patientId: 'p1', patientName: 'Ana López', patientDocumentNumber: '1', doctorId: 'd1',
  doctorName: 'Dra. Marta Ruiz', specialty: 'Cardiology', healthCenterId: 'c1', healthCenterName: 'Centro Norte',
  scheduledDate: '2030-01-01T00:00:00', startTime: '09:00', endTime: '09:30', durationMinutes: 30,
  status: status as Appointment['status'], attentionType: 'InPerson', createdAt: '2029-12-01T10:00:00',
});

const open = () => renderPage(<AppointmentDetailPage />, '/appointments/a1', '/appointments/:id');

describe('AppointmentDetailPage', () => {
  beforeEach(() => vi.resetAllMocks());

  it('muestra el turno con sus datos en español', async () => {
    service.getAppointment.mockResolvedValue(appointment('Scheduled'));
    open();

    expect(await screen.findByRole('heading', { name: 'Cardiología' })).toBeInTheDocument();
    expect(screen.getByText('Dra. Marta Ruiz')).toBeInTheDocument();
    expect(screen.getByText('Agendado')).toBeInTheDocument();
    expect(screen.getByText('09:00 – 09:30')).toBeInTheDocument();
    expect(screen.getByText(/1 de enero de 2030/)).toBeInTheDocument();
  });

  it('un turno ajeno o inexistente (404) se explica sin mostrar el turno', async () => {
    const notFound = new AxiosError('x');
    notFound.response = { status: 404, data: { message: 'El turno no fue encontrado.' } } as AxiosResponse;
    service.getAppointment.mockRejectedValue(notFound);
    open();

    expect(await screen.findByRole('alert')).toHaveTextContent('El turno no fue encontrado.');
  });

  it.each(['Completed', 'Cancelled', 'NoShow', 'InProgress'])('un turno %s no ofrece acciones', async (status) => {
    service.getAppointment.mockResolvedValue(appointment(status));
    open();
    await screen.findByRole('heading', { name: 'Cardiología' });

    for (const name of ['Confirmar turno', 'Reprogramar', 'Cancelar turno']) {
      expect(screen.queryByRole('button', { name })).not.toBeInTheDocument();
    }
  });

  it('un turno confirmado ya no se puede confirmar, pero sí reprogramar o cancelar', async () => {
    service.getAppointment.mockResolvedValue(appointment('Confirmed'));
    open();
    await screen.findByRole('heading', { name: 'Cardiología' });

    expect(screen.queryByRole('button', { name: 'Confirmar turno' })).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Reprogramar' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Cancelar turno' })).toBeInTheDocument();
  });

  it('confirma el turno', async () => {
    service.getAppointment.mockResolvedValue(appointment('Scheduled'));
    service.confirmAppointment.mockResolvedValue();
    open();
    const ui = userEvent.setup();

    await ui.click(await screen.findByRole('button', { name: 'Confirmar turno' }));

    await waitFor(() => expect(service.confirmAppointment).toHaveBeenCalledWith('a1'));
    expect(await screen.findByText('Turno confirmado.')).toBeInTheDocument();
  });

  it('cancela solo con un motivo', async () => {
    service.getAppointment.mockResolvedValue(appointment('Scheduled'));
    service.cancelAppointment.mockResolvedValue();
    open();
    const ui = userEvent.setup();

    await ui.click(await screen.findByRole('button', { name: 'Cancelar turno' }));
    const submit = screen.getByRole('button', { name: 'Cancelar el turno' });
    expect(submit).toBeDisabled();

    await ui.type(screen.getByLabelText('Motivo de la cancelación'), 'No puedo asistir');
    await ui.click(submit);

    await waitFor(() => expect(service.cancelAppointment).toHaveBeenCalledWith('a1', 'No puedo asistir'));
    expect(await screen.findByText('Turno cancelado.')).toBeInTheDocument();
  });

  it('reprograma al horario elegido y avisa que hay que confirmar de nuevo', async () => {
    service.getAppointment.mockResolvedValue(appointment('Confirmed'));
    service.getAvailableSlots.mockResolvedValue([
      { date: '2030-01-08T00:00:00', startTime: '10:00', endTime: '10:30', doctorId: 'd1', doctorName: 'x', healthCenterId: 'c1', healthCenterName: 'y' },
    ]);
    service.rescheduleAppointment.mockResolvedValue(appointment('Rescheduled'));
    open();
    const ui = userEvent.setup();

    await ui.click(await screen.findByRole('button', { name: 'Reprogramar' }));
    fireEvent.change(await screen.findByLabelText('Día'), { target: { value: '2030-01-08' } });
    await ui.click(await screen.findByRole('radio', { name: '10:00' }));
    await ui.click(screen.getByRole('button', { name: 'Reprogramar turno' }));

    await waitFor(() => expect(service.rescheduleAppointment).toHaveBeenCalledWith('a1', {
      newDate: '2030-01-08T00:00:00', newStartTime: '10:00:00',
    }));
    expect(service.getAvailableSlots).toHaveBeenCalledWith('d1', 'c1', '2030-01-08', 2);
    expect(await screen.findByText(/Tenés que confirmarlo de nuevo/)).toBeInTheDocument();
  });

  it('muestra el motivo que da el servidor cuando falla una acción', async () => {
    service.getAppointment.mockResolvedValue(appointment('Scheduled'));
    const bad = new AxiosError('x');
    bad.response = { status: 400, data: { message: 'El turno ya no puede confirmarse.' } } as AxiosResponse;
    service.confirmAppointment.mockRejectedValue(bad);
    open();
    const ui = userEvent.setup();

    await ui.click(await screen.findByRole('button', { name: 'Confirmar turno' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('El turno ya no puede confirmarse.');
  });
});
