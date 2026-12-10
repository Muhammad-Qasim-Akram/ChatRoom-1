import React, { useState, useEffect } from 'react';
import { Bell } from 'lucide-react';
import { getNotifications, markNotificationsRead, getUnreadCount } from '../../api/chat';
import { useUserRealtime } from '../../context/UserRealtimeContext';
import type { NotificationDto, UserNotification } from '../../types';
import { ConversationList } from './ConversationList';
import './ConversationSidebar.css';

interface ConversationSidebarProps {
  activeSlug: string | null;
  onSelect: (slug: string) => void;
}

export function ConversationSidebar({ activeSlug, onSelect }: ConversationSidebarProps) {
  const [notifications, setNotifications] = useState<NotificationDto[]>([]);
  const [unreadCount, setUnreadCount] = useState<number>(0);
  const [showNotifs, setShowNotifs] = useState<boolean>(false);
  const { frames } = useUserRealtime();

  useEffect(() => {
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

  const fetchUnreadCount = async () => {
    try {
      const res = await getUnreadCount();
      setUnreadCount(res.data.count);
    } catch (err) {
      console.log('couldnt get notif count', err);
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
      console.log('couldnt fetch notifications', err);
    }
  };

  return (
    <aside className="conversation-sidebar">
      <div className="sidebar-header">
        <div className="sidebar-brand">
          <div className="sidebar-logo">CR</div>
          <span className="sidebar-wordmark">ChatRoom</span>
        </div>
        <div className="sidebar-actions">
          <button className="notif-btn" onClick={handleBellClick}>
            <Bell size={18} />
            {unreadCount > 0 && <span className="unread-badge-small">{unreadCount}</span>}
          </button>
        </div>
      </div>

      {showNotifs && (
        <div className="notifications-dropdown">
          <div className="notifications-header">
            <span className="notifications-title">Notifications</span>
          </div>
          {notifications.length === 0 ? (
            <p className="notifications-empty">No notifications</p>
          ) : (
            <div className="notifications-list">
              {notifications.slice(0, 10).map((n) => (
                <div
                  key={n.id}
                  className="notification-item"
                  onClick={() => { if (n.room_slug === null) return; onSelect(`/rooms/${n.room_slug}`); setShowNotifs(false); }}
                >
                  <p className="notification-preview">{n.preview}</p>
                  <p className="notification-room">{n.room_slug ?? 'direct'}</p>
                </div>
              ))}
            </div>
          )}
        </div>
      )}

      <ConversationList onSelect={onSelect} activeSlug={activeSlug} />
    </aside>
  );
}
