import { fireEvent, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { AxiosError, type AxiosResponse } from 'axios';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { NewAppointmentPage } from './NewAppointmentPage';
import { appointmentsService } from '../services/appointmentsService';
import { useAuthStore } from '../store/authStore';
import { renderPage } from '../test/render';
import type { Appointment, Doctor, HealthCenter, User } from '../types';

vi.mock('../services/appointmentsService');
const service = vi.mocked(appointmentsService);

const center = (over: Partial<HealthCenter> = {}): HealthCenter => ({
  id: 'c1', name: 'Centro Norte', code: 'N', address: 'Calle 1', city: 'Córdoba', province: 'Córdoba',
  isActive: true, specialties: ['GeneralMedicine', 'Cardiology'], ...over,
});

const doctor: Doctor = {
  id: 'd1', firstName: 'Marta', lastName: 'Ruiz', fullName: 'Dra. Marta Ruiz', licenseNumber: 'MP1',
  primarySpecialty: 'Cardiology', defaultAppointmentDuration: 30, isActive: true, secondarySpecialties: [],
  healthCenterIds: ['c1'],
};

const slot = (startTime: string) => ({
  date: '2030-01-01T00:00:00', startTime, endTime: '09:30', doctorId: 'd1', doctorName: doctor.fullName,
  healthCenterId: 'c1', healthCenterName: 'Centro Norte',
});

const user = {
  id: 'u1', firstName: 'Ana', lastName: 'López', fullName: 'Ana López', email: 'ana@example.com',
  documentNumber: '30111222', roles: ['Citizen'],
} as User;

const created = { id: 'a1' } as Appointment;

async function chooseUpToSlot() {
  const ui = userEvent.setup();
  await ui.selectOptions(await screen.findByLabelText('Especialidad'), 'Cardiology');
  await ui.click(await screen.findByLabelText(/Centro Norte/));
  await ui.click(await screen.findByLabelText(/Dra\. Marta Ruiz/));
  fireEvent.change(await screen.findByLabelText('Día'), { target: { value: '2030-01-01' } });
  await ui.click(await screen.findByRole('radio', { name: '09:00' }));
  return ui;
}

describe('NewAppointmentPage', () => {
  beforeEach(() => {
    vi.resetAllMocks();
    useAuthStore.setState({ user, isAuthenticated: true });
    service.getHealthCenters.mockResolvedValue([center(), center({ id: 'c2', name: 'Hospital Sur', specialties: ['Dermatology'] })]);
    service.getDoctors.mockResolvedValue([doctor]);
    service.getAvailableSlots.mockResolvedValue([slot('09:00'), slot('09:30')]);
  });

  it('solo ofrece las especialidades de los centros y los centros que las atienden', async () => {
    renderPage(<NewAppointmentPage />);
    const ui = userEvent.setup();

    const select = await screen.findByLabelText('Especialidad');
    expect(screen.getByRole('option', { name: 'Cardiología' })).toBeInTheDocument();
    expect(screen.getByRole('option', { name: 'Dermatología' })).toBeInTheDocument();
    expect(screen.queryByRole('option', { name: 'Pediatría' })).not.toBeInTheDocument();

    await ui.selectOptions(select, 'Dermatology');
    expect(await screen.findByLabelText(/Hospital Sur/)).toBeInTheDocument();
    expect(screen.queryByLabelText(/Centro Norte/)).not.toBeInTheDocument();
  });

  it('pide los médicos del centro y especialidad elegidos y las franjas del día', async () => {
    renderPage(<NewAppointmentPage />);
    await chooseUpToSlot();

    expect(service.getDoctors).toHaveBeenCalledWith(2, 'c1');
    expect(service.getAvailableSlots).toHaveBeenCalledWith('d1', 'c1', '2030-01-01', 2);
  });

  it('reserva con los datos del usuario y de la franja, y lleva al detalle', async () => {
    service.createAppointment.mockResolvedValue(created);
    renderPage(<NewAppointmentPage />, '/appointments/new', '/appointments/new');
    const ui = await chooseUpToSlot();

    expect(screen.getByLabelText('Nombre y apellido')).toHaveValue('Ana López');
    expect(screen.getByLabelText('Documento')).toHaveValue('30111222');
    await ui.type(screen.getByLabelText(/Motivo/), 'Control');
    await ui.click(screen.getByRole('button', { name: 'Confirmar reserva' }));

    await waitFor(() => expect(service.createAppointment).toHaveBeenCalledTimes(1));
    expect(service.createAppointment.mock.calls[0][0]).toEqual({
      patientName: 'Ana López',
      patientDocumentNumber: '30111222',
      patientPhoneNumber: undefined,
      patientEmail: 'ana@example.com',
      doctorId: 'd1',
      healthCenterId: 'c1',
      specialty: 2,
      scheduledDate: '2030-01-01T00:00:00',
      startTime: '09:00:00',
      attentionType: 0,
      reason: 'Control',
    });
    expect(await screen.findByText('otra página')).toBeInTheDocument(); // navegó a /appointments/a1
  });

  it('no envía el formulario si falta el documento', async () => {
    renderPage(<NewAppointmentPage />);
    const ui = await chooseUpToSlot();

    await ui.clear(screen.getByLabelText('Documento'));
    await ui.click(screen.getByRole('button', { name: 'Confirmar reserva' }));

    expect(await screen.findByText('Ingresá tu documento')).toBeInTheDocument();
    expect(service.createAppointment).not.toHaveBeenCalled();
  });

  it('si otra persona tomó el horario (409) muestra el mensaje y pide elegir otro', async () => {
    const conflict = new AxiosError('conflict');
    conflict.response = { status: 409, data: { message: 'El médico ya tiene un turno en ese horario.' } } as AxiosResponse;
    service.createAppointment.mockRejectedValue(conflict);
    renderPage(<NewAppointmentPage />);
    const ui = await chooseUpToSlot();

    await ui.click(screen.getByRole('button', { name: 'Confirmar reserva' }));

    expect(await screen.findByText('El médico ya tiene un turno en ese horario.')).toBeInTheDocument();
    // el formulario desaparece hasta elegir otra franja
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Confirmar reserva' })).not.toBeInTheDocument());
  });

  it('avisa cuando el día no tiene horarios libres', async () => {
    service.getAvailableSlots.mockResolvedValue([]);
    renderPage(<NewAppointmentPage />);
    const ui = userEvent.setup();
    await ui.selectOptions(await screen.findByLabelText('Especialidad'), 'Cardiology');
    await ui.click(await screen.findByLabelText(/Centro Norte/));
    await ui.click(await screen.findByLabelText(/Dra\. Marta Ruiz/));
    fireEvent.change(await screen.findByLabelText('Día'), { target: { value: '2030-01-01' } });

    expect(await screen.findByText(/No hay horarios libres ese día/)).toBeInTheDocument();
  });
});
