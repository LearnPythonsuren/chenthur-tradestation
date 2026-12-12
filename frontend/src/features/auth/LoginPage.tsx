import { useState, type FormEvent } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { ErrorAlert, Field } from '../../components/ui';
import { ApiError } from '../../services/http';
import { AuthLayout } from './AuthLayout';
import { useAuth } from './AuthProvider';

export function LoginPage() {
  const { login, completeMfa } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const from = (location.state as { from?: string } | null)?.from ?? '/';

  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [challenge, setChallenge] = useState<string | null>(null);
  const [code, setCode] = useState('');
  const [useRecovery, setUseRecovery] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  async function onPassword(e: FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const outcome = await login(email.trim(), password);
      if (outcome.kind === 'mfa-required') {
        setChallenge(outcome.challengeToken);
        setPassword('');
      } else {
        navigate(from, { replace: true });
      }
    } catch (err) {
      setError(err);
    } finally {
      setBusy(false);
    }
  }

  async function onMfa(e: FormEvent) {
    e.preventDefault();
    if (!challenge) return;
    setBusy(true);
    setError(null);
    try {
      await completeMfa(challenge, useRecovery ? { recoveryCode: code.trim() } : { code: code.replace(/\s/g, '') });
      navigate(from, { replace: true });
    } catch (err) {
      if (err instanceof ApiError && err.code === 'AUTH_MFA_CHALLENGE_INVALID') {
        setChallenge(null); // the 5-minute challenge expired: start again
      }
      setError(err);
      setCode('');
    } finally {
      setBusy(false);
    }
  }

  const unverified = error instanceof ApiError && error.code === 'AUTH_EMAIL_NOT_VERIFIED';

  if (challenge) {
    return (
      <AuthLayout title="Two-step verification">
        <form onSubmit={onMfa} noValidate>
          <ErrorAlert error={error} />
          <p className="muted">
            {useRecovery
              ? 'Enter one of your recovery codes. Each code works once.'
              : 'Enter the 6-digit code from your authenticator app.'}
          </p>
          <Field
            label={useRecovery ? 'Recovery code' : 'Authentication code'}
            value={code}
            onChange={(e) => setCode(e.target.value)}
            autoComplete="one-time-code"
            inputMode={useRecovery ? 'text' : 'numeric'}
            autoFocus
            required
          />
          <div className="actions">
            <button className="btn btn-primary" type="submit" disabled={busy || !code}>
              Verify
            </button>
            <button
              type="button"
              className="btn btn-link"
              onClick={() => {
                setUseRecovery((r) => !r);
                setCode('');
              }}
            >
              {useRecovery ? 'Use authenticator code' : 'Use a recovery code'}
            </button>
          </div>
        </form>
      </AuthLayout>
    );
  }

  return (
    <AuthLayout
      title="Sign in"
      footer={
        <>
          New here? <Link to="/register">Create an account</Link>
        </>
      }
    >
      <form onSubmit={onPassword} noValidate>
        <ErrorAlert error={error} />
        {unverified && (
          <p>
            <Link to="/check-email" state={{ email }}>
              Resend the verification e-mail
            </Link>
          </p>
        )}
        <Field
          label="E-mail"
          type="email"
          value={email}
          onChange={(e) => setEmail(e.target.value)}
          autoComplete="username"
          required
          autoFocus
        />
        <Field
          label="Password"
          type="password"
          value={password}
          onChange={(e) => setPassword(e.target.value)}
          autoComplete="current-password"
          required
        />
        <div className="actions" style={{ justifyContent: 'space-between' }}>
          <button className="btn btn-primary" type="submit" disabled={busy || !email || !password}>
            {busy ? 'Signing in…' : 'Sign in'}
          </button>
          <Link to="/forgot-password">Forgot password?</Link>
        </div>
      </form>
    </AuthLayout>
  );
}
