import api from './api';
import type {
  NotificationDto,
  RoomDetailDto,
  RoomDto,
  UserSearchResultDto,
} from '../types';

export const getRooms = () => api.get<RoomDto[]>('/chat/rooms/');

export const createRoom = (name: string, type?: string | null, members?: string[] | null) => {
  return api.post<RoomDto>('/chat/rooms/', { name, type, members });
};

export const addMembers = (slug: string, members: string[] | null) => {
  return api.post<RoomDto>(`/chat/rooms/${slug}/members/`, { members });
};

export const removeMember = (slug: string, username: string) => {
  return api.delete(`/chat/rooms/${slug}/members/${encodeURIComponent(username)}`);
};

export const leaveRoom = (slug: string) => {
  return api.post(`/chat/rooms/${slug}/leave/`);
};

export const deleteRoom = (slug: string) => {
  return api.delete(`/chat/rooms/${slug}/`);
};

export const searchUsers = (q: string) => {
  return api.get<UserSearchResultDto[]>('/chat/rooms/search-users', { params: { q } });
};

export const getRoom = (slug: string) => {
  return api.get<RoomDetailDto>(`/chat/rooms/${slug}/`);
};

export const joinRoom = (slug: string) => {
  return api.post(`/chat/rooms/${slug}/join/`);
};

export const getMessages = (slug: string, beforeId: number | null = null) => {
  const params = beforeId ? { before: beforeId } : {};
  return api.get(`/chat/rooms/${slug}/messages/`, { params });
};

export const getNotifications = () => {
  return api.get<NotificationDto[]>('/chat/notifications/');
};

export const markNotificationsRead = () => {
  return api.post('/chat/notifications/read/');
};

export const getUnreadCount = () => {
  return api.get<{ count: number }>('/chat/notifications/unread-count/');
};
