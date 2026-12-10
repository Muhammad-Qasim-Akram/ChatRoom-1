import React, { useState, useEffect } from 'react';
import { useNavigate } from 'react-router-dom';
import { Bell, Plus } from 'lucide-react';
import {
  getRooms,
  createRoom,
  joinRoom,
  getUnreadCount,
  markNotificationsRead,
  getNotifications,
  searchUsers,
} from '../api/chat';
import { useUserRealtime } from '../context/UserRealtimeContext';
import type { RoomDto, NotificationDto, UserSearchResultDto, UserNotification } from '../types';
import './RoomsPage.css';

export default function RoomsPage() {
  const [rooms, setRooms] = useState<RoomDto[]>([]);
  const [newRoomName, setNewRoomName] = useState<string>('');
  const [roomType, setRoomType] = useState<'public' | 'private'>('public');
  const [memberQuery, setMemberQuery] = useState<string>('');
  const [memberResults, setMemberResults] = useState<UserSearchResultDto[]>([]);
  const [selectedMembers, setSelectedMembers] = useState<{ id: number; username: string }[]>([]);
  const [creating, setCreating] = useState<boolean>(false);
  const [showForm, setShowForm] = useState<boolean>(false);
  const [error, setError] = useState<string>('');
  const [unreadCount, setUnreadCount] = useState<number>(0);
  const [notifications, setNotifications] = useState<NotificationDto[]>([]);
  const [showNotifs, setShowNotifs] = useState<boolean>(false);
  const { frames } = useUserRealtime();

  const navigate = useNavigate();

  useEffect(() => {
    fetchRooms();
    fetchUnreadCount();
  }, []);

  // Listen for real-time notifications
  useEffect(() => {
    const notificationFrames = frames.filter((f): f is UserNotification => f.type === 'notification');
    if (notificationFrames.length > 0) {
      const latest = notificationFrames[notificationFrames.length - 1];
      // Add to notifications list
      setNotifications((prev) => [
        {
          id: latest.notification.id,
          sender_username: latest.notification.sender_username,
          notif_type: latest.notification.notif_type,
          preview: latest.notification.preview,
          room_slug: latest.notification.room_slug,
          is_read: latest.notification.is_read,
          created_at: latest.notification.created_at,
        },
        ...prev,
      ]);
      // Increment unread count
      setUnreadCount((prev) => prev + 1);
    }
  }, [frames]);

  // Live member search (min 2 chars). Backend excludes the caller and caps at 10.
  useEffect(() => {
    const q = memberQuery.trim();
    if (q.length < 2) { setMemberResults([]); return; }
    let active = true;
    searchUsers(q).then((res) => { if (active) setMemberResults(res.data); }).catch(() => undefined);
    return () => { active = false; };
  }, [memberQuery]);

  const fetchRooms = async () => {
    try {
      const res = await getRooms();
      setRooms(res.data);
    } catch (err) {
      console.log('couldnt fetch rooms', err);
    }
  };

  const fetchUnreadCount = async () => {
    try {
      const res = await getUnreadCount();
      setUnreadCount(res.data.count);
    } catch (err) {
      console.log('couldnt get notif count');
    }
  };

  const handleBellClick = async () => {
    if (showNotifs) {
      setShowNotifs(false);
      return;
    }
    setShowNotifs(true);
    try {
      const res = await getNotifications();
      setNotifications(res.data);
      await markNotificationsRead();
      setUnreadCount(0);
    } catch (err) {
      console.log('couldnt fetch notifications');
    }
  };

  const addMember = (u: { id: number; username: string }) => {
    setSelectedMembers((prev) => (prev.some((m) => m.id === u.id) ? prev : [...prev, u]));
    setMemberQuery('');
    setMemberResults([]);
  };

  const removeMember = (id: number) => {
    setSelectedMembers((prev) => prev.filter((m) => m.id !== id));
  };

  const resetForm = () => {
    setNewRoomName('');
    setRoomType('public');
    setSelectedMembers([]);
    setMemberQuery('');
    setMemberResults([]);
    setShowForm(false);
  };

  const handleCreateRoom = async (e: React.FormEvent) => {
    e.preventDefault();
    setError('');

    const members = selectedMembers.map((m) => m.username);
    const isDirect = members.length === 1; // exactly one other user => direct chat
    if (!isDirect && !newRoomName.trim()) {
      setError('room name is required');
      return;
    }

    setCreating(true);
    try {
      // For a direct chat the backend ignores the name and forces a private 2-person room.
      const res = await createRoom(isDirect ? '' : newRoomName.trim(), isDirect ? 'private' : roomType, members);
      setRooms((prev) => [...prev, res.data]);
      resetForm();
      navigate(`/rooms/${res.data.slug}`);
    } catch (err) {
      const data = (err as { response?: { data?: { name?: string[]; error?: string } } }).response?.data;
      setError(data?.name?.[0] || data?.error || 'couldnt create room');
    } finally {
      setCreating(false);
    }
  };

  const handleJoinRoom = async (slug: string) => {
    try { await joinRoom(slug); } catch (err) { void err; }
    navigate(`/rooms/${slug}`);
  };

  const directRooms = rooms.filter((r) => r.type === 'direct');
  const normalRooms = rooms.filter((r) => r.type !== 'direct');
  const isDirect = selectedMembers.length === 1;

  const renderRoom = (room: RoomDto) => (
    <button key={room.id} type="button" className="room-item" onClick={() => handleJoinRoom(room.slug)}>
      <div className="room-item-left">
        <span className="room-hash">{room.type === 'direct' ? '@' : '#'}</span>
        <div>
          <p className="rooms-room-name">{room.name}</p>
          <p className="room-meta">
            {room.type === 'direct' ? 'direct message' : `${room.message_count} messages · ${room.members_count} members`}
            {room.type === 'private' ? ' · private' : ''}
          </p>
        </div>
      </div>
      <span className="room-arrow">→</span>
    </button>
  );

  return (
    <div className="rooms-page">
      <header className="rooms-header">
        <div className="rooms-heading">
          <h1>Chats</h1>
          <p>Start a conversation or open one of your rooms.</p>
        </div>
        <div className="rooms-header-right">
          <div className="notif-wrap">
            <button
              type="button"
              className="rooms-notif-btn"
              aria-label="Notifications"
              aria-expanded={showNotifs}
              onClick={handleBellClick}
            >
              <Bell size={18} />
              {unreadCount > 0 && <span className="rooms-notif-badge">{unreadCount}</span>}
            </button>
            {showNotifs && (
              <div className="notif-dropdown">
                <p className="notif-title">notifications</p>
                {notifications.length === 0 ? (
                  <p className="notif-empty">no notifications</p>
                ) : (
                  notifications.slice(0, 10).map((n) => (
                    <button
                      type="button"
                      key={n.id}
                      className="notif-item"
                      onClick={() => {
                        if (n.room_slug === null) return;
                        navigate(`/rooms/${n.room_slug}`);
                        setShowNotifs(false);
                      }}
                    >
                      <p className="notif-preview">{n.preview}</p>
                      <p className="notif-room">#{n.room_slug}</p>
                    </button>
                  ))
                )}
              </div>
            )}
          </div>
        </div>
      </header>

      <main className="rooms-main">
        <div className="rooms-top">
          <div>
            <h2>Rooms</h2>
            <p className="rooms-count">{rooms.length} available</p>
          </div>
          <button
            type="button"
            className="new-room-btn"
            onClick={() => { setShowForm(!showForm); setError(''); }}
          >
            {!showForm && <Plus size={16} />}
            {showForm ? 'Cancel' : 'New room'}
          </button>
        </div>

        {showForm && (
          <form className="new-room-form" onSubmit={handleCreateRoom}>
            {!isDirect && (
              <input
                type="text"
                value={newRoomName}
                onChange={e => setNewRoomName(e.target.value)}
                placeholder="Room name"
                autoFocus
                maxLength={50}
              />
            )}

            {!isDirect && (
              <select
                className="room-type-select"
                value={roomType}
                onChange={e => setRoomType(e.target.value as 'public' | 'private')}
              >
                <option value="public">public</option>
                <option value="private">private</option>
              </select>
            )}

            {/* Member picker */}
            <div className="member-search-wrap">
              <input
                type="text"
                value={memberQuery}
                onChange={e => setMemberQuery(e.target.value)}
                placeholder="Add members by username or email"
              />
              {memberResults.length > 0 && (
                <div className="member-search-results">
                  {memberResults.map((u) => (
                    <button
                      type="button"
                      key={u.id}
                      className="member-search-result"
                      onClick={() => addMember(u)}
                    >
                      {u.username}
                    </button>
                  ))}
                </div>
              )}
            </div>

            {selectedMembers.length > 0 && (
              <div className="selected-members">
                {selectedMembers.map((m) => (
                  <button
                    type="button"
                    key={m.id}
                    className="selected-member"
                    aria-label={`Remove ${m.username}`}
                    onClick={() => removeMember(m.id)}
                  >
                    {m.username}<span aria-hidden="true">×</span>
                  </button>
                ))}
              </div>
            )}

            {isDirect && (
              <p className="direct-room-note">
                This will be a private chat with {selectedMembers[0].username}
              </p>
            )}

            <button type="submit" disabled={creating}>
              {creating ? 'Creating…' : (isDirect ? 'Start chat' : 'Create room')}
            </button>
            {error && <p className="form-error" role="alert">{error}</p>}
          </form>
        )}

        <div className="rooms-list">
          {rooms.length === 0 ? (
            <div className="rooms-empty">
              <p>no rooms yet.</p>
              <p>create one to get started.</p>
            </div>
          ) : (
            <>
              {directRooms.length > 0 && (
                <>
                  <p className="room-section-label">Direct messages</p>
                  {directRooms.map(renderRoom)}
                </>
              )}
              {normalRooms.length > 0 && (
                <>
                  <p className="room-section-label">Rooms</p>
                  {normalRooms.map(renderRoom)}
                </>
              )}
            </>
          )}
        </div>
      </main>
    </div>
  );
}
