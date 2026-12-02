import React, { useRef } from 'react';
import { Paperclip, Send } from 'lucide-react';
import type { UploadRow, InterruptedUploadSession, PendingAttachment } from '../../types';
import './MessageComposer.css';

interface MessageComposerProps {
  connected: boolean;
  roomName: string;
  inputText: string;
  onInputChange: (value: string) => void;
  onKeyDown: (e: React.KeyboardEvent) => void;
  onSend: () => void;
  onFilesSelected: (files: FileList | null) => void;
  uploads: UploadRow[];
  interruptedUploads: InterruptedUploadSession[];
  pendingAttachments: PendingAttachment[];
  quality: 'standard' | 'original';
  onQualityChange: (quality: 'standard' | 'original') => void;
  error: string;
  onCancelUpload: (key: number) => void;
  onRetryUpload: (key: number) => void;
  onResumeUpload: (session: InterruptedUploadSession, file: File | undefined) => void;
  onDiscardUpload: (session: InterruptedUploadSession) => void;
  onDrop: (e: React.DragEvent) => void;
  onDragOver: (e: React.DragEvent) => void;
  onDragLeave: () => void;
  isDragging: boolean;
}

export function MessageComposer({
  connected,
  roomName,
  inputText,
  onInputChange,
  onKeyDown,
  onSend,
  onFilesSelected,
  uploads,
  interruptedUploads,
  pendingAttachments,
  quality,
  onQualityChange,
  error,
  onCancelUpload,
  onRetryUpload,
  onResumeUpload,
  onDiscardUpload,
  onDrop,
  onDragOver,
  onDragLeave,
  isDragging,
}: MessageComposerProps) {
  const attachInputRef = useRef<HTMLInputElement>(null);

  const canSend = connected && (inputText.trim() || pendingAttachments.length > 0);

  return (
    <div className="composer-area">
      <div className="composer-inner" onDrop={onDrop} onDragOver={onDragOver} onDragLeave={onDragLeave}>
        <div className="upload-quality">
          <span>Image quality:</span>
          <button
            type="button"
            className={quality === 'standard' ? 'quality-option active' : 'quality-option'}
            onClick={() => onQualityChange('standard')}
          >
            Standard
          </button>
          <button
            type="button"
            className={quality === 'original' ? 'quality-option active' : 'quality-option'}
            onClick={() => onQualityChange('original')}
          >
            Original
          </button>
        </div>

        {error && <p className="composer-error" role="alert">{error}</p>}

        {isDragging && (
          <div className="drop-overlay">
            Drop files to attach
          </div>
        )}

        {/* pending uploads */}
        {uploads.length > 0 && (
          <div className="upload-list">
            {uploads.map((u) => (
              <div key={u.key} className="upload-item">
                <span className="upload-name" title={u.name}>{u.name}</span>
                {u.status === 'processing' && <span className="upload-status processing">Compressing…</span>}
                {u.status === 'checking' && (
                  <div className="upload-progress">
                    <div className="upload-progress-track">
                      <div
                        className="upload-progress-bar checking"
                        style={{ width: `${Math.round(u.progress * 100)}%` }}
                      />
                    </div>
                    <button className="cancel-btn" onClick={() => onCancelUpload(u.key)}>Cancel</button>
                  </div>
                )}
                {u.status === 'uploading' && (
                  <div className="upload-progress">
                    <div className="upload-progress-track">
                      <div
                        className="upload-progress-bar uploading"
                        style={{ width: `${Math.round(u.progress * 100)}%` }}
                      />
                    </div>
                    <button className="cancel-btn" onClick={() => onCancelUpload(u.key)}>Cancel</button>
                  </div>
                )}
                {u.status === 'done' && (
                  <span className="upload-status done">
                    {u.dedup ? 'Already on server, sent instantly' : (u.skippedParts ?? 0) > 0
                      ? `Resumed · skipped ${u.skippedParts ?? 0} part(s)`
                      : u.compressed && u.origSize !== undefined && u.finalSize !== undefined
                        ? `${formatSize(u.origSize)} → ${formatSize(u.finalSize)} · ready`
                        : 'ready'}
                  </span>
                )}
                {u.status === 'error' && (
                  <>
                    <span className="upload-status error">{u.error}</span>
                    <button className="cancel-btn" onClick={() => onRetryUpload(u.key)}>Retry</button>
                  </>
                )}
              </div>
            ))}
          </div>
        )}

        {/* interrupted uploads */}
        {interruptedUploads.length > 0 && (
          <div className="interrupted-list">
            {interruptedUploads.map((session) => (
              <div key={session.uploadId} className="interrupted-item">
                <span>Interrupted upload found — select the same file to continue: {session.fileName}</span>
                <label className="select-file">
                  Select file
                  <input
                    type="file"
                    style={{ display: 'none' }}
                    onChange={(event) => {
                      onResumeUpload(session, event.target.files?.[0]);
                      event.target.value = '';
                    }}
                  />
                </label>
                <button className="cancel-btn" onClick={() => onDiscardUpload(session)}>Cancel</button>
              </div>
            ))}
          </div>
        )}

        {/* pending attachment chips */}
        {pendingAttachments.length > 0 && (
          <div className="pending-attachments">
            {pendingAttachments.map((a, i) => (
              <span key={i} className="pending-chip">{a.name}</span>
            ))}
          </div>
        )}

        <div className="input-wrap">
          <button
            className="attach-btn"
            onClick={() => attachInputRef.current?.click()}
            disabled={!connected}
            title="Attach files"
          >
            <Paperclip size={18} />
          </button>
          <input
            ref={attachInputRef}
            type="file"
            multiple
            style={{ display: 'none' }}
            onChange={(e) => {
              onFilesSelected(e.target.files);
              e.target.value = '';
            }}
          />
          <textarea
            value={inputText}
            onChange={(e) => onInputChange(e.target.value)}
            onKeyDown={onKeyDown}
            placeholder={connected ? `Message #${roomName}` : 'Waiting for connection…'}
            disabled={!connected}
            rows={1}
            className="message-input"
          />
          <button className="send-btn" onClick={onSend} disabled={!canSend}>
            <Send size={16} />
          </button>
        </div>
        <p className="input-hint">Enter to send · Shift + Enter for new line · Drop files to attach</p>
      </div>
    </div>
  );
}

function formatSize(bytes: number) {
  if (!bytes) return '0 B';
  const units = ['B', 'KB', 'MB', 'GB'];
  const index = Math.min(units.length - 1, Math.floor(Math.log(bytes) / Math.log(1024)));
  return `${(bytes / Math.pow(1024, index)).toFixed(index === 0 ? 0 : 1)} ${units[index]}`;
}
