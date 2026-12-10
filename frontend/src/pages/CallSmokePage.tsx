import React, { useEffect, useMemo, useState } from 'react';
import axios from 'axios';
import { LiveKitRoom, VideoConference } from '@livekit/components-react';
import api from '../api/api';
import { useAuth } from '../context/AuthContext';
import { useUserRealtime } from '../context/UserRealtimeContext';
import type { CallDto, CallTokenResponse, CallType, UserCallRinging } from '../types';

function getErrorMessage(error: unknown): string {
  if (axios.isAxiosError<{ error?: string; detail?: string }>(error)) {
    return error.response?.data.error ?? error.response?.data.detail ?? error.message;
  }
  return error instanceof Error ? error.message : 'An unexpected error occurred.';
}

export default function CallSmokePage() {
  const { user } = useAuth();
  const { connected, clientId, frames } = useUserRealtime();
  const [roomSlug, setRoomSlug] = useState('');
  const [callType, setCallType] = useState<CallType>('video');
  const [call, setCall] = useState<CallDto | null>(null);
  const [credentials, setCredentials] = useState<CallTokenResponse | null>(null);
  const [status, setStatus] = useState('Ready');
  const [busy, setBusy] = useState(false);
  const [dismissedCallId, setDismissedCallId] = useState<string | null>(null);

  const incomingCall = useMemo(
    () => frames.reduce<UserCallRinging | null>((current, frame) => {
      if (frame.type === 'call_ringing') {
        return dismissedCallId === frame.call_id ? current : frame;
      }
      if (frame.type === 'call_ended' || frame.type === 'call_answered_elsewhere') {
        if (frame.call_id === current?.call_id) return null;
      }
      return current;
    }, null),
    [dismissedCallId, frames]
  );

  const joinCall = async (callId: string) => {
    const response = await api.post<CallTokenResponse>(`/calls/${callId}/token`);
    setCredentials(response.data);
  };

  const startCall = async () => {
    setBusy(true);
    setStatus('Starting call…');
    try {
      const response = await api.post<CallDto>('/calls', {
        room_slug: roomSlug.trim(),
        type: callType,
      });
      setCall(response.data);
      setStatus('Call started. Requesting LiveKit token…');
      await joinCall(response.data.id);
      setStatus('Connecting to LiveKit…');
    } catch (error) {
      setStatus(getErrorMessage(error));
    } finally {
      setBusy(false);
    }
  };

  const answerCall = async (ringing: UserCallRinging) => {
    setBusy(true);
    setStatus('Answering call…');
    try {
      const response = await api.post<CallDto>(`/calls/${ringing.call_id}/answer`, {
        client_id: clientId,
      });
      setCall(response.data);
      setStatus('Call answered. Requesting LiveKit token…');
      await joinCall(ringing.call_id);
      setStatus('Connecting to LiveKit…');
    } catch (error) {
      setStatus(getErrorMessage(error));
    } finally {
      setBusy(false);
    }
  };

  const endCall = async () => {
    if (!call) return;
    setBusy(true);
    try {
      await api.post(`/calls/${call.id}/end`, { for_all: true });
      setCredentials(null);
      setCall(null);
      setStatus('Call ended for everyone.');
    } catch (error) {
      setStatus(getErrorMessage(error));
    } finally {
      setBusy(false);
    }
  };

  useEffect(() => {
    const latest = frames[frames.length - 1];
    if (latest?.type === 'call_ended' && latest.call_id === call?.id) {
      setCredentials(null);
      setCall(null);
      setStatus(`Call ended (${latest.status}).`);
    }
  }, [call?.id, frames]);

  return (
    <main style={{ maxWidth: 960, margin: '2rem auto', padding: '0 1rem' }}>
      <h1>Manual LiveKit call check</h1>
      <p>Development-only smoke harness. Use two signed-in browser sessions in a direct room.</p>
      <p>User realtime: {connected ? 'connected' : 'disconnected'} · {status}</p>

      <section aria-label="Start a direct call">
        <label>
          Direct room slug
          <input
            value={roomSlug}
            onChange={(event) => setRoomSlug(event.target.value)}
            disabled={busy || Boolean(credentials)}
          />
        </label>
        <label>
          Call type
          <select
            value={callType}
            onChange={(event) => setCallType(event.target.value as CallType)}
            disabled={busy || Boolean(credentials)}
          >
            <option value="video">Video</option>
            <option value="audio">Audio</option>
          </select>
        </label>
        <button type="button" onClick={startCall} disabled={busy || !connected || !roomSlug.trim()}>
          Start and join
        </button>
      </section>

      {incomingCall && incomingCall.call_id !== dismissedCallId && (
        <section aria-label="Incoming call">
          <h2>Incoming {incomingCall.call_type} call</h2>
          <p>{incomingCall.caller_username} · room {incomingCall.room_slug}</p>
          <button type="button" onClick={() => answerCall(incomingCall)} disabled={busy}>
            Answer and join
          </button>
        </section>
      )}

      {call && (
        <section aria-label="Current call">
          <p>Call ID: {call.id}</p>
          <p>LiveKit room name: {call.id}</p>
          {call.started_by === user?.id && (
            <button type="button" onClick={endCall} disabled={busy}>
              End for everyone
            </button>
          )}
        </section>
      )}

      {credentials && (
        <LiveKitRoom
          serverUrl={credentials.server_url}
          token={credentials.token}
          connect
          audio
          video={call?.type === 'video'}
          onConnected={() => setStatus('Connected to LiveKit.')}
          onDisconnected={() => setStatus('Disconnected from LiveKit.')}
          onError={(error) => setStatus(error.message)}
        >
          <VideoConference />
        </LiveKitRoom>
      )}

      <details>
        <summary>Recent user-channel frames</summary>
        <pre>{frames.slice(-8).map((frame) => JSON.stringify(frame)).join('\n')}</pre>
      </details>
    </main>
  );
}
