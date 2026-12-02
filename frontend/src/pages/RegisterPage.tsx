import React, { useState } from 'react';
import { useNavigate, Link } from 'react-router-dom';
import { registerUser } from '../api/auth';
import type { RegisterRequest } from '../types';
import { Lock, Eye, EyeOff } from 'lucide-react';

export default function RegisterPage() {
  const [name, setName] = useState<string>('');
  const [username, setUsername] = useState<string>('');
  const [email, setEmail] = useState<string>('');
  const [password, setPassword] = useState<string>('');
  const [confirmPassword, setConfirmPassword] = useState<string>('');
  const [showPassword, setShowPassword] = useState<boolean>(false);
  const [showConfirmPassword, setShowConfirmPassword] = useState<boolean>(false);
  const [agreeTerms, setAgreeTerms] = useState<boolean>(false);
  const [error, setError] = useState<string>('');
  const [success, setSuccess] = useState<string>('');
  const [loading, setLoading] = useState<boolean>(false);

  const navigate = useNavigate();

  const passwordStrength = (pw: string): { score: number; label: string } => {
    let score = 0;
    if (pw.length >= 8) score += 1;
    if (/[A-Z]/.test(pw)) score += 1;
    if (/[0-9]/.test(pw)) score += 1;
    if (/[^A-Za-z0-9]/.test(pw)) score += 1;
    if (pw.length >= 12) score += 1;
    const labels = ['Too weak', 'Weak', 'Fair', 'Good', 'Strong'];
    return { score: Math.min(score, 5), label: labels[Math.min(score, 4)] };
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError('');
    setSuccess('');
    setLoading(true);

    try {
      const registerData: RegisterRequest = {
        username,
        email,
        password,
        password2: confirmPassword,
      };
      await registerUser(registerData);
      setSuccess('Account created. You can now sign in.');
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
              <h2>Create an account</h2>
              <p className="form-subtitle">
                Join ChatRoom today. It only takes a minute.
              </p>
            </div>

            <form onSubmit={handleSubmit} className="auth-form">
              {success && (
                <p className="success-msg">
                  {success} <Link to="/login">Sign in here</Link>
                </p>
              )}

              <div className="field">
                <label>Full name</label>
                <input
                  type="text"
                  value={name}
                  onChange={(e) => setName(e.target.value)}
                  placeholder="Ahmed Raza"
                  required
                  autoFocus
                />
              </div>

              <div className="field">
                <label>Username</label>
                <input
                  type="text"
                  value={username}
                  onChange={(e) => setUsername(e.target.value)}
                  placeholder="ahmedraza"
                  required
                />
              </div>

              <div className="field">
                <label>Email</label>
                <input
                  type="email"
                  value={email}
                  onChange={(e) => setEmail(e.target.value)}
                  placeholder="you@example.com"
                  required
                />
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
                    minLength={6}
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
                {password && (
                  <div className="password-strength">
                    <span className="strength-label">
                      {passwordStrength(password).label}
                    </span>
                    <div className="strength-bar">
                      {[1, 2, 3, 4, 5].map((i) => (
                        <div
                          key={i}
                          className={`strength-segment ${
                            i <= passwordStrength(password).score ? 'active' : ''
                          }`}
                        />
                      ))}
                    </div>
                  </div>
                )}
              </div>

              <div className="field">
                <label>Confirm password</label>
                <div className="input-with-icon">
                  <Lock size={16} className="input-icon" />
                  <input
                    type={showConfirmPassword ? 'text' : 'password'}
                    value={confirmPassword}
                    onChange={(e) => setConfirmPassword(e.target.value)}
                    placeholder="••••••••"
                    required
                    minLength={6}
                  />
                  <button
                    type="button"
                    className="toggle-password"
                    onClick={() => setShowConfirmPassword(!showConfirmPassword)}
                    title="Show password"
                  >
                    {showConfirmPassword ? <EyeOff size={16} /> : <Eye size={16} />}
                  </button>
                </div>
                {password && confirmPassword && password !== confirmPassword && (
                  <p className="error-msg">Passwords do not match.</p>
                )}
              </div>

              <div className="field terms-row">
                <label className="checkbox-label">
                  <input
                    type="checkbox"
                    checked={agreeTerms}
                    onChange={(e) => setAgreeTerms(e.target.checked)}
                  />
                  I agree to the{' '}
                  <Link to="/terms" className="terms-link">
                    Terms of Service
                  </Link>{' '}
                  and{' '}
                  <Link to="/privacy" className="terms-link">
                    Privacy Policy
                  </Link>
                </label>
              </div>

              {!agreeTerms && (
                <p className="error-msg">
                  Please agree to the Terms of Service and Privacy Policy.
                </p>
              )}

              {error && <p className="error-msg">{error}</p>}

              <button
                type="submit"
                className="submit-btn"
                disabled={loading || !agreeTerms}
              >
                {loading ? '...' : 'Create account'}
              </button>
            </form>

            <div className="form-footer">
              <p>Already have an account?{' '}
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
