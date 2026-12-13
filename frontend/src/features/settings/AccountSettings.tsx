import { useMutation } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { ErrorAlert, Field } from '../../components/ui';
import { authApi } from '../../services/api';
import { useMe } from '../auth/AuthProvider';
import { PASSWORD_HINT } from '../auth/RegisterPage';

export function AccountSettings() {
  const me = useMe();
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const change = useMutation({
    mutationFn: () => authApi.changePassword(current, next),
    onSuccess: () => {
      setCurrent('');
      setNext('');
    },
  });

  function onSubmit(e: FormEvent) {
    e.preventDefault();
    change.mutate();
  }

  return (
    <div className="grid">
      <section className="card">
        <h2>Profile</h2>
        <dl className="kv">
          <dt>Name</dt>
          <dd>{me.displayName}</dd>
          <dt>E-mail</dt>
          <dd>
            {me.email} {me.emailVerified && <span className="badge badge-success">Verified</span>}
          </dd>
          <dt>Workspace</dt>
          <dd>{me.tenantName}</dd>
          <dt>Role</dt>
          <dd>{me.tenantRole}</dd>
          <dt>Timezone</dt>
          <dd className="mono">{me.timezone}</dd>
        </dl>
      </section>
      <section className="card">
        <h2>Change password</h2>
        <form onSubmit={onSubmit} noValidate>
          <ErrorAlert error={change.error} />
          {change.isSuccess && (
            <div className="alert alert-success">Password changed. Your other sessions have been signed out.</div>
          )}
          <Field
            label="Current password"
            type="password"
            autoComplete="current-password"
            value={current}
            onChange={(e) => setCurrent(e.target.value)}
          />
          <Field
            label="New password"
            type="password"
            autoComplete="new-password"
            value={next}
            onChange={(e) => setNext(e.target.value)}
            hint={PASSWORD_HINT}
          />
          <button className="btn btn-primary" type="submit" disabled={change.isPending || !current || !next}>
            Change password
          </button>
        </form>
      </section>
    </div>
  );
}
