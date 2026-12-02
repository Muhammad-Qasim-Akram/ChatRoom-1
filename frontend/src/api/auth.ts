import api from './api';
import type { LoginRequest, RegisterRequest, TokenResponse, UserResponse } from '../types';

export const registerUser = (data: RegisterRequest) => {
  return api.post<UserResponse>('/auth/register/', data);
};

export const loginUser = (data: LoginRequest) => {
  return api.post<TokenResponse>('/auth/login/', data);
};

export const logoutUser = (refresh: string) => {
  return api.post('/auth/logout/', { refresh });
};

export const getProfile = (accessToken?: string) => {
  return api.get<UserResponse>('/auth/profile/', accessToken
    ? { headers: { Authorization: `Bearer ${accessToken}` } }
    : undefined);
};
