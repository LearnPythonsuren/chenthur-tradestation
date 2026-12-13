import { useMutation } from '@tanstack/react-query';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Link, useLocation, useSearchParams } from 'react-router-dom';
import { ErrorAlert, Field } from '../../components/ui';
import { authApi } from '../../services/api';
import { AuthLayout } from './AuthLayout';
import { PASSWORD_HINT } from './RegisterPage';

export function CheckEmailPage() {
  const location = useLocation();
  const [email, setEmail] = useState((location.state as { email?: string } | null)?.email ?? '');
  const resend = useMutation({ mutationFn: () => authApi.resendVerification(email.trim()) });
  return (
    <AuthLayout title="Check your e-mail" footer={<Link to="/login">Back to sign in</Link>}>
      <p>
        If the address can be registered, we have sent a verification link to it. Open the link to activate your
        account.
      </p>
      <form
        onSubmit={(e) => {
          e.preventDefault();
          resend.mutate();
        }}
      >
        <ErrorAlert error={resend.error} />
        {resend.isSuccess && <div className="alert alert-success">{resend.data.message}</div>}
        <Field label="E-mail" type="email" value={email} onChange={(e) => setEmail(e.target.value)} required />
        <button className="btn" type="submit" disabled={resend.isPending || !email}>
          Resend verification e-mail
        </button>
      </form>
    </AuthLayout>
  );
}

export function VerifyEmailPage() {
  const [params] = useSearchParams();
  const token = params.get('token') ?? '';
  const verify = useMutation({ mutationFn: () => authApi.verifyEmail(token) });
  const started = useRef(false);
  useEffect(() => {
    if (token && !started.current) {
      started.current = true; // verification tokens are single-use: never post twice (StrictMode runs effects twice)
      verify.mutate();
    }
  }, [token, verify]);

  return (
    <AuthLayout title="Verify e-mail" footer={<Link to="/login">Go to sign in</Link>}>
      {!token && <div className="alert alert-error">This link is incomplete. Open the link from the e-mail again.</div>}
      {verify.isPending && <p>Verifying…</p>}
      {verify.isSuccess && <div className="alert alert-success">Your e-mail is verified. You can sign in now.</div>}
      <ErrorAlert error={verify.error} />
      {verify.isError && (
        <p>
          The link may have expired or already been used. <Link to="/check-email">Request a new one</Link>.
        </p>
      )}
    </AuthLayout>
  );
}

export function ForgotPasswordPage() {
  const [email, setEmail] = useState('');
  const forgot = useMutation({ mutationFn: () => authApi.forgotPassword(email.trim()) });
  return (
    <AuthLayout title="Reset your password" footer={<Link to="/login">Back to sign in</Link>}>
      {forgot.isSuccess ? (
        <div className="alert alert-success">{forgot.data.message}</div>
      ) : (
        <form
          onSubmit={(e) => {
            e.preventDefault();
            forgot.mutate();
          }}
        >
          <ErrorAlert error={forgot.error} />
          <Field
            label="E-mail"
            type="email"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            required
            autoFocus
          />
          <button className="btn btn-primary" type="submit" disabled={forgot.isPending || !email}>
            Send reset link
          </button>
        </form>
      )}
    </AuthLayout>
  );
}

export function ResetPasswordPage() {
  const [params] = useSearchParams();
  const token = params.get('token') ?? '';
  const [password, setPassword] = useState('');
  const [confirm, setConfirm] = useState('');
  const reset = useMutation({ mutationFn: () => authApi.resetPassword(token, password) });
  const mismatch = confirm.length > 0 && confirm !== password;

  function onSubmit(e: FormEvent) {
    e.preventDefault();
    if (!mismatch) reset.mutate();
  }

  return (
    <AuthLayout title="Choose a new password" footer={<Link to="/login">Back to sign in</Link>}>
      {reset.isSuccess ? (
        <div className="alert alert-success">
          Your password has been changed and you have been signed out everywhere. <Link to="/login">Sign in</Link>.
        </div>
      ) : (
        <form onSubmit={onSubmit} noValidate>
          {!token && <div className="alert alert-error">This link is incomplete. Request a new reset e-mail.</div>}
          <ErrorAlert error={reset.error} />
          <Field
            label="New password"
            type="password"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            autoComplete="new-password"
            hint={PASSWORD_HINT}
            required
          />
          <Field
            label="Confirm new password"
            type="password"
            value={confirm}
            onChange={(e) => setConfirm(e.target.value)}
            autoComplete="new-password"
            error={mismatch ? 'The passwords do not match.' : undefined}
            required
          />
          <button
            className="btn btn-primary"
            type="submit"
            disabled={reset.isPending || !token || !password || mismatch}
          >
            Change password
          </button>
        </form>
      )}
    </AuthLayout>
  );
}
