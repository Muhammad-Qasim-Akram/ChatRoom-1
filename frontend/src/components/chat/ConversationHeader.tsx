import React, { useState, useEffect } from 'react';
import { ArrowLeft, Users, MessageSquare, Phone, Video, X, Loader2 } from 'lucide-react';
import { useAuth } from '../../context/AuthContext';
import { useUserRealtime } from '../../context/UserRealtimeContext';
import { startCall, getCallToken, answerCall, endCall, declineCall } from '../../api/calls';
import { RoomMemberManagement } from './RoomMemberManagement';
import type { RoomDetailDto, UserCallRinging } from '../../types';
import './ConversationHeader.css';

interface ConversationHeaderProps {
  room: RoomDetailDto | null;
  connected: boolean;
  statusText: string;
  onBack: () => void;
  currentUserId: number;
  onRoomDeleted: () => void;
  onRoomLeft: () => void;
}

export function ConversationHeader({ room, connected, statusText, onBack, currentUserId, onRoomDeleted, onRoomLeft }: ConversationHeaderProps) {
  const isDirect = room?.type === 'direct';
  const isPrivateOrPublic = room?.type === 'private' || room?.type === 'public';
  const AvatarIcon = isDirect ? Users : MessageSquare;
  const { user: _user, accessToken } = useAuth();
  const { connected: userConnected, clientId, frames } = useUserRealtime();
  const [callState, setCallState] = useState<'idle' | 'ringing' | 'connecting' | 'active'>('idle');
  const [incomingCall, setIncomingCall] = useState<UserCallRinging | null>(null);
  const [outgoingCall, setOutgoingCall] = useState<{ callId: string; type: 'audio' | 'video' } | null>(null);
  const [error, setError] = useState<string>('');

  const dismissedCallIdsRef = React.useRef<Set<string>>(new Set());

  useEffect(() => {
    if (!userConnected || !frames.length) return;

    const latestRing = [...frames].reverse().find(
      (f): f is UserCallRinging => f.type === 'call_ringing' && !dismissedCallIdsRef.current.has(f.call_id)
    );
    if (latestRing) {
      setIncomingCall(latestRing);
      setCallState('ringing');
    }
  }, [frames, userConnected]);

  useEffect(() => {
    if (!frames.length) return;

    const latestEnded = [...frames].reverse().find(
      (f) => f.type === 'call_ended' && outgoingCall && f.call_id === outgoingCall.callId
    );
    if (latestEnded && callState !== 'idle') {
      setCallState('idle');
      setOutgoingCall(null);
      setIncomingCall(null);
    }

    const answeredElsewhere = [...frames].reverse().find(
      (f) => f.type === 'call_answered_elsewhere' && incomingCall && f.call_id === incomingCall.call_id
    );
    if (answeredElsewhere) {
      setCallState('idle');
      setIncomingCall(null);
    }
  }, [frames, callState, outgoingCall, incomingCall]);

  const handleStartCall = async (type: 'audio' | 'video') => {
    if (!room || !accessToken) return;
    setError('');
    setCallState('connecting');
    try {
      const res = await startCall({ room_slug: room.slug, type });
      setOutgoingCall({ callId: res.data.id, type });
      await getCallToken(res.data.id);
      setCallState('active');
    } catch (err: unknown) {
      const message = err instanceof Error ? err.message : 'Failed to start call';
      setError(message);
      setCallState('idle');
    }
  };

  const handleAnswerCall = async () => {
    if (!incomingCall || !accessToken) return;
    setError('');
    setCallState('connecting');
    try {
      const res = await answerCall(incomingCall.call_id, clientId);
      await getCallToken(res.data.id);
      setOutgoingCall({ callId: res.data.id, type: incomingCall.call_type });
      setCallState('active');
      dismissedCallIdsRef.current.add(incomingCall.call_id);
      setIncomingCall(null);
    } catch (err: unknown) {
      const message = err instanceof Error ? err.message : 'Failed to answer call';
      setError(message);
      setCallState('idle');
    }
  };

  const handleDeclineCall = async () => {
    if (!incomingCall) return;
    try {
      await declineCall(incomingCall.call_id);
    } catch {
      // ignore
    }
    dismissedCallIdsRef.current.add(incomingCall.call_id);
    setIncomingCall(null);
    setCallState('idle');
  };

  const handleEndCall = async () => {
    if (!outgoingCall) return;
    try {
      await endCall(outgoingCall.callId, true);
    } catch {
      // ignore
    }
    setCallState('idle');
    setOutgoingCall(null);
  };

  if (incomingCall && callState === 'ringing') {
    return (
      <header className="room-header">
        <div className="header-left">
          <button className="back-btn" onClick={onBack}>
            <ArrowLeft size={18} />
          </button>
          <div className="room-identity">
            <div className="room-avatar">
              <AvatarIcon size={24} className="avatar-icon" />
            </div>
            <div className="room-name-wrap">
              <span className="room-name">{room?.name || 'Conversation'}</span>
              <span className="room-type">Incoming {incomingCall.call_type} call</span>
            </div>
          </div>
        </div>

        <div className="header-actions call-ringing">
          <button className="call-btn decline" onClick={handleDeclineCall}>
            <X size={18} /> Decline
          </button>
          <button className="call-btn answer" onClick={handleAnswerCall}>
            <Phone size={18} /> Answer
          </button>
        </div>
      </header>
    );
  }

  return (
    <header className="room-header">
      <div className="header-left">
        <button className="back-btn" onClick={onBack}>
          <ArrowLeft size={18} />
        </button>
        <div className="room-identity">
          <div className="room-avatar">
            <AvatarIcon size={24} className="avatar-icon" />
          </div>
          <div className="room-name-wrap">
            <span className="room-name">{room?.name || 'Conversation'}</span>
            <span className="room-type">{isDirect ? 'Direct message' : (room?.type === 'private' ? 'Private room' : 'Public room')}</span>
          </div>
        </div>
      </div>

      <div className="header-status">
        <span className={`status-dot ${connected ? 'online' : 'offline'}`}></span>
        <span className="status-text">{statusText}</span>
      </div>

      {isDirect && callState === 'idle' && userConnected && (
        <div className="header-actions call-buttons">
          <button
            className="call-btn audio"
            onClick={() => handleStartCall('audio')}
            title="Start audio call"
            aria-label="Start audio call"
          >
            <Phone size={18} />
          </button>
          <button
            className="call-btn video"
            onClick={() => handleStartCall('video')}
            title="Start video call"
            aria-label="Start video call"
          >
            <Video size={18} />
          </button>
        </div>
      )}

      {(callState === 'connecting' || callState === 'active') && outgoingCall && (
        <div className="header-actions call-active">
          {callState === 'connecting' && <Loader2 size={18} className="spinner" />}
          <span className="call-status">
            {callState === 'connecting' ? 'Connecting…' : `${outgoingCall.type} call in progress`}
          </span>
          <button className="call-btn end" onClick={handleEndCall}>
            <X size={18} /> End
          </button>
        </div>
      )}

      {isPrivateOrPublic && room && (
        <RoomMemberManagement
          room={room}
          currentUserId={currentUserId}
          onRoomDeleted={onRoomDeleted}
          onRoomLeft={onRoomLeft}
        />
      )}

      {error && <div className="call-error">{error}</div>}
    </header>
  );
}
