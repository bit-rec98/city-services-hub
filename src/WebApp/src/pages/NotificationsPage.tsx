import React from 'react';
import { Link } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { notificationsService } from '../services/notificationsService';
import { NotificationPriority } from '../types';
import { getErrorMessage } from '../lib/errors';

export const NotificationsPage: React.FC = () => {
  const queryClient = useQueryClient();
  const [unreadOnly, setUnreadOnly] = React.useState(false);
  const [page, setPage] = React.useState(1);

  const { data, isLoading, error } = useQuery({
    queryKey: ['notifications', { unreadOnly, page }],
    queryFn: () => notificationsService.getNotifications(unreadOnly, page, 20),
  });

  const refresh = () => {
    queryClient.invalidateQueries({ queryKey: ['notifications'] });
    queryClient.invalidateQueries({ queryKey: ['notifications-unread'] });
  };

  const readOne = useMutation({ mutationFn: notificationsService.markAsRead, onSuccess: refresh });
  const readAll = useMutation({ mutationFn: notificationsService.markAllAsRead, onSuccess: refresh });

  return (
    <div className="max-w-3xl mx-auto px-4 sm:px-6 lg:px-8 py-8">
      <div className="flex items-center justify-between mb-6">
        <div>
          <h1 className="text-3xl font-bold text-gray-900">Notificaciones</h1>
          <p className="text-gray-600 mt-1">Avisos sobre tus turnos</p>
        </div>
        <button className="btn-outline disabled:opacity-60" disabled={readAll.isPending} onClick={() => readAll.mutate()}>
          Marcar todas como leídas
        </button>
      </div>

      <div className="card mb-4 flex gap-2">
        {[{ label: 'Todas', value: false }, { label: 'Sin leer', value: true }].map((f) => (
          <button
            key={f.label}
            onClick={() => { setUnreadOnly(f.value); setPage(1); }}
            className={`px-4 py-2 rounded-lg text-sm font-medium ${
              unreadOnly === f.value ? 'bg-primary-100 text-primary-700' : 'text-gray-600 hover:bg-gray-100'}`}
          >
            {f.label}
          </button>
        ))}
      </div>

      {isLoading ? (
        <p className="text-center py-12 text-gray-600">Cargando…</p>
      ) : error ? (
        <p role="alert" className="text-center py-12 text-red-600">{getErrorMessage(error, 'No pudimos cargar las notificaciones.')}</p>
      ) : data && data.items.length > 0 ? (
        <>
          <ul className="space-y-3">
            {data.items.map((n) => (
              <li key={n.id} className={`card ${n.isRead ? '' : 'border-l-4 border-l-primary-500'}`}>
                <div className="flex items-start justify-between gap-4">
                  <div>
                    <h3 className={`text-gray-900 ${n.isRead ? 'font-medium' : 'font-semibold'}`}>
                      {n.title}
                      {n.priority >= NotificationPriority.High && (
                        <span className="ml-2 text-xs bg-orange-100 text-orange-800 px-2 py-0.5 rounded-full">Importante</span>
                      )}
                    </h3>
                    <p className="text-sm text-gray-700 mt-1">{n.content}</p>
                    <p className="text-xs text-gray-500 mt-2">{new Date(n.createdAt).toLocaleString('es-AR')}</p>
                    {n.referenceType === 'Appointment' && n.referenceId && (
                      <Link to={`/appointments/${n.referenceId}`} className="text-sm text-primary-600 hover:underline mt-2 inline-block"
                        onClick={() => { if (!n.isRead) readOne.mutate(n.id); }}>
                        Ver el turno
                      </Link>
                    )}
                  </div>
                  {!n.isRead && (
                    <button className="text-sm text-gray-600 hover:text-primary-600 whitespace-nowrap" onClick={() => readOne.mutate(n.id)}>
                      Marcar como leída
                    </button>
                  )}
                </div>
              </li>
            ))}
          </ul>

          {data.totalPages > 1 && (
            <div className="flex items-center justify-between mt-6 text-sm">
              <button className="text-primary-600 disabled:text-gray-400" disabled={!data.hasPreviousPage} onClick={() => setPage((p) => p - 1)}>← Anteriores</button>
              <span className="text-gray-600">Página {data.pageNumber} de {data.totalPages}</span>
              <button className="text-primary-600 disabled:text-gray-400" disabled={!data.hasNextPage} onClick={() => setPage((p) => p + 1)}>Siguientes →</button>
            </div>
          )}
        </>
      ) : (
        <div className="card text-center py-12">
          <div className="text-5xl mb-3">🔔</div>
          <p className="text-gray-700">{unreadOnly ? 'No tenés notificaciones sin leer.' : 'Todavía no tenés notificaciones.'}</p>
        </div>
      )}
    </div>
  );
};
