import React from 'react';
import { NavLink, useLocation } from 'react-router-dom';
import { useAuth } from '../../context/AuthContext';
import {
  MessageSquare,
  Phone,
  User,
  Image,
  Settings,
  LogOut,
  Menu,
} from 'lucide-react';

const NAV_ITEMS = [
  { path: '/rooms', label: 'Chats', icon: MessageSquare },
  { path: '/calls', label: 'Calls', icon: Phone },
  { path: '/people', label: 'People', icon: User },
  { path: '/media', label: 'Media', icon: Image },
  { path: '/settings', label: 'Settings', icon: Settings },
];

export function NavigationSidebar() {
  const location = useLocation();
  const { user, logout } = useAuth();

  return (
    <aside className="nav-sidebar">
      <div className="nav-brand">
        <div className="nav-logo">CR</div>
        <span className="nav-wordmark">ChatRoom</span>
      </div>

      <nav className="nav-list">
        {NAV_ITEMS.map((item) => {
          const Icon = item.icon;
          const isActive = location.pathname === item.path;
          return (
            <NavLink
              key={item.label}
              to={item.path}
              className={({ isActive: active }) =>
                `nav-item ${active ? 'nav-item-active' : ''}`
              }
            >
              <Icon className="nav-icon" size={18} />
              <span className="nav-label">{item.label}</span>
            </NavLink>
          );
        })}
      </nav>

      <div className="nav-footer">
        <div className="nav-user">
          <div className="nav-avatar">{user?.username?.[0]?.toUpperCase() ?? '?'}</div>
          <div className="nav-user-info">
            <div className="nav-user-name">{user?.username ?? 'User'}</div>
            <div className="nav-user-status">online</div>
          </div>
        </div>
        <button className="nav-logout" onClick={logout}>
          <LogOut size={16} />
          <span>Sign out</span>
        </button>
      </div>
    </aside>
  );
}

export function MainContent({ children }: { children: React.ReactNode }) {
  return <main className="main-content">{children}</main>;
}

export function AppShell({ children }: { children: React.ReactNode }) {
  return (
    <div className="app-shell">
      <NavigationSidebar />
      {children}
    </div>
  );
}
