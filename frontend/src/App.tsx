import React from 'react';
import { BrowserRouter, Routes, Route, Navigate } from 'react-router-dom';
import { AuthProvider, useAuth } from './context/AuthContext';
import { MainContent } from './components/layout/NavigationSidebar';
import LoginPage from './pages/LoginPage';
import RegisterPage from './pages/RegisterPage';
import ForgotPasswordPage from './pages/ForgotPasswordPage';
import VerifyEmailPage from './pages/VerifyEmailPage';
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
            <Route path="/" element={<Navigate to="/login" replace />} />
            <Route path="/login" element={<LoginPage />} />
            <Route path="/register" element={<RegisterPage />} />
            <Route path="/forgot-password" element={<ForgotPasswordPage />} />
            <Route path="/verify-email" element={<VerifyEmailPage />} />
            <Route path="*" element={<Navigate to="/login" replace />} />
          </Routes>
        </BrowserRouter>
      </AuthProvider>
    );
  }

  return (
    <AuthProvider>
      <BrowserRouter>
        <div className="app-shell">
          <MainContent>
            <Routes>
              <Route path="/" element={<Navigate to="/rooms" replace />} />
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
