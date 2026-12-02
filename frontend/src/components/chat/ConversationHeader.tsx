import React from 'react';
import { Phone, Video, Search, MoreVertical, ArrowLeft, Users, MessageSquare } from 'lucide-react';
import type { RoomDetailDto } from '../../types';
import './ConversationHeader.css';

interface ConversationHeaderProps {
  room: RoomDetailDto | null;
  connected: boolean;
  statusText: string;
  onBack: () => void;
}

export function ConversationHeader({ room, connected, statusText, onBack }: ConversationHeaderProps) {
  const isDirect = room?.type === 'direct';
  const AvatarIcon = isDirect ? Users : MessageSquare;

  return (
    <header className="conversation-header">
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

      <div className="header-actions">
        <button className="icon-btn" title="Search conversation">
          <Search size={18} />
        </button>
        <button className="icon-btn call-btn voice" title="Voice call">
          <Phone size={18} />
        </button>
        <button className="icon-btn call-btn video" title="Video call">
          <Video size={18} />
        </button>
        <button className="icon-btn" title="More options">
          <MoreVertical size={18} />
        </button>
      </div>
    </header>
  );
}
