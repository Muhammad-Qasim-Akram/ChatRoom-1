import React, { useState, useEffect } from 'react';
import { Bell, Users } from 'lucide-react';
import { useAuth } from '../../context/AuthContext';
import { getNotifications, markNotificationsRead, getUnreadCount } from '../../api/chat';
import type { NotificationDto } from '../../types';
import { ConversationList } from './ConversationList';
import './ConversationSidebar.css';

interface ConversationSidebarProps {
  activeSlug: string | null;
  onSelect: (slug: string) => void;
}

export function ConversationSidebar({ activeSlug, onSelect }: ConversationSidebarProps) {
  const { user, logout } = useAuth();
  const [notifications, setNotifications] = useState<NotificationDto[]>([]);
  const [unreadCount, setUnreadCount] = useState<number>(0);
  const [showNotifs, setShowNotifs] = useState<boolean>(false);

  useEffect(() => {
    fetchUnreadCount();
  }, []);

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

  const handleLogout = () => {
    logout();
    onSelect('/');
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
          <button className="menu-btn" title="More">
            <Users size={18} />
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

      <div className="sidebar-footer">
        <span className="sidebar-user-name">{user?.username ?? 'User'}</span>
        <button className="logout-btn" onClick={handleLogout}>
          Sign out
        </button>
      </div>
    </aside>
  );
}
