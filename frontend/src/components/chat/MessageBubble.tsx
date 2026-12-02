import React from 'react';
import type { AttachmentDto } from '../../types';
import './MessageBubble.css';

interface MessageBubbleProps {
  message: {
    id: number;
    content: string;
    sender_username: string;
    timestamp: string;
    reactions: { emoji: string; username: string }[];
    attachments: AttachmentDto[];
  };
  isOwn: boolean;
  currentUsername: string | null;
  onReaction: (messageId: number, emoji: string) => void;
  onToggleReactionMenu: (messageId: number) => void;
  activeReactionMenu: number | null;
}

export function MessageBubble({
  message,
  isOwn,
  currentUsername,
  onReaction,
  onToggleReactionMenu,
  activeReactionMenu,
}: MessageBubbleProps) {
  const hasReactions = message.reactions && message.reactions.length > 0;
  const isActive = activeReactionMenu === message.id;

  return (
    <div className={`message-row ${isOwn ? 'message-row-own' : 'message-row-other'}`}>
      <div className="message-bubble-wrap">
        <div className={`message-bubble ${isOwn ? 'message-bubble-own' : 'message-bubble-other'}`}>
          <span className="message-content">{message.content}</span>
          {(message.attachments || []).length > 0 && (
            <div className="message-attachments">
              {message.attachments.map((a) => (
                <div key={a.id} className="message-attachment">
                  <span>📎 {a.name}</span>
                </div>
              ))}
            </div>
          )}
        </div>

        <button
          className="react-btn"
          onClick={(e) => {
            e.stopPropagation();
            onToggleReactionMenu(message.id);
          }}
          title="React"
        >
          😊
        </button>

        {isActive && (
          <div className="emoji-picker">
            {['👍', '❤️', '😂', '😮', '😢', '🔥'].map((emoji) => (
              <button
                key={emoji}
                className="emoji-btn"
                onClick={() => onReaction(message.id, emoji)}
              >
                {emoji}
              </button>
            ))}
          </div>
        )}

        {hasReactions && (
          <div className="message-reactions">
            {Object.values(
              message.reactions.reduce(
                (acc: Record<string, { emoji: string; users: string[]; count: number }>, r) => {
                  if (!acc[r.emoji]) acc[r.emoji] = { emoji: r.emoji, users: [], count: 0 };
                  acc[r.emoji].users.push(r.username);
                  acc[r.emoji].count++;
                  return acc;
                },
                {}
              )
            ).map(({ emoji, users, count }) => (
              <button
                key={emoji}
                className={`reaction-chip ${users.includes(currentUsername ?? '') ? 'reaction-chip-own' : ''}`}
                onClick={() => onReaction(message.id, emoji)}
                title={users.join(', ')}
              >
                {emoji} {count}
              </button>
            ))}
          </div>
        )}
      </div>
    </div>
  );
}
