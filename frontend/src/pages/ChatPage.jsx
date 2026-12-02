import React, { useState, useEffect, useRef } from 'react';
import { useParams, useNavigate } from 'react-router-dom';
import { useAuth } from '../context/AuthContext';
import { getRoom } from '../api/chat';
import { uploadFile, abortFile, getDownloadUrl, getThumbnailUrl, compressImage } from '../api/files';
import './ChatPage.css';

const EMOJIS = ['👍', '❤️', '😂', '😮', '😢', '🔥'];
const INLINE_IMAGE_TYPES = ['image/jpeg', 'image/png', 'image/webp', 'image/gif'];

export default function ChatPage() {
  const { slug } = useParams();
  const { user, accessToken } = useAuth();
  const navigate = useNavigate();

  const [room, setRoom] = useState(null);
  const [messages, setMessages] = useState([]);
  const [inputText, setInputText] = useState('');
  const [connected, setConnected] = useState(false);
  const [statusText, setStatusText] = useState('connecting...');
  const [activeReactionMenu, setActiveReactionMenu] = useState(null);

  // file sharing state
  const [uploads, setUploads] = useState([]); // {key,name,progress,status,error,uploadId}
  const [interruptedUploads, setInterruptedUploads] = useState([]);
  const [pendingAttachments, setPendingAttachments] = useState([]); // {upload_id,name}
  const [dragging, setDragging] = useState(false);
  const [quality, setQuality] = useState('standard'); // 'standard' | 'original'
  const [sendError, setSendError] = useState('');

  const wsRef = useRef(null);
  const bottomRef = useRef(null);
  const inputRef = useRef(null);
  const attachInputRef = useRef(null);
  const uploadKeyRef = useRef(0);
  const filesRef = useRef({}); // key -> File (for retry)
  const controllersRef = useRef({}); // key -> AbortController
  const uploadIdsRef = useRef({});
  const uploadSessionsRef = useRef({});
  const interruptedUploadsRef = useRef([]);
  const uploadStorageKeyRef = useRef(null);
  const sentAttachmentsRef = useRef({});

  useEffect(() => {
    const loadRoom = async () => {
      try {
        const res = await getRoom(slug);
        setRoom(res.data);
        setMessages(res.data.recent_messages || []);
      } catch (err) {
        if (err.response?.status === 404) navigate('/rooms');
      }
    };
    loadRoom();
  }, [slug, navigate]);

  useEffect(() => {
    if (!room?.id || !user?.id) return;
    const storageKey = `chatroom:uploads:${user.id}:${room.id}`;
    uploadStorageKeyRef.current = storageKey;
    try {
      const saved = localStorage.getItem(storageKey);
      const sessions = saved ? JSON.parse(saved) : [];
      if (!Array.isArray(sessions) || sessions.some(session =>
        !session ||
        !Number.isSafeInteger(session.uploadId) ||
        typeof session.fileName !== 'string' ||
        !Number.isFinite(session.size) ||
        !Number.isFinite(session.lastModified) ||
        !Number.isFinite(session.partSize) ||
        session.roomId !== room.id ||
        typeof session.uploadName !== 'string' ||
        !Number.isFinite(session.uploadSize) ||
        typeof session.compressed !== 'boolean'
      )) {
        throw new Error('Saved upload information is invalid.');
      }
      interruptedUploadsRef.current = sessions;
      setInterruptedUploads(sessions);
    } catch (error) {
      setSendError(`Could not restore interrupted uploads: ${error.message}`);
    }
  }, [room?.id, user?.id]);

  useEffect(() => {
    if (!accessToken) return;
    const wsUrl = process.env.REACT_APP_WS_URL || 'ws://localhost:5086';
    const ws = new WebSocket(`${wsUrl}/ws/chat/${slug}/?token=${accessToken}`);
    wsRef.current = ws;

    ws.onopen = () => {
      setConnected(true);
      setStatusText('connected');
      inputRef.current?.focus();
    };

    ws.onmessage = (event) => {
      const data = JSON.parse(event.data);

      if (data.type === 'message') {
        if (data.client_message_id) delete sentAttachmentsRef.current[data.client_message_id];
        setSendError('');
        setMessages(prev => [...prev, {
          id: data.message_id,
          content: data.message,
          sender_username: data.username,
          timestamp: data.timestamp,
          reactions: [],
          attachments: data.attachments || [],
        }]);
      } else if (data.type === 'reaction') {
        setMessages(prev => prev.map(msg => {
          if (msg.id !== data.message_id) return msg;
          const reactions = msg.reactions || [];
          if (data.action === 'added') {
            const exists = reactions.find(r => r.username === data.username && r.emoji === data.emoji);
            if (exists) return msg;
            return { ...msg, reactions: [...reactions, { emoji: data.emoji, username: data.username }] };
          } else {
            return { ...msg, reactions: reactions.filter(r => !(r.username === data.username && r.emoji === data.emoji)) };
          }
        }));
      } else if (data.type === 'message_deleted') {
        // A message was deleted (by its sender): drop it from the view.
        setMessages(prev => prev.filter(m => m.id !== data.message_id));
      } else if (data.type === 'attachment_removed') {
        // A file failed verification: clear just that attachment.
        setMessages(prev => prev.map(m => ({
          ...m,
          attachments: (m.attachments || []).filter(a => a.id !== data.attachment_id),
        })));
      } else if (data.type === 'message_error') {
        const failedAttachments = sentAttachmentsRef.current[data.client_message_id];
        if (failedAttachments) {
          setPendingAttachments(prev => [...failedAttachments, ...prev]);
          delete sentAttachmentsRef.current[data.client_message_id];
        }
        setSendError(data.code === 'too_many_attachments'
          ? 'Too many files in one message.'
          : 'One or more attached files are no longer available. Please attach them again.');
      }
    };

    ws.onclose = () => { setConnected(false); setStatusText('disconnected'); };
    ws.onerror = () => setStatusText('connection error');
    return () => ws.close();
  }, [slug, accessToken]);

  useEffect(() => {
    bottomRef.current?.scrollIntoView({ behavior: 'smooth' });
  }, [messages]);

  // close emoji picker when clicking outside
  useEffect(() => {
    const handler = () => setActiveReactionMenu(null);
    document.addEventListener('click', handler);
    return () => document.removeEventListener('click', handler);
  }, []);

  const persistInterruptedUploads = (sessions) => {
    const storageKey = uploadStorageKeyRef.current;
    if (!storageKey) throw new Error('Upload storage is not ready.');
    localStorage.setItem(storageKey, JSON.stringify(sessions));
    interruptedUploadsRef.current = sessions;
    setInterruptedUploads(sessions);
  };

  const saveUploadSession = (session) => {
    const sessions = interruptedUploadsRef.current.filter(item => item.uploadId !== session.uploadId);
    persistInterruptedUploads([...sessions, session]);
  };

  const removeUploadSession = (uploadId) => {
    const sessions = interruptedUploadsRef.current.filter(item => item.uploadId !== uploadId);
    persistInterruptedUploads(sessions);
    Object.keys(uploadSessionsRef.current).forEach(key => {
      if (uploadSessionsRef.current[key]?.uploadId === uploadId) delete uploadSessionsRef.current[key];
    });
  };

  const abortSavedSession = async (session) => {
    try {
      await abortFile(session.uploadId);
    } catch (error) {
      if (error.response?.status !== 404 && error.response?.status !== 410) throw error;
    }
    removeUploadSession(session.uploadId);
  };

  const startUpload = async (file, resumeSession = null) => {
    if (!room) {
      setSendError('Room is still loading. Please try again in a moment.');
      return;
    }
    const key = ++uploadKeyRef.current;
    const isImage = !!(file.type && file.type.startsWith('image/'));
    const controller = new AbortController();
    controllersRef.current[key] = controller;
    setUploads(prev => [...prev, { key, name: file.name, progress: 0, status: 'checking', isImage }]);
    try {
      // Re-create the same prepared bytes after reload; the selected source file
      // remains the identity used to match the saved browser session.
      let toUpload = file;
      let origSize = file.size;
      let finalSize = file.size;
      let compressed = false;
      const shouldCompress = resumeSession ? resumeSession.compressed : quality === 'standard';
      if (shouldCompress) {
        setUploads(prev => prev.map(u => (u.key === key ? { ...u, status: 'processing' } : u)));
        const r = await compressImage(file);
        toUpload = r.file; compressed = r.changed;
        origSize = r.origSize ?? file.size; finalSize = r.finalSize ?? file.size;
        if (controller.signal.aborted) throw new Error('aborted');
      }
      if (resumeSession &&
          (toUpload.name !== resumeSession.uploadName || toUpload.size !== resumeSession.uploadSize)) {
        await abortSavedSession(resumeSession);
        setUploads(prev => prev.filter(u => u.key !== key));
        void startUpload(file);
        return;
      }
      filesRef.current[key] = file;
      if (resumeSession) uploadSessionsRef.current[key] = resumeSession;

      const res = await uploadFile(
        toUpload,
        room.id,
        {
          onProgress: (f) => setUploads(prev => prev.map(u => (u.key === key ? { ...u, progress: f, status: 'uploading' } : u))),
          signal: controller.signal,
          onChecking: (f) => setUploads(prev => prev.map(u => (u.key === key ? { ...u, progress: f, status: 'checking' } : u))),
          resumeSession,
          onUploadId: (uploadId) => {
          if (controller.signal.aborted) {
            abortFile(uploadId).catch(error => {
              setSendError(error.response?.data?.error || error.message);
            });
            return;
          }
          uploadIdsRef.current[key] = uploadId;
          setUploads(prev => prev.map(u => (u.key === key ? { ...u, uploadId } : u)));
          },
          onUploadSession: ({ uploadId, partSize }) => {
            const session = {
              uploadId,
              fileName: file.name,
              size: file.size,
              lastModified: file.lastModified,
              partSize,
              roomId: room.id,
              uploadName: toUpload.name,
              uploadSize: toUpload.size,
              compressed,
            };
            uploadSessionsRef.current[key] = session;
            saveUploadSession(session);
          },
        },
      );
      delete filesRef.current[key];
      delete uploadIdsRef.current[key];
      if (!res.dedup) removeUploadSession(res.uploadId);
      setUploads(prev => prev.map(u => (u.key === key ? {
        ...u, progress: 1, status: 'done', dedup: res.dedup, uploadId: res.uploadId,
        compressed, origSize, finalSize, skippedParts: res.skippedParts,
      } : u)));
      setPendingAttachments(prev => [...prev, { upload_id: res.uploadId, name: toUpload.name, isImage }]);
    } catch (e) {
      if (e.message === 'aborted') {
        setUploads(prev => prev.filter(u => u.key !== key));
      } else if (resumeSession && (e.code === 'resume-mismatch' || e.response?.status === 410)) {
        try {
          if (e.code === 'resume-mismatch') await abortSavedSession(resumeSession);
          else removeUploadSession(resumeSession.uploadId);
          setUploads(prev => prev.filter(u => u.key !== key));
          void startUpload(file);
        } catch (abortError) {
          setSendError(abortError.response?.data?.error || abortError.message);
          setUploads(prev => prev.map(u => (u.key === key
            ? { ...u, status: 'error', error: abortError.response?.data?.error || abortError.message }
            : u)));
        }
      } else {
        const detail = e.response?.data?.error || e.response?.data?.detail || e.message;
        setUploads(prev => prev.map(u => (u.key === key ? { ...u, status: 'error', error: detail } : u)));
      }
    } finally {
      delete controllersRef.current[key];
    }
  };

  const handleFilesSelected = (fileList) => {
    Array.from(fileList || []).forEach(file => {
      const saved = interruptedUploadsRef.current.find(session =>
        session.fileName === file.name &&
        session.size === file.size &&
        session.lastModified === file.lastModified
      );
      startUpload(file, saved || null);
    });
  };

  const resumeInterruptedUpload = async (session, file) => {
    if (!file) return;
    if (session.fileName !== file.name ||
        session.size !== file.size ||
        session.lastModified !== file.lastModified) {
      try {
        await abortSavedSession(session);
        startUpload(file);
      } catch (error) {
        setSendError(error.response?.data?.error || error.message);
      }
      return;
    }
    startUpload(file, session);
  };

  const discardInterruptedUpload = async (session) => {
    try {
      await abortSavedSession(session);
    } catch (error) {
      setSendError(error.response?.data?.error || error.message);
    }
  };

  const cancelUpload = async (key) => {
    controllersRef.current[key]?.abort();
    const u = uploads.find(x => x.key === key);
    const uploadId = uploadIdsRef.current[key] || u?.uploadId;
    if (uploadId) {
      try {
        await abortFile(uploadId);
        removeUploadSession(uploadId);
      } catch (e) {
        if (e.response?.status === 404 || e.response?.status === 410) removeUploadSession(uploadId);
        else {
          setSendError(e.response?.data?.error || e.message);
          return;
        }
      }
    }
    delete uploadIdsRef.current[key];
    setUploads(prev => prev.filter(x => x.key !== key));
  };

  const retryUpload = async (key) => {
    const file = filesRef.current[key];
    const upload = uploads.find(x => x.key === key);
    const session = uploadSessionsRef.current[key] ||
      interruptedUploadsRef.current.find(item => item.uploadId === upload?.uploadId);
    setUploads(prev => prev.filter(x => x.key !== key));
    if (file) startUpload(file, session || null);
  };

  const sendMessage = () => {
    const text = inputText.trim();
    const hasAttachments = pendingAttachments.length > 0;
    if ((!text && !hasAttachments) || !wsRef.current || wsRef.current.readyState !== WebSocket.OPEN) return;
    const clientMessageId = `${Date.now()}-${Math.random().toString(36).slice(2)}`;
    if (hasAttachments) sentAttachmentsRef.current[clientMessageId] = pendingAttachments;
    wsRef.current.send(JSON.stringify({
      type: 'message',
      message: text,
      client_message_id: clientMessageId,
      attachments: pendingAttachments.map(a => ({ upload_id: a.upload_id, name: a.name })),
    }));
    setInputText('');
    setPendingAttachments([]);
    setSendError('');
  };

  const sendReaction = (messageId, emoji) => {
    if (!wsRef.current || wsRef.current.readyState !== WebSocket.OPEN) return;
    wsRef.current.send(JSON.stringify({ type: 'reaction', message_id: messageId, emoji }));
    setActiveReactionMenu(null);
  };

  const handleKeyDown = (e) => {
    if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); sendMessage(); }
  };

  const handleDrop = (e) => {
    e.preventDefault();
    setDragging(false);
    handleFilesSelected(e.dataTransfer.files);
  };

  const groupedMessages = groupMessages(messages);
  const currentUsername = user?.username;
  const canSend = connected && (inputText.trim() || pendingAttachments.length > 0);

  return (
    <div className="chat-page">
      <header className="chat-header">
        <div className="chat-header-left">
          <button className="back-btn" onClick={() => navigate('/rooms')}>←</button>
          <span className="chat-room-name"># {room?.name || slug}</span>
        </div>

        <div className="chat-status">
          <span className={`status-dot ${connected ? 'online' : 'offline'}`}></span>
          <span className="status-text">{statusText}</span>
        </div>
      </header>

      <div
        className="chat-messages"
        onDragOver={e => { e.preventDefault(); setDragging(true); }}
        onDragLeave={() => setDragging(false)}
        onDrop={handleDrop}
        style={dragging ? { outline: '2px dashed #8fd', outlineOffset: '-8px' } : undefined}
      >
        {messages.length === 0 && (
          <div className="chat-empty"><p>no messages yet.</p><p>say something.</p></div>
        )}

        {groupedMessages.map((group, i) => (
          <div key={i} className={`msg-group ${group.isOwn ? 'own-group' : ''}`}>
            <div className="msg-meta">
              <span className={`msg-username ${group.isOwn ? 'own' : ''}`}>
                {group.isOwn ? 'you' : group.username}
              </span>
              <span className="msg-time">{formatTime(group.messages[0].timestamp)}</span>
            </div>

            {group.messages.map((msg) => (
              <div key={msg.id} className="msg-row">
                <div className="msg-bubble-wrap">
                  <div className={`msg-bubble ${group.isOwn ? 'own' : ''}`}>
                    {msg.content}
                    {(msg.attachments || []).length > 0 && (
                      <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6, marginTop: msg.content ? 6 : 0 }}>
                        {msg.attachments.map(a => <AttachmentView key={a.id} att={a} />)}
                      </div>
                    )}
                  </div>

                  {/* always visible emoji button */}
                  <button
                    className="react-btn"
                    onClick={(e) => {
                      e.stopPropagation();
                      setActiveReactionMenu(activeReactionMenu === msg.id ? null : msg.id);
                    }}
                    title="react"
                  >
                    😊
                  </button>
                </div>

                {/* emoji picker */}
                {activeReactionMenu === msg.id && (
                  <div
                    className={`emoji-picker ${group.isOwn ? 'own-picker' : ''}`}
                    onClick={e => e.stopPropagation()}
                  >
                    {EMOJIS.map(emoji => (
                      <button key={emoji} className="emoji-btn" onClick={() => sendReaction(msg.id, emoji)}>
                        {emoji}
                      </button>
                    ))}
                  </div>
                )}

                {/* reactions display */}
                {msg.reactions && msg.reactions.length > 0 && (
                  <div className="msg-reactions">
                    {groupReactions(msg.reactions).map(({ emoji, users, count }) => (
                      <button
                        key={emoji}
                        className={`reaction-chip ${users.includes(currentUsername) ? 'own-reaction' : ''}`}
                        onClick={() => sendReaction(msg.id, emoji)}
                        title={users.join(', ')}
                      >
                        {emoji} {count}
                      </button>
                    ))}
                  </div>
                )}
              </div>
            ))}
          </div>
        ))}

        <div ref={bottomRef} />
      </div>

      <div className="chat-input-area">
        <div style={{ display: 'flex', gap: 8, alignItems: 'center', marginBottom: 6, fontSize: 12, color: '#aaa' }}>
          <span>image quality for new uploads:</span>
          <button onClick={() => setQuality('standard')} style={quality === 'standard' ? activeChip : chipStyle}>Standard</button>
          <button onClick={() => setQuality('original')} style={quality === 'original' ? activeChip : chipStyle}>Original</button>
        </div>
        {/* pending uploads */}
        {uploads.length > 0 && (
          <div style={{ display: 'flex', flexDirection: 'column', gap: 4, marginBottom: 6 }}>
            {uploads.map(u => (
              <div key={u.key} style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 12 }}>
                <span style={{ minWidth: 120, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{u.name}</span>
                {u.status === 'processing' && <span style={{ color: '#fd8' }}>Compressing...</span>}
                {u.status === 'checking' && (
                  <>
                    <div style={{ flex: 1, height: 6, background: '#333', borderRadius: 3, overflow: 'hidden' }}>
                      <div style={{ width: `${Math.round(u.progress * 100)}%`, height: '100%', background: '#fd8' }} />
                    </div>
                    <button onClick={() => cancelUpload(u.key)} style={chipBtn}>cancel</button>
                  </>
                )}
                {u.status === 'uploading' && (
                  <>
                    <div style={{ flex: 1, height: 6, background: '#333', borderRadius: 3, overflow: 'hidden' }}>
                      <div style={{ width: `${Math.round(u.progress * 100)}%`, height: '100%', background: '#8fd' }} />
                    </div>
                    <button onClick={() => cancelUpload(u.key)} style={chipBtn}>cancel</button>
                  </>
                )}
                {u.status === 'done' && (
                  <span style={{ color: '#8fd' }}>
                    {u.dedup
                      ? 'Already on server, sent instantly'
                      : u.skippedParts > 0
                        ? `Resumed · skipped ${u.skippedParts} part(s) · ready`
                        : u.compressed
                          ? `${formatSize(u.origSize)} → ${formatSize(u.finalSize)} · ready`
                          : 'ready'}
                  </span>
                )}
                {u.status === 'error' && (
                  <>
                    <span style={{ color: '#f88' }}>{u.error}</span>
                    <button onClick={() => retryUpload(u.key)} style={chipBtn}>retry</button>
                  </>
                )}
              </div>
            ))}
          </div>
        )}

        {interruptedUploads.length > 0 && (
          <div style={{ display: 'flex', flexDirection: 'column', gap: 4, marginBottom: 6 }}>
            {interruptedUploads.map(session => (
              <div key={session.uploadId} style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 12 }}>
                <span>Interrupted upload found, select the same file to continue: {session.fileName}</span>
                <label style={{ ...chipStyle, color: '#ddd', cursor: 'pointer' }}>
                  select file
                  <input
                    type="file"
                    style={{ display: 'none' }}
                    onChange={event => {
                      resumeInterruptedUpload(session, event.target.files?.[0]);
                      event.target.value = '';
                    }}
                  />
                </label>
                <button onClick={() => discardInterruptedUpload(session)} style={chipBtn}>cancel</button>
              </div>
            ))}
          </div>
        )}

        {/* pending attachment chips */}
        {pendingAttachments.length > 0 && (
          <div style={{ display: 'flex', flexWrap: 'wrap', gap: 6, marginBottom: 6 }}>
            {pendingAttachments.map((a, i) => (
              <span key={i} style={chipStyle}>{a.name}</span>
            ))}
          </div>
        )}
        {sendError && <p role="alert" style={{ color: '#f88', fontSize: 12, margin: '0 0 6px' }}>{sendError}</p>}

        <div className="chat-input-wrap">
          <button
            className="attach-btn"
            onClick={() => attachInputRef.current?.click()}
            disabled={!connected || !room}
            title="attach files"
            style={{ background: 'transparent', border: 'none', color: '#aaa', cursor: 'pointer', fontSize: 18 }}
          >
            📎
          </button>
          <input
            ref={attachInputRef}
            type="file"
            multiple
            style={{ display: 'none' }}
            onChange={e => { handleFilesSelected(e.target.files); e.target.value = ''; }}
          />
          <textarea
            ref={inputRef}
            value={inputText}
            onChange={e => setInputText(e.target.value)}
            onKeyDown={handleKeyDown}
            placeholder={connected ? `message #${room?.name || slug}` : 'waiting for connection...'}
            disabled={!connected}
            rows={1}
            className="chat-input"
          />
          <button className="send-btn" onClick={sendMessage} disabled={!canSend}>
            send
          </button>
        </div>
        <p className="input-hint">enter to send · shift+enter for new line · drop files to attach</p>
      </div>
    </div>
  );
}

