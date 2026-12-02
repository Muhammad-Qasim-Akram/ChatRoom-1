import React from 'react';
import { BrowserRouter, Routes, Route, Navigate } from 'react-router-dom';
import { AuthProvider, useAuth } from './context/AuthContext';
import { NavigationSidebar, MainContent } from './components/layout/NavigationSidebar';
import LoginPage from './pages/LoginPage';
import RoomsPage from './pages/RoomsPage';
import ChatPage from './pages/ChatPage';

export default function App() {
  const { user, loading } = useAuth();

  if (loading) {
    return (
      <AuthProvider>
        <div className="loading-screen">loading...</div>
      </AuthProvider>
    );
  }

  if (!user) {
    return (
      <AuthProvider>
        <BrowserRouter>
          <Routes>
            <Route path="/" element={<LoginPage />} />
            <Route path="*" element={<Navigate to="/" replace />} />
          </Routes>
        </BrowserRouter>
      </AuthProvider>
    );
  }

  return (
    <AuthProvider>
      <BrowserRouter>
        <div className="app-shell">
          <NavigationSidebar />
          <MainContent>
            <Routes>
              <Route path="/rooms" element={<RoomsPage />} />
              <Route path="/rooms/:slug" element={<ChatPage />} />
              <Route path="*" element={<Navigate to="/rooms" replace />} />
            </Routes>
          </MainContent>
        </div>
      </BrowserRouter>
    </AuthProvider>
  );
}
