import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { ErrorAlert, Field, Loading } from '../../components/ui';
import { authApi } from '../../services/api';
import type { MfaEnrollResponse } from '../../types/api';
import { formatDateTime } from '../../utils/time';
import { useAuth, useMe } from '../auth/AuthProvider';

function MfaCard() {
  const me = useMe();
  const { reloadMe } = useAuth();
  const [enrollment, setEnrollment] = useState<MfaEnrollResponse | null>(null);
  const [code, setCode] = useState('');
  const [password, setPassword] = useState('');
  const [recoveryCodes, setRecoveryCodes] = useState<string[] | null>(null);

  const begin = useMutation({ mutationFn: authApi.mfaEnroll, onSuccess: setEnrollment });
  const confirm = useMutation({
    mutationFn: () => authApi.mfaConfirm(code.replace(/\s/g, '')),
    onSuccess: async (res) => {
      setRecoveryCodes(res.recoveryCodes);
      setEnrollment(null);
      setCode('');
      await reloadMe();
    },
  });
  const disable = useMutation({
    mutationFn: () => authApi.mfaDisable(password, code.replace(/\s/g, '')),
    onSuccess: async () => {
      setPassword('');
      setCode('');
      await reloadMe();
    },
  });

  if (recoveryCodes) {
    return (
      <section className="card">
        <h2>Save your recovery codes</h2>
        <div className="alert alert-warning">
          These codes are shown once. Store them somewhere safe; each one signs you in once if you lose your
          authenticator.
        </div>
        <div className="recovery-codes mono" aria-label="Recovery codes">
          {recoveryCodes.map((c) => (
            <span key={c}>{c}</span>
          ))}
        </div>
        <div className="actions" style={{ marginTop: '0.75rem' }}>
          <button
            className="btn"
            type="button"
            onClick={() => void navigator.clipboard?.writeText(recoveryCodes.join('\n'))}
          >
            Copy
          </button>
          <button className="btn btn-primary" type="button" onClick={() => setRecoveryCodes(null)}>
            I have saved them
          </button>
        </div>
      </section>
    );
  }

  if (me.mfaEnabled) {
    return (
      <section className="card">
        <div className="card-header">
          <h2>Two-step verification</h2>
          <span className="badge badge-success">On</span>
        </div>
        <p className="muted">To turn it off, confirm your password and a current code.</p>
        <form
          onSubmit={(e: FormEvent) => {
            e.preventDefault();
            disable.mutate();
          }}
        >
          <ErrorAlert error={disable.error} />
          <div className="form-row">
            <Field label="Password" type="password" value={password} onChange={(e) => setPassword(e.target.value)} />
            <Field
              label="Authentication code"
              inputMode="numeric"
              value={code}
              onChange={(e) => setCode(e.target.value)}
            />
          </div>
          <button className="btn btn-danger" type="submit" disabled={disable.isPending || !password || !code}>
            Turn off two-step verification
          </button>
        </form>
      </section>
    );
  }

  return (
    <section className="card">
      <div className="card-header">
        <h2>Two-step verification</h2>
        <span className="badge badge-warning">Off</span>
      </div>
      {!enrollment ? (
        <>
          <p>Use an authenticator app (TOTP) such as Microsoft Authenticator, Google Authenticator or 1Password.</p>
          <ErrorAlert error={begin.error} />
          <button className="btn btn-primary" type="button" onClick={() => begin.mutate()} disabled={begin.isPending}>
            Set up
          </button>
        </>
      ) : (
        <form
          onSubmit={(e: FormEvent) => {
            e.preventDefault();
            confirm.mutate();
          }}
        >
          <ol style={{ paddingLeft: '1.2rem' }}>
            <li>
              In your authenticator app, add an account using this setup key:
              <div className="mono" aria-label="Setup key" style={{ margin: '0.4rem 0', wordBreak: 'break-all' }}>
                {enrollment.secret.match(/.{1,4}/g)?.join(' ')}
              </div>
              <a href={enrollment.otpAuthUri}>Or open it in an authenticator on this device</a>
            </li>
            <li>Enter the 6-digit code the app shows.</li>
          </ol>
          <ErrorAlert error={confirm.error} />
          <Field
            label="Authentication code"
            inputMode="numeric"
            autoComplete="one-time-code"
            value={code}
            onChange={(e) => setCode(e.target.value)}
          />
          <div className="actions">
            <button className="btn btn-primary" type="submit" disabled={confirm.isPending || !code}>
              Verify and turn on
            </button>
            <button className="btn" type="button" onClick={() => setEnrollment(null)}>
              Cancel
            </button>
          </div>
        </form>
      )}
    </section>
  );
}

function SessionsCard() {
  const me = useMe();
  const queryClient = useQueryClient();
  const sessions = useQuery({ queryKey: ['sessions'], queryFn: authApi.sessions });
  const revoke = useMutation({
    mutationFn: authApi.revokeSession,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['sessions'] }),
  });

  return (
    <section className="card">
      <h2>Signed-in sessions</h2>
      <ErrorAlert error={sessions.error ?? revoke.error} />
      {sessions.isLoading ? (
        <Loading />
      ) : (
        <table className="table">
          <thead>
            <tr>
              <th>Device</th>
              <th>Signed in</th>
              <th>Last active</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {sessions.data?.map((s) => (
              <tr key={s.id}>
                <td>
                  {s.deviceName ?? 'Unknown device'}{' '}
                  {s.current && <span className="badge badge-success">This device</span>}
                </td>
                <td>{formatDateTime(s.startedAt, me.timezone)}</td>
                <td>{formatDateTime(s.lastActiveAt, me.timezone)}</td>
                <td className="num">
                  {!s.current && (
                    <button
                      className="btn btn-sm btn-danger"
                      type="button"
                      disabled={revoke.isPending}
                      onClick={() => revoke.mutate(s.id)}
                    >
                      Sign out
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}

export function SecuritySettings() {
  return (
    <>
      <MfaCard />
      <SessionsCard />
    </>
  );
}