const chipStyle = { background: '#2a2a2a', border: '1px solid #444', borderRadius: 12, padding: '2px 8px', fontSize: 12 };
const activeChip = { background: '#8fd', color: '#000', border: '1px solid #8fd', borderRadius: 12, padding: '2px 8px', fontSize: 12, cursor: 'pointer' };
const chipBtn = { background: 'transparent', border: '1px solid #555', borderRadius: 8, color: '#ccc', cursor: 'pointer', fontSize: 11, padding: '1px 6px' };

// One rendered attachment: inline image preview, or a download button with size.
function AttachmentView({ att }) {
  const [url, setUrl] = useState(null);
  const [downloadError, setDownloadError] = useState('');
  const isInlineImage = att.kind === 'image' && INLINE_IMAGE_TYPES.includes(att.mime);

  useEffect(() => {
    if (!isInlineImage) return;
    let active = true;
    getThumbnailUrl(att.id)
      .then(r => { if (active) setUrl(r.url); })
      .catch(e => {
        if (active) setDownloadError(e.response?.data?.error || e.message);
      });
    return () => { active = false; };
  }, [att.id, isInlineImage]);

  const openDownload = async () => {
    try {
      const r = await getDownloadUrl(att.id);
      window.open(r.url, '_blank', 'noopener');
    } catch (e) {
      setDownloadError(e.response?.data?.error || e.message);
    }
  };

  if (isInlineImage && url) {
    return <img src={url} alt={att.name} style={{ maxWidth: 220, maxHeight: 220, borderRadius: 6, display: 'block' }} />;
  }

  return (
    <span>
      <button onClick={openDownload} style={{ ...chipStyle, display: 'flex', alignItems: 'center', gap: 6 }}>
        <span>📄 {att.name}</span>
        <span style={{ color: '#888' }}>({formatSize(att.size)})</span>
      </button>
      {downloadError && <span role="alert" style={{ color: '#f88', fontSize: 11 }}>{downloadError}</span>}
    </span>
  );
}

