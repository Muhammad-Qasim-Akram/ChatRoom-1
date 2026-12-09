import React, { useState, useEffect, useRef } from 'react';
import { useNavigate } from 'react-router-dom';
import { useAuth } from '../../context/AuthContext';
import { getRoom } from '../../api/chat';
import {
  uploadFile,
  abortFile,
  compressImage,
} from '../../api/files';
import type {
  AttachmentDto,
  ClientFrame,
  InterruptedUploadSession,
  PendingAttachment,
  RoomDetailDto,
  ServerFrame,
  UploadRow,
} from '../../types';
import { assertNever } from '../../types';
import { MessageList } from './MessageList';
import { MessageComposer } from './MessageComposer';
import { ConversationHeader } from './ConversationHeader';
import './ConversationView.css';

interface ChatMessage {
  id: number;
  content: string;
  sender_username: string;
  timestamp: string;
  reactions: { emoji: string; username: string }[];
  attachments: AttachmentDto[];
}

interface ServerError {
  message?: string;
  code?: string;
  response?: {
    data?: { error?: string; detail?: string };
    status?: number;
  };
}

interface ConversationViewProps {
  slug: string;
}

export function ConversationView({ slug }: ConversationViewProps) {
  const { user, accessToken } = useAuth();
  const navigate = useNavigate();

  const [room, setRoom] = useState<RoomDetailDto | null>(null);
  const [messages, setMessages] = useState<ChatMessage[]>([]);
  const [inputText, setInputText] = useState<string>('');
  const [connected, setConnected] = useState<boolean>(false);
  const [statusText, setStatusText] = useState<string>('connecting...');
  const [activeReactionMenu, setActiveReactionMenu] = useState<number | null>(null);

  const [uploads, setUploads] = useState<UploadRow[]>([]);
  const [interruptedUploads, setInterruptedUploads] = useState<InterruptedUploadSession[]>([]);
  const [pendingAttachments, setPendingAttachments] = useState<PendingAttachment[]>([]);
  const [dragging, setDragging] = useState<boolean>(false);
  const [quality, setQuality] = useState<'standard' | 'original'>('standard');
  const [sendError, setSendError] = useState<string>('');

  const wsRef = useRef<WebSocket | null>(null);
  const bottomRef = useRef<HTMLDivElement | null>(null);
  const inputRef = useRef<HTMLTextAreaElement | null>(null);
  const uploadKeyRef = useRef<number>(0);
  const filesRef = useRef<Record<number, File>>({});
  const controllersRef = useRef<Record<number, AbortController>>({});
  const uploadIdsRef = useRef<Record<number, number>>({});
  const uploadSessionsRef = useRef<Record<number, InterruptedUploadSession>>({});
  const interruptedUploadsRef = useRef<InterruptedUploadSession[]>([]);
  const uploadStorageKeyRef = useRef<string | null>(null);
  const sentAttachmentsRef = useRef<Record<string, PendingAttachment[]>>({});

  useEffect(() => {
    const loadRoom = async () => {
      try {
        const res = await getRoom(slug);
        setRoom(res.data);
        setMessages(res.data.recent_messages || []);
      } catch (err) {
        if ((err as { response?: { status?: number } }).response?.status === 404) {
          navigate('/rooms');
        }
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
      if (!Array.isArray(sessions) || sessions.some((session) =>
        !session ||
        !Number.isSafeInteger((session as InterruptedUploadSession).uploadId) ||
        typeof (session as InterruptedUploadSession).fileName !== 'string' ||
        !Number.isFinite((session as InterruptedUploadSession).size) ||
        !Number.isFinite((session as InterruptedUploadSession).lastModified) ||
        !Number.isFinite((session as InterruptedUploadSession).partSize) ||
        (session as InterruptedUploadSession).roomId !== room.id ||
        typeof (session as InterruptedUploadSession).uploadName !== 'string' ||
        !Number.isFinite((session as InterruptedUploadSession).uploadSize) ||
        typeof (session as InterruptedUploadSession).compressed !== 'boolean'
      )) {
        throw new Error('Saved upload information is invalid.');
      }
      const validSessions = sessions as InterruptedUploadSession[];
      interruptedUploadsRef.current = validSessions;
      setInterruptedUploads(validSessions);
    } catch (error) {
      setSendError(`Could not restore interrupted uploads: ${(error as Error).message}`);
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
      const data = JSON.parse(event.data) as ServerFrame;

      switch (data.type) {
        case 'message': {
          const clientMessageId = data.client_message_id;
          if (clientMessageId) delete sentAttachmentsRef.current[clientMessageId];
          setSendError('');
          setMessages((prev) => [...prev, {
            id: data.message_id,
            content: data.message,
            sender_username: data.username,
            timestamp: data.timestamp,
            reactions: [],
            attachments: data.attachments || [],
          }]);
          break;
        }
        case 'reaction':
          setMessages((prev) => prev.map((msg) => {
            if (msg.id !== data.message_id) return msg;
            const reactions = msg.reactions || [];
            if (data.action === 'added') {
              const exists = reactions.find((r) => r.username === data.username && r.emoji === data.emoji);
              if (exists) return msg;
              return { ...msg, reactions: [...reactions, { emoji: data.emoji, username: data.username }] };
            } else {
              return { ...msg, reactions: reactions.filter((r) => !(r.username === data.username && r.emoji === data.emoji)) };
            }
          }));
          break;
        case 'message_deleted':
          setMessages((prev) => prev.filter((m) => m.id !== data.message_id));
          break;
        case 'attachment_removed':
          setMessages((prev) => prev.map((m) => ({
            ...m,
            attachments: (m.attachments || []).filter((a) => a.id !== data.attachment_id),
          })));
          break;
        case 'message_error': {
          const clientMessageId = data.client_message_id;
          if (clientMessageId) {
            const failedAttachments = sentAttachmentsRef.current[clientMessageId];
            if (failedAttachments) {
              setPendingAttachments((prev) => [...failedAttachments, ...prev]);
              delete sentAttachmentsRef.current[clientMessageId];
            }
          }
          setSendError(data.code === 'too_many_attachments'
            ? 'Too many files in one message.'
            : 'One or more attached files are no longer available. Please attach them again.');
          break;
        }
        case 'user_join':
        case 'user_leave':
          break;
        default:
          assertNever(data);
      }
    };

    ws.onclose = () => { setConnected(false); setStatusText('disconnected'); };
    ws.onerror = () => setStatusText('connection error');
    return () => ws.close();
  }, [slug, accessToken]);

  useEffect(() => {
    bottomRef.current?.scrollIntoView({ behavior: 'smooth' });
  }, [messages]);

  const persistInterruptedUploads = (sessions: InterruptedUploadSession[]) => {
    const storageKey = uploadStorageKeyRef.current;
    if (!storageKey) throw new Error('Upload storage is not ready.');
    localStorage.setItem(storageKey, JSON.stringify(sessions));
    interruptedUploadsRef.current = sessions;
    setInterruptedUploads(sessions);
  };

  const saveUploadSession = (session: InterruptedUploadSession) => {
    const sessions = interruptedUploadsRef.current.filter((item) => item.uploadId !== session.uploadId);
    persistInterruptedUploads([...sessions, session]);
  };

  const removeUploadSession = (uploadId: number) => {
    const sessions = interruptedUploadsRef.current.filter((item) => item.uploadId !== uploadId);
    persistInterruptedUploads(sessions);
    Object.keys(uploadSessionsRef.current).forEach((key) => {
      if (uploadSessionsRef.current[Number(key)]?.uploadId === uploadId) delete uploadSessionsRef.current[Number(key)];
    });
  };

  const abortSavedSession = async (session: InterruptedUploadSession) => {
    try {
      await abortFile(session.uploadId);
    } catch (error) {
      if ((error as { response?: { status?: number } }).response?.status !== 404 &&
          (error as { response?: { status?: number } }).response?.status !== 410) {
        throw error;
      }
    }
    removeUploadSession(session.uploadId);
  };

  const startUpload = async (file: File, resumeSession: InterruptedUploadSession | null = null) => {
    if (!room) {
      setSendError('Room is still loading. Please try again in a moment.');
      return;
    }
    const key = ++uploadKeyRef.current;
    const isImage = !!(file.type && file.type.startsWith('image/'));
    const controller = new AbortController();
    controllersRef.current[key] = controller;
    setUploads((prev) => [...prev, { key, name: file.name, progress: 0, status: 'checking', isImage }]);
    try {
      let toUpload = file;
      let origSize = file.size;
      let finalSize = file.size;
      let compressed = false;
      const shouldCompress = resumeSession ? resumeSession.compressed : quality === 'standard';
      if (shouldCompress) {
        setUploads((prev) => prev.map((u) => (u.key === key ? { ...u, status: 'processing' } : u)));
        const r = await compressImage(file);
        toUpload = r.file;
        compressed = r.changed;
        origSize = r.origSize ?? file.size;
        finalSize = r.finalSize ?? file.size;
        if (controller.signal.aborted) throw new Error('aborted');
      }
      if (resumeSession &&
          (toUpload.name !== resumeSession.uploadName || toUpload.size !== resumeSession.uploadSize)) {
        await abortSavedSession(resumeSession);
        setUploads((prev) => prev.filter((u) => u.key !== key));
        void startUpload(file);
        return;
      }
      filesRef.current[key] = file;
      if (resumeSession) uploadSessionsRef.current[key] = resumeSession;

      const res = await uploadFile(
        toUpload,
        room.id,
        {
          onProgress: (f) => setUploads((prev) => prev.map((u) => (u.key === key ? { ...u, progress: f, status: 'uploading' } : u))),
          signal: controller.signal,
          onChecking: (f) => setUploads((prev) => prev.map((u) => (u.key === key ? { ...u, progress: f, status: 'checking' } : u))),
          resumeSession,
          onUploadId: (uploadId) => {
            if (controller.signal.aborted) {
              abortFile(uploadId).catch((error) => {
                setSendError((error as { response?: { data?: { error?: string } } }).response?.data?.error || error.message);
              });
              return;
            }
            uploadIdsRef.current[key] = uploadId;
            setUploads((prev) => prev.map((u) => (u.key === key ? { ...u, uploadId } : u)));
          },
          onUploadSession: ({ uploadId, partSize }) => {
            const session: InterruptedUploadSession = {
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
      setUploads((prev) => prev.map((u) => (u.key === key ? {
        ...u, progress: 1, status: 'done', dedup: res.dedup, uploadId: res.uploadId,
        compressed, origSize, finalSize, skippedParts: res.skippedParts,
      } : u)));
      setPendingAttachments((prev) => [...prev, { upload_id: res.uploadId, name: toUpload.name, isImage }]);
    } catch (e) {
      const err = e as ServerError;
      if (err.message === 'aborted') {
        setUploads((prev) => prev.filter((u) => u.key !== key));
      } else if (resumeSession && (err.code === 'resume-mismatch' || err.response?.status === 410)) {
        try {
          if (err.code === 'resume-mismatch') await abortSavedSession(resumeSession);
          else removeUploadSession(resumeSession.uploadId);
          setUploads((prev) => prev.filter((u) => u.key !== key));
          void startUpload(file);
        } catch (abortError) {
          const aerr = abortError as ServerError;
          setSendError(aerr.response?.data?.error || aerr.message || '');
          setUploads((prev) => prev.map((u) => (u.key === key
            ? { ...u, status: 'error', error: aerr.response?.data?.error || aerr.message || '' }
            : u)));
        }
      } else {
        const detail = err.response?.data?.error || err.response?.data?.detail || err.message;
        setUploads((prev) => prev.map((u) => (u.key === key ? { ...u, status: 'error', error: detail } : u)));
      }
    } finally {
      delete controllersRef.current[key];
    }
  };

  const handleFilesSelected = (fileList: FileList | null) => {
    Array.from(fileList || []).forEach((file) => {
      const saved = interruptedUploadsRef.current.find((session) =>
        session.fileName === file.name &&
        session.size === file.size &&
        session.lastModified === file.lastModified
      );
      startUpload(file, saved || null);
    });
  };

  const resumeInterruptedUpload = async (session: InterruptedUploadSession, file: File | undefined) => {
    if (!file) return;
    if (session.fileName !== file.name ||
        session.size !== file.size ||
        session.lastModified !== file.lastModified) {
      try {
        await abortSavedSession(session);
        startUpload(file);
      } catch (error) {
        const err = error as ServerError;
        setSendError(err.response?.data?.error || err.message || '');
      }
      return;
    }
    startUpload(file, session);
  };

  const discardInterruptedUpload = async (session: InterruptedUploadSession) => {
    try {
      await abortSavedSession(session);
    } catch (error) {
      const err = error as ServerError;
      setSendError(err.response?.data?.error || err.message || '');
    }
  };

  const cancelUpload = async (key: number) => {
    controllersRef.current[key]?.abort();
    const u = uploads.find((x) => x.key === key);
    const uploadId = uploadIdsRef.current[key] || u?.uploadId;
    if (uploadId) {
      try {
        await abortFile(uploadId);
        removeUploadSession(uploadId);
      } catch (e) {
        const err = e as ServerError;
        if (err.response?.status === 404 || err.response?.status === 410) {
          removeUploadSession(uploadId);
        } else {
          setSendError(err.response?.data?.error || err.message || '');
          return;
        }
      }
    }
    delete uploadIdsRef.current[key];
    setUploads((prev) => prev.filter((x) => x.key !== key));
  };

  const retryUpload = async (key: number) => {
    const file = filesRef.current[key];
    const upload = uploads.find((x) => x.key === key);
    const session = uploadSessionsRef.current[key] ||
      interruptedUploadsRef.current.find((item) => item.uploadId === upload?.uploadId);
    setUploads((prev) => prev.filter((x) => x.key !== key));
    if (file) startUpload(file, session || null);
  };

  const sendMessage = () => {
    const text = inputText.trim();
    const hasAttachments = pendingAttachments.length > 0;
    if ((!text && !hasAttachments) || !wsRef.current || wsRef.current.readyState !== WebSocket.OPEN) return;
    const clientMessageId = `${Date.now()}-${Math.random().toString(36).slice(2)}`;
    if (hasAttachments) sentAttachmentsRef.current[clientMessageId] = pendingAttachments;
    const frame: ClientFrame = {
      type: 'message',
      message: text,
      client_message_id: clientMessageId,
      attachments: pendingAttachments.map((a) => ({ upload_id: a.upload_id, name: a.name })),
    };
    wsRef.current.send(JSON.stringify(frame));
    setInputText('');
    setPendingAttachments([]);
    setSendError('');
  };

  const sendReaction = (messageId: number, emoji: string) => {
    if (!wsRef.current || wsRef.current.readyState !== WebSocket.OPEN) return;
    const frame: ClientFrame = { type: 'reaction', message_id: messageId, emoji };
    wsRef.current.send(JSON.stringify(frame));
    setActiveReactionMenu(null);
  };

  const handleKeyDown = (e: React.KeyboardEvent) => {
    if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); sendMessage(); }
  };

  const handleDrop = (e: React.DragEvent) => {
    e.preventDefault();
    setDragging(false);
    handleFilesSelected(e.dataTransfer.files);
  };

  const currentUsername = user?.username;

  const handleRoomDeleted = () => {
    // Navigate back to rooms list when room is deleted
    navigate('/rooms');
  };

  const handleRoomLeft = () => {
    // Navigate back to rooms list when user leaves room
    navigate('/rooms');
  };

  return (
    <div className="conversation-view">
      <ConversationHeader
        room={room}
        connected={connected}
        statusText={statusText}
        onBack={() => navigate('/rooms')}
        currentUserId={user?.id ?? 0}
        onRoomDeleted={handleRoomDeleted}
        onRoomLeft={handleRoomLeft}
      />

      <div
        className="message-history"
        onDragOver={(e) => { e.preventDefault(); setDragging(true); }}
        onDragLeave={() => setDragging(false)}
        onDrop={handleDrop}
        style={dragging ? { outline: '2px dashed var(--color-primary)', outlineOffset: '-8px' } : undefined}
      >
        {messages.length === 0 && (
          <div className="message-empty">
            <p>No messages yet.</p>
            <p>Say something.</p>
          </div>
        )}
        <MessageList
          messages={messages}
          currentUsername={currentUsername ?? null}
          onReaction={sendReaction}
          onToggleReactionMenu={(id) => setActiveReactionMenu(activeReactionMenu === id ? null : id)}
          activeReactionMenu={activeReactionMenu}
        />
        <div ref={bottomRef} />
      </div>

      <MessageComposer
        connected={connected}
        roomName={room?.name || slug}
        inputText={inputText}
        onInputChange={setInputText}
        onKeyDown={handleKeyDown}
        onSend={sendMessage}
        onFilesSelected={handleFilesSelected}
        uploads={uploads}
        interruptedUploads={interruptedUploads}
        pendingAttachments={pendingAttachments}
        quality={quality}
        onQualityChange={setQuality}
        error={sendError}
        onCancelUpload={cancelUpload}
        onRetryUpload={retryUpload}
        onResumeUpload={resumeInterruptedUpload}
        onDiscardUpload={discardInterruptedUpload}
        onDrop={handleDrop}
        onDragOver={(e) => { e.preventDefault(); setDragging(true); }}
        onDragLeave={() => setDragging(false)}
        isDragging={dragging}
      />
    </div>
  );
}
