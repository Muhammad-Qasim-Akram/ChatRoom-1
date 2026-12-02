import React from 'react';
import type { AttachmentDto } from '../../types';
import { MessageBubble } from './MessageBubble';
import './MessageList.css';

interface ChatMessage {
  id: number;
  content: string;
  sender_username: string;
  timestamp: string;
  reactions: { emoji: string; username: string }[];
  attachments: AttachmentDto[];
}

interface MessageListProps {
  messages: ChatMessage[];
  currentUsername: string | null;
  onReaction: (messageId: number, emoji: string) => void;
  onToggleReactionMenu: (messageId: number) => void;
  activeReactionMenu: number | null;
}

export function MessageList({
  messages,
  currentUsername,
  onReaction,
  onToggleReactionMenu,
  activeReactionMenu,
}: MessageListProps) {
  if (!messages.length) return null;

  const groups: { username: string; isOwn: boolean; messages: ChatMessage[] }[] = [];
  let currentGroup: { username: string; isOwn: boolean; messages: ChatMessage[] } | null = null;

  for (const msg of messages) {
    const isOwn = msg.sender_username === currentUsername;
    if (currentGroup && currentGroup.username === msg.sender_username) {
      currentGroup.messages.push(msg);
    } else {
      currentGroup = { username: msg.sender_username, isOwn, messages: [msg] };
      groups.push(currentGroup);
    }
  }

  return (
    <div className="message-list">
      {groups.map((group, i) => (
        <div key={i} className={`message-group ${group.isOwn ? 'message-group-own' : ''}`}>
          <div className="message-group-meta">
            <span className="message-group-username">
              {group.isOwn ? 'You' : group.username}
            </span>
            <span className="message-group-time">
              {formatTime(group.messages[0].timestamp)}
            </span>
          </div>
          {group.messages.map((msg) => (
            <div key={msg.id} className="message-row-wrapper">
              <MessageBubble
                message={msg}
                isOwn={group.isOwn}
                currentUsername={currentUsername}
                onReaction={onReaction}
                onToggleReactionMenu={onToggleReactionMenu}
                activeReactionMenu={activeReactionMenu}
              />
            </div>
          ))}
        </div>
      ))}
    </div>
  );
}

function formatTime(timestamp: string) {
  if (!timestamp) return '';
  return new Date(timestamp).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
}
