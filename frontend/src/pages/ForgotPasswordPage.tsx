import React, { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { Mail } from 'lucide-react';

export default function ForgotPasswordPage() {
  const [email, setEmail] = useState<string>('');
  const [sent, setSent] = useState<boolean>(false);
  const [error, setError] = useState<string>('');
  const [loading, setLoading] = useState<boolean>(false);
  const navigate = useNavigate();

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError('');
    setLoading(true);
    // Frontend prototype: no backend /forgot-password endpoint exists yet.
    // Simulate the round-trip so the UI can be reviewed.
    await new Promise((r) => setTimeout(r, 800));
    setLoading(false);
    setSent(true);
  };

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
            <div className="prototype-badge">Frontend prototype — no backend endpoint yet</div>

            <div className="form-header">
              <h2>{sent ? 'Check your email' : 'Forgot password'}</h2>
              <p className="form-subtitle">
                {sent
                  ? 'If an account exists for that email, a reset link has been sent.'
                  : 'Enter your email and we will send you a link to reset your password.'}
              </p>
            </div>

            {!sent && (
              <form onSubmit={handleSubmit} className="auth-form">
                <div className="field">
                  <label>Email</label>
                  <div className="input-with-icon">
                    <Mail size={16} className="input-icon" />
                    <input
                      type="email"
                      value={email}
                      onChange={(e) => setEmail(e.target.value)}
                      placeholder="you@example.com"
                      required
                      autoFocus
                    />
                  </div>
                </div>

                {error && <p className="error-msg">{error}</p>}

                <button
                  type="submit"
                  className="submit-btn"
                  disabled={loading}
                >
                  {loading ? 'Sending…' : 'Send reset link'}
                </button>
              </form>
            )}

            {sent && (
              <div className="auth-form confirm-state">
                <div className="confirm-icon">✓</div>
                <p className="confirm-msg">
                  Reset instructions sent to <strong>{email}</strong>. Check your inbox.
                </p>
                <button
                  className="submit-btn"
                  onClick={() => { navigate('/login'); }}
                >
                  Back to sign in
                </button>
              </div>
            )}

            <div className="form-footer">
              <p>Remember your password?{' '}
                <button
                  type="button"
                  className="link-btn"
                  onClick={() => { navigate('/login'); }}
                >
                  Sign in
                </button>
              </p>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}
