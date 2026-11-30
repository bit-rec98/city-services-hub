import api from './api';
import type {
  Appointment, AvailableSlot, CreateAppointmentRequest, Doctor, HealthCenter, RescheduleAppointmentRequest,
} from '../types';

export const appointmentsService = {
  // Obtener turnos del paciente
  getMyAppointments: async (upcomingOnly = false): Promise<Appointment[]> => {
    const response = await api.get<Appointment[]>('/appointments/patient/me', {
      params: { upcomingOnly }
    });
    return response.data;
  },

  // Obtener turno por ID
  getAppointment: async (id: string): Promise<Appointment> => {
    const response = await api.get<Appointment>(`/appointments/${id}`);
    return response.data;
  },

  // Crear turno
  createAppointment: async (data: CreateAppointmentRequest): Promise<Appointment> => {
    const response = await api.post<Appointment>('/appointments', data);
    return response.data;
  },

  // Confirmar turno
  confirmAppointment: async (id: string): Promise<void> => {
    await api.post(`/appointments/${id}/confirm`);
  },

  // Cancelar turno
  cancelAppointment: async (id: string, reason: string): Promise<void> => {
    await api.post(`/appointments/${id}/cancel`, { reason });
  },

  // Obtener centros de salud
  getHealthCenters: async (city?: string, specialty?: number): Promise<HealthCenter[]> => {
    const response = await api.get<HealthCenter[]>('/healthcenters', {
      params: { city, specialty }
    });
    return response.data;
  },

  // Obtener médicos
  getDoctors: async (specialty?: number, healthCenterId?: string): Promise<Doctor[]> => {
    const response = await api.get<Doctor[]>('/doctors', {
      params: { specialty, healthCenterId }
    });
    return response.data;
  },

  // Reprogramar turno (el servidor aplica las mismas reglas que al reservar)
  rescheduleAppointment: async (id: string, data: RescheduleAppointmentRequest): Promise<Appointment> => {
    const response = await api.post<Appointment>(`/appointments/${id}/reschedule`, data);
    return response.data;
  },

  // Franjas libres de un médico en un centro un día (YYYY-MM-DD)
  getAvailableSlots: async (
    doctorId: string, healthCenterId: string, date: string, specialty?: number
  ): Promise<AvailableSlot[]> => {
    const response = await api.get<AvailableSlot[]>('/appointments/available-slots', {
      params: { doctorId, healthCenterId, date, specialty }
    });
    return response.data;
  }
};
