import api from './api';
import type { CallDto, CallTokenResponse, StartCallRequest } from '../types';

export const startCall = (request: StartCallRequest) => {
  return api.post<CallDto>('/calls', request);
};

export const getCallToken = (callId: string) => {
  return api.post<CallTokenResponse>(`/calls/${callId}/token`);
};

export const answerCall = (callId: string, clientId: string) => {
  return api.post<CallDto>(`/calls/${callId}/answer`, { client_id: clientId });
};

export const declineCall = (callId: string) => {
  return api.post(`/calls/${callId}/decline`);
};

export const endCall = (callId: string, forAll: boolean) => {
  return api.post(`/calls/${callId}/end`, { for_all: forAll });
};