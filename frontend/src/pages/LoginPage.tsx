import React, { useState } from 'react';
import { useNavigate, Link } from 'react-router-dom';
import { useAuth } from '../context/AuthContext';
import { loginUser, getProfile } from '../api/auth';
import type { LoginRequest, TokenResponse } from '../types';
import { Lock, Eye, EyeOff } from 'lucide-react';

export default function LoginPage() {
  const [username, setUsername] = useState<string>('');
  const [password, setPassword] = useState<string>('');
  const [showPassword, setShowPassword] = useState<boolean>(false);
  const [rememberMe, setRememberMe] = useState<boolean>(false);
  const [error, setError] = useState<string>('');
  const [loading, setLoading] = useState<boolean>(false);

  const { login } = useAuth();
  const navigate = useNavigate();

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError('');
    setLoading(true);

    try {
      const loginData: LoginRequest = { username, password };
      const res = await loginUser(loginData);
      const tokens: TokenResponse = res.data;

      localStorage.setItem('access_token', tokens.access);

      const profileRes = await getProfile();
      login(profileRes.data, tokens);
      navigate('/rooms');
    } catch (err) {
      const data = (err as { response?: { data: Record<string, unknown> } }).response?.data;
      if (data) {
        const firstError = Object.values(data)[0];
        setError(Array.isArray(firstError) ? String(firstError[0]) : String(firstError));
      } else {
        setError('something went wrong, try again');
      }
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="auth-page">
      <div className="auth-layout">
        {/* Left panel — brand */}
        <div className="auth-brand-panel">
          <div className="brand-content">
            <div className="brand-logo">CR</div>
            <h1 className="brand-name">ChatRoom</h1>
            <p className="brand-tagline">Connect. Chat. Share.</p>
          </div>
        </div>

        {/* Right panel — form */}
        <div className="auth-form-panel">
          <div className="form-card">
            <div className="form-header">
              <h2>Welcome back</h2>
              <p className="form-subtitle">
                Sign in to your account to continue
              </p>
            </div>

            <form onSubmit={handleSubmit} className="auth-form">
              <div className="field">
                <label>Username</label>
                <div className="input-with-icon">
                  <input
                    type="text"
                    value={username}
                    onChange={(e) => setUsername(e.target.value)}
                    placeholder="ahmedraza"
                    required
                    autoFocus
                  />
                </div>
              </div>

              <div className="field">
                <label>Password</label>
                <div className="input-with-icon">
                  <Lock size={16} className="input-icon" />
                  <input
                    type={showPassword ? 'text' : 'password'}
                    value={password}
                    onChange={(e) => setPassword(e.target.value)}
                    placeholder="••••••••"
                    required
                  />
                  <button
                    type="button"
                    className="toggle-password"
                    onClick={() => setShowPassword(!showPassword)}
                    title="Show password"
                  >
                    {showPassword ? <EyeOff size={16} /> : <Eye size={16} />}
                  </button>
                </div>
              </div>

              <div className="field remember-row">
                <label className="checkbox-label">
                  <input
                    type="checkbox"
                    checked={rememberMe}
                    onChange={(e) => setRememberMe(e.target.checked)}
                  />
                  Remember me
                </label>
                <Link to="/forgot-password" className="forgot-link">
                  Forgot password?
                </Link>
              </div>

              {error && <p className="error-msg">{error}</p>}

              <button type="submit" className="submit-btn" disabled={loading}>
                {loading ? '...' : 'Sign in'}
              </button>
            </form>

            <div className="form-divider">
              <span>or continue with</span>
            </div>

            <div className="social-buttons">
              <button className="social-btn" title="Google">
                <img
                  src="https://www.google.com/favicon.ico"
                  alt="Google"
                  className="social-icon"
                />
                Google
              </button>
              <button className="social-btn" title="GitHub">
                <svg
                  width="18"
                  height="18"
                  viewBox="0 0 24 24"
                  fill="currentColor"
                  aria-hidden="true"
                >
                  <path d="M12 0C5.374 0 0 5.373 0 12c0 5.302 3.438 9.8 8.207 11.387.599.111.793-.261.793-.577v-2.234c-3.338.726-4.033-1.416-4.033-1.416-.546-1.387-1.333-1.756-1.333-1.756-1.089-.745.083-.729.083-.729 1.205.084 1.839 1.237 1.839 1.237 1.07 1.834 2.807 1.304 3.492.997.107-.775.418-1.305.762-1.604-2.665-.305-5.467-1.334-5.467-5.931 0-1.311.469-2.381 1.236-3.221-.124-.303-.535-1.524.117-3.176 0 0 1.008-.322 3.301 1.23A11.509 11.509 0 0112 5.803c1.02.005 2.047.138 3.006.404 2.291-1.552 3.297-1.23 3.297-1.23.653 1.653.242 2.874.118 3.176.77.84 1.235 1.911 1.235 3.221 0 4.609-2.807 5.624-5.479 5.921.43.372.823 1.102.823 2.222v3.293c0 .319.192.694.801.576C20.566 21.797 24 17.3 24 12c0-6.627-5.373-12-12-12z" />
                </svg>
                GitHub
              </button>
            </div>

            <div className="form-footer">
              <p>Don't have an account?{' '}
                <button
                  type="button"
                  className="link-btn"
                  onClick={() => { navigate('/register'); }}
                >
                  Sign up
                </button>
              </p>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}
