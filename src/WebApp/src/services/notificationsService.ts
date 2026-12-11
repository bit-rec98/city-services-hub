import api from './api';
import type { AppNotification, PaginatedResponse } from '../types';

export const notificationsService = {
  getNotifications: async (unreadOnly = false, page = 1, pageSize = 20): Promise<PaginatedResponse<AppNotification>> => {
    const response = await api.get<PaginatedResponse<AppNotification>>('/notifications', {
      params: { unreadOnly, page, pageSize },
    });
    return response.data;
  },

  getUnreadCount: async (): Promise<number> => {
    const response = await api.get<{ count: number }>('/notifications/unread-count');
    return response.data.count;
  },

  markAsRead: async (id: string): Promise<void> => {
    await api.post(`/notifications/${id}/read`);
  },

  markAllAsRead: async (): Promise<void> => {
    await api.post('/notifications/read-all');
  },
};