function groupMessages(messages) {
  if (!messages.length) return [];
  const savedUser = localStorage.getItem('user');
  const currentUsername = savedUser ? JSON.parse(savedUser).username : null;
  const groups = [];
  let currentGroup = null;
  for (const msg of messages) {
    const isOwn = msg.sender_username === currentUsername;
    if (currentGroup && currentGroup.username === msg.sender_username) {
      currentGroup.messages.push(msg);
    } else {
      currentGroup = { username: msg.sender_username, isOwn, messages: [msg] };
      groups.push(currentGroup);
    }
  }
  return groups;
}

function groupReactions(reactions) {
  const map = {};
  for (const r of reactions) {
    if (!map[r.emoji]) { map[r.emoji] = { emoji: r.emoji, users: [], count: 0 }; }
    map[r.emoji].users.push(r.username);
    map[r.emoji].count++;
  }
  return Object.values(map);
}

function formatTime(timestamp) {
  if (!timestamp) return '';
  return new Date(timestamp).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
}

function formatSize(bytes) {
  if (!bytes) return '0 B';
  const units = ['B', 'KB', 'MB', 'GB'];
  const i = Math.min(units.length - 1, Math.floor(Math.log(bytes) / Math.log(1024)));
  return `${(bytes / Math.pow(1024, i)).toFixed(i === 0 ? 0 : 1)} ${units[i]}`;
}