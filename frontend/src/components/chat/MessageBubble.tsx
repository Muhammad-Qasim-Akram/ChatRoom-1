import React, { useEffect, useState } from 'react';
import type { AttachmentDto } from '../../types';
import { getDownloadUrl, getThumbnailUrl } from '../../api/files';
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
                <AttachmentView key={a.id} attachment={a} />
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

function AttachmentView({ attachment }: { attachment: AttachmentDto }) {
  const [thumbnailUrl, setThumbnailUrl] = useState<string | null>(null);
  const [previewUnavailable, setPreviewUnavailable] = useState(false);
  const [downloadError, setDownloadError] = useState('');
  const [downloading, setDownloading] = useState(false);

  useEffect(() => {
    if (attachment.kind !== 'image') return undefined;
    let active = true;
    getThumbnailUrl(attachment.id)
      .then((response) => {
        if (active) setThumbnailUrl(response.url);
      })
      .catch(() => {
        if (active) setPreviewUnavailable(true);
      });
    return () => { active = false; };
  }, [attachment.id, attachment.kind]);

  const handleDownload = async () => {
    setDownloading(true);
    setDownloadError('');
    try {
      const response = await getDownloadUrl(attachment.id);
      window.location.assign(response.url);
    } catch (error) {
      const data = (error as { response?: { data?: { error?: string; detail?: string } } }).response?.data;
      setDownloadError(data?.error || data?.detail || 'Could not download this attachment.');
    } finally {
      setDownloading(false);
    }
  };

  return (
    <div className="message-attachment">
      <button
        type="button"
        className="message-attachment-button"
        onClick={handleDownload}
        disabled={downloading}
        title={`Download ${attachment.name}`}
      >
        {attachment.kind === 'image' && thumbnailUrl
          ? <img className="message-attachment-preview" src={thumbnailUrl} alt={attachment.name} />
          : <span aria-hidden="true">📎</span>}
        <span>
          {downloading ? 'Preparing download…' : attachment.name}
          {attachment.kind !== 'image' && ` · ${formatSize(attachment.size)}`}
          {attachment.kind === 'image' && previewUnavailable && ' · preview unavailable'}
        </span>
      </button>
      {downloadError && <span className="attachment-error" role="alert">{downloadError}</span>}
    </div>
  );
}

function formatSize(bytes: number) {
  if (!bytes) return '0 B';
  const units = ['B', 'KB', 'MB', 'GB'];
  const index = Math.min(units.length - 1, Math.floor(Math.log(bytes) / Math.log(1024)));
  return `${(bytes / Math.pow(1024, index)).toFixed(index === 0 ? 0 : 1)} ${units[index]}`;
}
