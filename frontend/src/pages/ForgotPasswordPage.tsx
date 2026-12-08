import React from 'react';
import { Link } from 'react-router-dom';

export default function ForgotPasswordPage() {
  return (
    <div className="auth-page">
      <div className="auth-layout">
        <div className="auth-brand-panel">
          <div className="brand-content">
            <div className="brand-logo">CR</div>
            <h1 className="brand-name">ChatRoom</h1>
            <p className="brand-tagline">Connect. Chat. Share.</p>
          </div>
        </div>

        <div className="auth-form-panel">
          <div className="form-card">
            <div className="prototype-badge">Password recovery is not available in the current API.</div>
            <div className="form-header">
              <h2>Password recovery</h2>
              <p className="form-subtitle">
                The backend does not currently provide a password-reset endpoint. Return to sign in or contact your administrator.
              </p>
            </div>
            <div className="form-footer">
              <Link to="/login" className="link-btn">Back to sign in</Link>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}
