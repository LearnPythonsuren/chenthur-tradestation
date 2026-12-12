import { useMutation } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { ErrorAlert, Field } from '../../components/ui';
import { authApi } from '../../services/api';
import { ApiError } from '../../services/http';
import { INDIA_TIMEZONE, supportedTimeZones } from '../../utils/time';
import { AuthLayout } from './AuthLayout';

export const PASSWORD_HINT = 'At least 12 characters. A passphrase of several words works well.';

export function RegisterPage() {
  const navigate = useNavigate();
  const [form, setForm] = useState({
    displayName: '',
    email: '',
    password: '',
    tenantName: '',
    timezone: INDIA_TIMEZONE,
  });
  const [accepted, setAccepted] = useState(false);
  const register = useMutation({
    mutationFn: () =>
      authApi.register({
        email: form.email.trim(),
        password: form.password,
        displayName: form.displayName.trim(),
        tenantName: form.tenantName.trim() || undefined,
        timezone: form.timezone,
      }),
    onSuccess: () => navigate('/check-email', { state: { email: form.email.trim() } }),
  });

  const fieldError = (name: string) =>
    register.error instanceof ApiError ? register.error.details?.[name]?.[0] : undefined;
  const set = (key: keyof typeof form) => (e: { target: { value: string } }) =>
    setForm((f) => ({ ...f, [key]: e.target.value }));

  function onSubmit(e: FormEvent) {
    e.preventDefault();
    register.mutate();
  }

  return (
    <AuthLayout
      title="Create your account"
      footer={
        <>
          Already registered? <Link to="/login">Sign in</Link>
        </>
      }
    >
      <form onSubmit={onSubmit} noValidate>
        <ErrorAlert error={register.error} />
        <Field label="Your name" value={form.displayName} onChange={set('displayName')} autoComplete="name" required />
        <Field
          label="E-mail"
          type="email"
          value={form.email}
          onChange={set('email')}
          autoComplete="email"
          required
          error={fieldError('email')}
        />
        <Field
          label="Password"
          type="password"
          value={form.password}
          onChange={set('password')}
          autoComplete="new-password"
          minLength={12}
          required
          hint={PASSWORD_HINT}
          error={fieldError('password')}
        />
        <Field
          label="Workspace name (optional)"
          value={form.tenantName}
          onChange={set('tenantName')}
          hint="Your firm or desk. Defaults to your name."
        />
        <div className="field">
          <label htmlFor="tz">Timezone</label>
          <select id="tz" value={form.timezone} onChange={set('timezone')}>
            {supportedTimeZones().map((z) => (
              <option key={z} value={z}>
                {z}
              </option>
            ))}
          </select>
          <span className="hint">Times are stored in UTC and shown in this timezone.</span>
        </div>
        <label style={{ display: 'flex', gap: '0.5rem', alignItems: 'flex-start', marginBottom: '1rem' }}>
          <input type="checkbox" checked={accepted} onChange={(e) => setAccepted(e.target.checked)} />
          <span className="muted">
            I understand this is analysis software. Market data and broker access are contracted separately, by me, with
            the provider and broker of my choice.
          </span>
        </label>
        <button
          className="btn btn-primary"
          type="submit"
          disabled={register.isPending || !accepted || !form.email || !form.password || !form.displayName}
        >
          {register.isPending ? 'Creating…' : 'Create account'}
        </button>
      </form>
    </AuthLayout>
  );
}
