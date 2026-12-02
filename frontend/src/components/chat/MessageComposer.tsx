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
  const inputRef = useRef<HTMLTextAreaElement>(null);

  const canSend = connected && (inputText.trim() || pendingAttachments.length > 0);

  return (
    <div className="composer-area">
      <div className="composer-inner" onDrop={onDrop} onDragOver={onDragOver} onDragLeave={onDragLeave}>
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
                    {u.dedup ? 'Already on server, sent instantly' : u.skippedParts ?? 0 > 0
                      ? `Resumed · skipped ${u.skippedParts ?? 0} part(s)`
                      : u.compressed
                        ? `Compressed ${u.compressed}`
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
            ref={inputRef}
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
