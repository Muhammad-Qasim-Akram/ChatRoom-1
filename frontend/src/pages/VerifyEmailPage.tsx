import React, { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { Mail } from 'lucide-react';

export default function VerifyEmailPage() {
  const [step, setStep] = useState<'email' | 'code' | 'verified'>('email');
  const [email, setEmail] = useState<string>('');
  const [code, setCode] = useState<string>('');
  const [resendEnabled, setResendEnabled] = useState<boolean>(false);
  const [error, setError] = useState<string>('');
  const [loading, setLoading] = useState<boolean>(false);
  const navigate = useNavigate();

  const codeDigits = code.split('');

  const handleSendCode = async (e: React.FormEvent) => {
    e.preventDefault();
    setError('');
    setLoading(true);
    // Frontend prototype: no backend /verify-email endpoint exists yet.
    await new Promise((r) => setTimeout(r, 800));
    setLoading(false);
    setStep('code');
  };

  const handleVerifyCode = async (e: React.FormEvent) => {
    e.preventDefault();
    setError('');
    if (code.length !== 6) {
      setError('Please enter the full 6-digit code.');
      return;
    }
    setLoading(true);
    await new Promise((r) => setTimeout(r, 800));
    setLoading(false);
    setStep('verified');
  };

  const handleResend = async () => {
    setError('');
    setLoading(true);
    await new Promise((r) => setTimeout(r, 800));
    setLoading(false);
    setResendEnabled(false);
    setTimeout(() => setResendEnabled(true), 30000);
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
              <h2>
                step === 'email'
                  ? 'Verify your email'
                  : step === 'verified'
                    ? 'Email verified'
                    : 'Enter verification code'
              </h2>
              <p className="form-subtitle">
                {step === 'email'
                  ? 'Enter your email and we will send you a verification code.'
                  : step === 'verified'
                    ? 'Your email has been verified. You can now sign in.'
                    : `We sent a verification code to ${email}. Enter it below.`}
              </p>
            </div>

            {step === 'email' && (
              <form onSubmit={handleSendCode} className="auth-form">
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
                  {loading ? 'Sending…' : 'Send code'}
                </button>
              </form>
            )}

            {step === 'code' && (
              <form onSubmit={handleVerifyCode} className="auth-form">
                <div className="field">
                  <label>Verification code</label>
                  <div className="code-inputs">
                    {[0, 1, 2, 3, 4, 5].map((i) => (
                      <input
                        key={i}
                        type="text"
                        maxLength={1}
                        value={codeDigits[i] ?? ''}
                        onChange={(ev) => {
                          const val = ev.target.value.replace(/\D/g, '');
                          const next = code.split('');
                          next[i] = val;
                          setCode(next.join(''));
                          if (val && i < 5) {
                            const els = document.querySelectorAll('.code-input');
                            (els[i + 1] as HTMLInputElement)?.focus();
                          }
                        }}
                        onKeyDown={(ev) => {
                          const v = (ev.target as HTMLInputElement).value.replace(/\D/g, '');
                          if (ev.key === 'Backspace' && !v && i > 0) {
                            const els = document.querySelectorAll('.code-input');
                            (els[i - 1] as HTMLInputElement)?.focus();
                          }
                        }}
                        className="code-input"
                        autoFocus={i === 0}
                      />
                    ))}
                  </div>
                </div>

                {error && <p className="error-msg">{error}</p>}

                <button
                  type="submit"
                  className="submit-btn"
                  disabled={loading || code.length !== 6}
                >
                  {loading ? 'Verifying…' : 'Verify code'}
                </button>

                <div className="resend-row">
                  <span>Didn't receive the code? </span>
                  <button
                    type="button"
                    className="resend-link"
                    disabled={!resendEnabled}
                    onClick={handleResend}
                  >
                    {resendEnabled ? 'Resend code' : 'Resend in 30s'}
                  </button>
                </div>
              </form>
            )}

            {step === 'verified' && (
              <div className="auth-form confirm-state">
                <div className="confirm-icon">✓</div>
                <p className="confirm-msg">
                  Your email has been verified. You can now sign in.
                </p>
                <button
                  className="submit-btn"
                  onClick={() => { navigate('/login'); }}
                >
                  Go to sign in
                </button>
              </div>
            )}
          </div>
        </div>
      </div>
    </div>
  );
}
