import React from 'react';
import { NavLink } from 'react-router-dom';
import { MessageSquare, Users, Clock } from 'lucide-react';
import type { RoomDto } from '../../types';
import './ConversationItem.css';

interface ConversationItemProps {
  room: RoomDto;
  active: boolean;
  unreadCount: number;
  muted: boolean;
  online?: boolean;
}

export function ConversationItem({ room, active, unreadCount, muted, online }: ConversationItemProps) {
  const isDirect = room.type === 'direct';
  const AvatarIcon = isDirect ? Users : MessageSquare;
  const hasActivity = unreadCount > 0;

  return (
    <NavLink
      to={`/rooms/${room.slug}`}
      end={false}
      className={({ isActive: navActive }) =>
        `conversation-item ${active || navActive ? 'conversation-item-active' : ''}`}
    >
      <div className="conversation-avatar">
        <AvatarIcon size={24} className="avatar-icon" />
        {online && isDirect && (
          <span className="online-indicator" />
        )}
      </div>
      <div className="conversation-body">
        <div className="conversation-header-row">
          <span className="conversation-name">{room.name}</span>
          {muted && (
            <span className="muted-badge" title="Muted">
              <span className="muted-icon">🔇</span>
            </span>
          )}
          {hasActivity && (
            <span className="unread-badge">{unreadCount}</span>
          )}
        </div>
        <div className="conversation-meta-row">
          <span className="conversation-preview">
            {isDirect ? 'direct message' : `${room.message_count} messages · ${room.members_count} members`}
            {room.type === 'private' ? '  ·  private' : ''}
          </span>
          <span className="conversation-time">
            <Clock size={12} className="meta-icon" />
          </span>
        </div>
      </div>
      <span className="conversation-arrow">→</span>
    </NavLink>
  );
}
