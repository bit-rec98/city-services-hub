import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { NotificationsPage } from './NotificationsPage';
import { notificationsService } from '../services/notificationsService';
import { renderPage } from '../test/render';
import type { AppNotification, PaginatedResponse } from '../types';

vi.mock('../services/notificationsService');
const service = vi.mocked(notificationsService);

const notification = (over: Partial<AppNotification>): AppNotification => ({
  id: 'n1', title: 'Turno agendado', content: 'Tu turno quedó agendado.', type: 1, priority: 1, status: 2,
  referenceType: 'Appointment', referenceId: 'a1', createdAt: '2030-01-01T10:00:00Z', isRead: false, ...over,
});

const page = (items: AppNotification[], totalPages = 1): PaginatedResponse<AppNotification> => ({
  items, totalCount: items.length, pageNumber: 1, pageSize: 20, totalPages, hasPreviousPage: false, hasNextPage: totalPages > 1,
});

describe('NotificationsPage', () => {
  beforeEach(() => vi.resetAllMocks());

  it('lista las notificaciones con enlace al turno y marca las importantes', async () => {
    service.getNotifications.mockResolvedValue(page([
      notification({ id: 'n1' }),
      notification({ id: 'n2', title: 'Turno cancelado', priority: 2, isRead: true }),
    ]));
    renderPage(<NotificationsPage />);

    expect(await screen.findByText('Turno agendado')).toBeInTheDocument();
    expect(screen.getByText('Importante')).toBeInTheDocument();
    expect(screen.getAllByRole('link', { name: 'Ver el turno' })[0]).toHaveAttribute('href', '/appointments/a1');
    // solo la no leída ofrece marcarla
    expect(screen.getAllByRole('button', { name: 'Marcar como leída' })).toHaveLength(1);
  });

  it('marca una como leída', async () => {
    service.getNotifications.mockResolvedValue(page([notification({})]));
    service.markAsRead.mockResolvedValue();
    renderPage(<NotificationsPage />);
    const ui = userEvent.setup();

    await ui.click(await screen.findByRole('button', { name: 'Marcar como leída' }));

    await waitFor(() => expect(service.markAsRead).toHaveBeenCalled());
    expect(service.markAsRead.mock.calls[0][0]).toBe('n1');
  });

  it('marca todas como leídas', async () => {
    service.getNotifications.mockResolvedValue(page([notification({})]));
    service.markAllAsRead.mockResolvedValue();
    renderPage(<NotificationsPage />);
    const ui = userEvent.setup();

    await ui.click(await screen.findByRole('button', { name: 'Marcar todas como leídas' }));

    await waitFor(() => expect(service.markAllAsRead).toHaveBeenCalled());
  });

  it('el filtro «Sin leer» pide solo las no leídas', async () => {
    service.getNotifications.mockResolvedValue(page([]));
    renderPage(<NotificationsPage />);
    const ui = userEvent.setup();

    await ui.click(await screen.findByRole('button', { name: 'Sin leer' }));

    await waitFor(() => expect(service.getNotifications).toHaveBeenLastCalledWith(true, 1, 20));
    expect(await screen.findByText('No tenés notificaciones sin leer.')).toBeInTheDocument();
  });

  it('muestra el estado vacío', async () => {
    service.getNotifications.mockResolvedValue(page([]));
    renderPage(<NotificationsPage />);

    expect(await screen.findByText('Todavía no tenés notificaciones.')).toBeInTheDocument();
  });
});
