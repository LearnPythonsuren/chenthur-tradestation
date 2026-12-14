import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { Link, useLocation, useNavigate, useParams } from 'react-router-dom';
import { Empty, ErrorAlert, Field, Loading, PageHeader } from '../../components/ui';
import { connectionApi, providerApi } from '../../services/api';
import { ApiError } from '../../services/http';
import type {
  ConnectionTestResponse,
  ProviderCapabilitiesDto,
  ProviderConnectionDto,
  ProviderConnectionHealthDto,
  ProviderDto,
  ProviderEntitlementDto,
} from '../../types/api';
import { must } from '../../utils/must';
import { formatDateTime } from '../../utils/time';
import { useMe } from '../auth/AuthProvider';
import {
  canManageDataConnections,
  CONNECTIONS_KEY,
  dataTypeLabel,
  hasCurrentSuccessfulTest,
  hintText,
  isActive,
  isTransitional,
  useProviders,
} from './model';
import { splitFields, validateFields, type FieldValues } from './fields';
import { ConnectionStatusBadge, CredentialFields, SyntheticBadge } from './parts';

const pollEvery = (data: Pick<ProviderConnectionDto, 'status' | 'desiredState'> | undefined) =>
  !data ? false : isTransitional(data) ? 2_000 : data.desiredState === 'Connected' ? 5_000 : 30_000;

export function ConnectionDetailPage() {
  const { id = '' } = useParams();
  const me = useMe();
  const location = useLocation();
  const canManage = canManageDataConnections(me.tenantRole);
  const connection = useQuery({
    queryKey: [...CONNECTIONS_KEY, id],
    queryFn: () => connectionApi.get(id),
    refetchInterval: (q) => pollEvery(q.state.data),
  });
  const health = useQuery({
    queryKey: [...CONNECTIONS_KEY, id, 'health'],
    queryFn: () => connectionApi.health(id),
    enabled: connection.isSuccess,
    refetchInterval: (q) => pollEvery(q.state.data),
  });
  const providers = useProviders();
  const c = connection.data;
  const provider = providers.data?.find((p) => p.code === c?.providerCode);
  const [lastTest, setLastTest] = useState<ConnectionTestResponse | null>(null);

  if (connection.error instanceof ApiError && connection.error.status === 404) {
    return (
      <>
        <PageHeader title="Data connection not found" />
        <Empty>
          This connection does not exist, was deleted, or belongs to another workspace.{' '}
          <Link to="/data-connections">Back to Data Connections</Link>
        </Empty>
      </>
    );
  }
  if (!c) {
    return connection.error ? <ErrorAlert error={connection.error} /> : <Loading />;
  }

  const created = (location.state as { created?: boolean } | null)?.created === true && c.lastTest === null;
  return (
    <>
      <p className="muted" style={{ marginBottom: '0.25rem' }}>
        <Link to="/data-connections">Data Connections</Link> /
      </p>
      <PageHeader
        title={c.displayName}
        description={
          <>
            {c.providerName} · {c.environment} {c.synthetic && <SyntheticBadge />}
          </>
        }
        actions={
          canManage && (
            <LifecycleActions
              connection={c}
              onTested={setLastTest}
              testRequiresDisconnect={provider?.testRequiresDisconnect === true}
            />
          )
        }
      />
      {created && (
        <div className="alert alert-success" role="status">
          Connection saved. Test it to check the credentials with {c.providerName}.
        </div>
      )}
      {lastTest && <TestOutcome result={lastTest} />}
      {c.synthetic && (
        <div className="alert alert-warning">
          This is a simulator. Its sessions carry synthetic heartbeats, never real market data.
        </div>
      )}

      <div className="grid">
        <HealthCard connection={c} health={health.data} error={health.error} />
        <TestCard connection={c} />
      </div>
      <div className="grid" style={{ marginTop: '1rem' }}>
        <CredentialsCard connection={c} provider={provider} canManage={canManage} />
        <SettingsCard connection={c} capabilities={health.data?.accountCapabilities ?? null} canManage={canManage} />
      </div>
      <CapabilitiesCard connection={c} accountCapabilities={health.data?.accountCapabilities ?? null} />
      <EntitlementsCard connection={c} />
      {canManage && <DeleteCard connection={c} />}
    </>
  );
}

function useInvalidateConnections() {
  const queryClient = useQueryClient();
  return () => queryClient.invalidateQueries({ queryKey: CONNECTIONS_KEY });
}

function LifecycleActions({
  connection: c,
  onTested,
  testRequiresDisconnect,
}: {
  connection: ProviderConnectionDto;
  onTested: (result: ConnectionTestResponse | null) => void;
  /** The provider allows one session per key, so a test would end the live session. */
  testRequiresDisconnect: boolean;
}) {
  const invalidate = useInvalidateConnections();
  const test = useMutation({
    mutationFn: () => connectionApi.test(c.id),
    onMutate: () => onTested(null),
    onSuccess: (result) => {
      onTested(result);
      return invalidate();
    },
  });
  const connect = useMutation({ mutationFn: () => connectionApi.connect(c.id), onSuccess: invalidate });
  const disconnect = useMutation({ mutationFn: () => connectionApi.disconnect(c.id), onSuccess: invalidate });
  const active = isActive(c);
  const verified = hasCurrentSuccessfulTest(c);
  const busy = test.isPending || connect.isPending || disconnect.isPending;
  const testBlocked = testRequiresDisconnect && active;

  return (
    <div className="lifecycle">
      <div className="actions">
        <button
          type="button"
          className="btn"
          disabled={busy || testBlocked}
          title={testBlocked ? 'Disconnect first: this provider allows one session per key.' : undefined}
          onClick={() => test.mutate()}
        >
          {test.isPending ? 'Testing…' : 'Test connection'}
        </button>
        {active ? (
          <button
            type="button"
            className="btn"
            disabled={busy || c.status === 'Disconnecting'}
            onClick={() => disconnect.mutate()}
          >
            {c.status === 'Disconnecting' ? 'Disconnecting…' : 'Disconnect'}
          </button>
        ) : (
          <button
            type="button"
            className="btn btn-primary"
            disabled={busy || !verified}
            title={verified ? undefined : 'Test the connection successfully first.'}
            onClick={() => connect.mutate()}
          >
            Connect
          </button>
        )}
      </div>
      {!active && !verified && <span className="hint muted">Connect is available after a successful test.</span>}
      {testBlocked && (
        <span className="hint muted">
          Testing is off while connected: {c.providerName} allows one session per key, so a test would end the live
          session. Disconnect first.
        </span>
      )}
      <ErrorAlert error={test.error ?? connect.error ?? disconnect.error} />
    </div>
  );
}

function TestOutcome({ result }: { result: ConnectionTestResponse }) {
  return result.succeeded ? (
    <div className="alert alert-success" role="status">
      Test passed in {result.latencyMs} ms. The provider reported {result.entitlementCount} entitlements.
    </div>
  ) : (
    <div className="alert alert-error" role="alert">
      Test failed: {result.message ?? 'The provider rejected the request.'}{' '}
      {result.errorCode && <span className="mono">({result.errorCode})</span>}
    </div>
  );
}

function HealthCard({
  connection: c,
  health: h,
  error,
}: {
  connection: ProviderConnectionDto;
  health: ProviderConnectionHealthDto | undefined;
  error: unknown;
}) {
  const me = useMe();
  const tz = me.timezone;
  return (
    <section className="card" aria-labelledby="dc-health">
      <div className="card-header">
        <h2 id="dc-health">Session health</h2>
        <ConnectionStatusBadge status={h?.status ?? c.status} />
      </div>
      <ErrorAlert error={error} />
      {h?.waitingForWorker && (
        <div className="alert alert-warning" role="status">
          Waiting for the market-data worker to open the session. If this lasts more than a minute, check that the
          market-data worker service is running.
        </div>
      )}
      {h?.stale && (
        <div className="alert alert-warning" role="status">
          No report from the market-data worker for over {h.staleAfterSeconds} seconds. The session may be down.
        </div>
      )}
      {!h ? (
        <Loading />
      ) : (
        <dl className="kv">
          <dt>Requested</dt>
          <dd>{h.desiredState}</dd>
          <dt>Last heartbeat</dt>
          <dd>
            {h.lastHeartbeatAt
              ? `${formatDateTime(h.lastHeartbeatAt, tz, true)} (${h.heartbeatAgeSeconds ?? 0} s ago)`
              : '—'}
          </dd>
          <dt>Messages this session</dt>
          <dd>{h.eventsReceived.toLocaleString('en-IN')}</dd>
          <dt>Last message received</dt>
          <dd>{formatDateTime(h.lastEventAt, tz, true)}</dd>
          <dt>Reconnect attempts</dt>
          <dd>
            {h.reconnectAttempts}
            {h.nextRetryAt && ` · next try ${formatDateTime(h.nextRetryAt, tz, true)}`}
          </dd>
          <dt>Last connected</dt>
          <dd>{formatDateTime(h.lastConnectedAt, tz)}</dd>
          <dt>Last disconnected</dt>
          <dd>{formatDateTime(h.lastDisconnectedAt, tz)}</dd>
          <dt>Rate limit</dt>
          <dd>
            {h.rateLimit ? (
              <>
                {h.rateLimit.remaining ?? '?'} of {h.rateLimit.limit ?? '?'} left ({h.rateLimit.scope})
                {h.rateLimit.resetsAt && ` · resets ${formatDateTime(h.rateLimit.resetsAt, tz, true)}`}
              </>
            ) : (
              'Not reported'
            )}
          </dd>
          <dt>Last error</dt>
          <dd>
            {h.lastError ? (
              <>
                <span className="mono">{h.lastError.code}</span> {h.lastError.message}
                <div className="muted">{formatDateTime(h.lastError.at, tz, true)}</div>
              </>
            ) : (
              'None'
            )}
          </dd>
        </dl>
      )}
      <p className="muted" style={{ marginTop: '0.75rem' }}>
        An open session carries quotes only for instruments someone in your workspace is watching; the session
        subscribes and unsubscribes them as watchlists change.
      </p>
    </section>
  );
}

function TestCard({ connection: c }: { connection: ProviderConnectionDto }) {
  const me = useMe();
  const t = c.lastTest;
  const outdated = t !== null && Date.parse(t.testedAt) < Date.parse(c.credentialsUpdatedAt);
  return (
    <section className="card" aria-labelledby="dc-test">
      <h2 id="dc-test">Last test</h2>
      {!t ? (
        <Empty>Not tested yet.</Empty>
      ) : (
        <dl className="kv">
          <dt>Result</dt>
          <dd>
            {t.succeeded ? (
              <span className="badge badge-success">Passed</span>
            ) : (
              <span className="badge badge-danger">Failed</span>
            )}
            {outdated && <span className="muted"> (before the credentials were last replaced)</span>}
          </dd>
          <dt>When</dt>
          <dd>{formatDateTime(t.testedAt, me.timezone, true)}</dd>
          <dt>Response time</dt>
          <dd>{t.latencyMs !== null ? `${t.latencyMs} ms` : '—'}</dd>
          {t.errorCode && (
            <>
              <dt>Error</dt>
              <dd className="mono">{t.errorCode}</dd>
            </>
          )}
          {t.message && (
            <>
              <dt>Message</dt>
              <dd>{t.message}</dd>
            </>
          )}
        </dl>
      )}
    </section>
  );
}

function CredentialsCard({
  connection: c,
  provider,
  canManage,
}: {
  connection: ProviderConnectionDto;
  provider: ProviderDto | undefined;
  canManage: boolean;
}) {
  const me = useMe();
  const [editing, setEditing] = useState(false);
  const [replaced, setReplaced] = useState(false);
  const active = isActive(c);
  const secretFields = provider?.fields.filter((f) => f.kind === 'secret') ?? [];
  const textFields = provider?.fields.filter((f) => f.kind === 'text') ?? [];

  return (
    <section className="card" aria-labelledby="dc-creds">
      <h2 id="dc-creds">Credentials</h2>
      {replaced && (
        <div className="alert alert-success" role="status">
          Credentials replaced. Test the connection again before connecting.
        </div>
      )}
      <dl className="kv">
        {secretFields.map((f) => (
          <div key={f.key} style={{ display: 'contents' }}>
            <dt>{f.label}</dt>
            <dd>{hintText(c.credentialHints[f.key])}</dd>
          </div>
        ))}
        {textFields.map((f) => (
          <div key={f.key} style={{ display: 'contents' }}>
            <dt>{f.label}</dt>
            <dd>{c.settings[f.key] ?? '—'}</dd>
          </div>
        ))}
        <dt>Updated</dt>
        <dd>{formatDateTime(c.credentialsUpdatedAt, me.timezone)}</dd>
      </dl>
      <p className="muted">Stored secrets cannot be viewed or copied. To change them, replace all of them.</p>
      {canManage &&
        provider &&
        (editing ? (
          <ReplaceCredentialsForm
            connection={c}
            provider={provider}
            onDone={(ok) => {
              setEditing(false);
              setReplaced(ok);
            }}
          />
        ) : (
          <>
            <button
              type="button"
              className="btn btn-sm"
              disabled={active}
              onClick={() => {
                setReplaced(false);
                setEditing(true);
              }}
            >
              Replace credentials
            </button>
            {active && <span className="muted"> Disconnect first to replace the credentials.</span>}
          </>
        ))}
    </section>
  );
}

function ReplaceCredentialsForm({
  connection: c,
  provider,
  onDone,
}: {
  connection: ProviderConnectionDto;
  provider: ProviderDto;
  onDone: (replaced: boolean) => void;
}) {
  const invalidate = useInvalidateConnections();
  const [values, setValues] = useState<FieldValues>({});
  const [errors, setErrors] = useState<Record<string, string>>({});
  const replace = useMutation({
    mutationFn: (body: { settings: Record<string, string>; secrets: Record<string, string> }) =>
      connectionApi.replaceCredentials(c.id, body),
    gcTime: 0,
    onSuccess: async () => {
      setValues({});
      await invalidate();
      onDone(true);
    },
  });
  const submit = (e: FormEvent) => {
    e.preventDefault();
    const found = validateFields(provider.fields, values);
    setErrors(found);
    if (Object.keys(found).length === 0) replace.mutate(splitFields(provider.fields, values));
  };
  return (
    <form onSubmit={submit} noValidate aria-label="Replace credentials">
      <CredentialFields
        fields={provider.fields}
        values={values}
        errors={errors}
        onChange={(id, value) => setValues((v) => ({ ...v, [id]: value }))}
        disabled={replace.isPending}
      />
      <ErrorAlert error={replace.error} />
      <div className="actions">
        <button type="submit" className="btn btn-primary btn-sm" disabled={replace.isPending}>
          {replace.isPending ? 'Saving…' : 'Save new credentials'}
        </button>
        <button type="button" className="btn btn-sm" onClick={() => onDone(false)}>
          Cancel
        </button>
      </div>
    </form>
  );
}

function SettingsCard({
  connection: c,
  capabilities,
  canManage,
}: {
  connection: ProviderConnectionDto;
  capabilities: ProviderCapabilitiesDto | null;
  canManage: boolean;
}) {
  const invalidate = useInvalidateConnections();
  const [name, setName] = useState(c.displayName);
  const [segments, setSegments] = useState<Record<string, string[]>>(c.selectedSegments);
  const [saved, setSaved] = useState(false);
  const update = useMutation({
    mutationFn: () =>
      connectionApi.update(c.id, {
        displayName: name.trim(),
        // An exchange with nothing ticked is left out: that means every entitled segment.
        selectedSegments: Object.fromEntries(Object.entries(segments).filter(([, list]) => list.length > 0)),
      }),
    onMutate: () => setSaved(false),
    onSuccess: async () => {
      setSaved(true);
      await invalidate();
    },
  });
  const toggle = (exchange: string, segment: string, on: boolean) =>
    setSegments((s) => {
      const current = s[exchange] ?? [];
      const next = on ? [...current, segment] : current.filter((x) => x !== segment);
      return { ...s, [exchange]: [...new Set(next)].sort() };
    });

  return (
    <section className="card" aria-labelledby="dc-settings">
      <h2 id="dc-settings">Exchanges and segments</h2>
      <form
        onSubmit={(e) => {
          e.preventDefault();
          if (name.trim()) update.mutate();
        }}
        aria-label="Connection settings"
      >
        <Field
          label="Name"
          value={name}
          maxLength={100}
          onChange={(e) => setName(e.target.value)}
          disabled={!canManage}
          error={name.trim() ? undefined : 'Name is required.'}
        />
        {!capabilities ? (
          <p className="muted">Test the connection to see which exchanges and segments your provider account offers.</p>
        ) : (
          <>
            <p className="muted">Leave an exchange with nothing ticked to use every segment you are entitled to.</p>
            {capabilities.exchanges.map((ex) => (
              <fieldset key={ex.code} className="segment-choice">
                <legend>
                  {ex.name} <span className="mono muted">{ex.code}</span>
                </legend>
                {ex.segments.map((seg) => (
                  <label key={seg.code} className="choice">
                    <input
                      type="checkbox"
                      checked={(segments[ex.code] ?? []).includes(seg.code)}
                      onChange={(e) => toggle(ex.code, seg.code, e.target.checked)}
                      disabled={!canManage}
                    />
                    <span>
                      {seg.name} <span className="mono muted">{seg.code}</span>
                    </span>
                  </label>
                ))}
              </fieldset>
            ))}
          </>
        )}
        <ErrorAlert error={update.error} />
        {saved && (
          <div className="alert alert-success" role="status">
            Saved.
          </div>
        )}
        {canManage && (
          <button type="submit" className="btn btn-sm" disabled={update.isPending || !name.trim()}>
            Save
          </button>
        )}
      </form>
    </section>
  );
}

function CapabilitiesCard({
  connection: c,
  accountCapabilities,
}: {
  connection: ProviderConnectionDto;
  accountCapabilities: ProviderCapabilitiesDto | null;
}) {
  const declared = useQuery({
    queryKey: ['providers', c.providerCode, 'capabilities'],
    queryFn: () => providerApi.capabilities(c.providerCode),
    enabled: accountCapabilities === null,
    staleTime: 5 * 60_000,
  });
  const caps = accountCapabilities ?? declared.data;
  return (
    <section className="card" aria-labelledby="dc-caps">
      <div className="card-header">
        <h2 id="dc-caps">Capabilities</h2>
        <span className="muted">
          {accountCapabilities ? 'Reported for your account at the last test' : 'Declared by the adapter'}
        </span>
      </div>
      <ErrorAlert error={declared.error} />
      {!caps ? (
        <Loading />
      ) : (
        <>
          <dl className="kv">
            <dt>Data types</dt>
            <dd>
              <ul className="chips">
                {caps.dataTypes.map((t) => (
                  <li key={t}>{dataTypeLabel(t)}</li>
                ))}
              </ul>
            </dd>
            <dt>Exchanges</dt>
            <dd>
              {caps.exchanges.map((ex) => (
                <div key={ex.code}>
                  {ex.name}: {ex.segments.map((s) => s.name).join(', ')}
                </div>
              ))}
            </dd>
            <dt>Limits</dt>
            <dd>
              Sessions {caps.limits.maxSessionsPerConnection ?? 'not published'} · subscriptions{' '}
              {caps.limits.maxSubscriptions ?? 'not published'} (
              {caps.limits.maxSubscriptionsPerRequest ?? 'not published'} per request) · requests per second{' '}
              {caps.limits.requestsPerSecond ?? 'not published'}
            </dd>
            <dt>Exchange timestamps</dt>
            <dd>
              {caps.providesExchangeTimestamps
                ? 'Provided'
                : 'Not provided: times shown are when the terminal received each message, labelled as such.'}
            </dd>
            <dt>Sequence numbers</dt>
            <dd>{caps.providesSequenceNumbers ? 'Provided (gaps are detected)' : 'Not provided'}</dd>
          </dl>
        </>
      )}
    </section>
  );
}

function EntitlementsCard({ connection: c }: { connection: ProviderConnectionDto }) {
  const me = useMe();
  const entitlements = useQuery({
    queryKey: [...CONNECTIONS_KEY, c.id, 'entitlements'],
    queryFn: () => connectionApi.entitlements(c.id),
  });
  const groups = new Map<string, ProviderEntitlementDto[]>();
  for (const e of entitlements.data ?? []) {
    const key = `${e.exchangeCode}/${e.segmentCode}`;
    groups.set(key, [...(groups.get(key) ?? []), e]);
  }
  return (
    <section className="card" aria-labelledby="dc-ent">
      <div className="card-header">
        <h2 id="dc-ent">Entitlements</h2>
        <span className="muted">What your provider account may receive, as it reported at the last test</span>
      </div>
      <ErrorAlert error={entitlements.error} />
      {entitlements.isLoading ? (
        <Loading />
      ) : groups.size === 0 ? (
        <Empty>No entitlements recorded. A successful test fetches them from the provider.</Empty>
      ) : (
        <table className="table">
          <thead>
            <tr>
              <th>Exchange</th>
              <th>Segment</th>
              <th>Data</th>
              <th>Source</th>
              <th>Verified</th>
            </tr>
          </thead>
          <tbody>
            {[...groups.entries()].map(([key, list]) => {
              const first = must(list[0], 'entitlement');
              return (
                <tr key={key}>
                  <td className="mono">{first.exchangeCode}</td>
                  <td className="mono">{first.segmentCode}</td>
                  <td>
                    <ul className="chips">
                      {list.map((e) => (
                        <li key={e.id} className={e.effective ? undefined : 'chip-off'}>
                          {dataTypeLabel(e.dataType)}
                          {!e.effective && <span className="sr-only"> (not in effect)</span>}
                        </li>
                      ))}
                    </ul>
                  </td>
                  <td>{first.source === 'ProviderReported' ? 'Provider' : 'Declared'}</td>
                  <td>{formatDateTime(first.verifiedAt, me.timezone)}</td>
                </tr>
              );
            })}
          </tbody>
        </table>
      )}
    </section>
  );
}

function DeleteCard({ connection: c }: { connection: ProviderConnectionDto }) {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [confirming, setConfirming] = useState(false);
  const remove = useMutation({
    mutationFn: () => connectionApi.remove(c.id),
    onSuccess: async () => {
      queryClient.removeQueries({ queryKey: [...CONNECTIONS_KEY, c.id] });
      await queryClient.invalidateQueries({ queryKey: CONNECTIONS_KEY });
      navigate('/data-connections', { replace: true });
    },
  });
  return (
    <section className="card danger-zone" aria-labelledby="dc-delete">
      <h2 id="dc-delete">Delete connection</h2>
      <p>
        Deleting closes any open session and permanently erases the stored credentials and entitlements. Database
        backups taken earlier still hold the encrypted copy until they expire.
      </p>
      <ErrorAlert error={remove.error} />
      {confirming ? (
        <div className="actions">
          <button type="button" className="btn btn-danger" disabled={remove.isPending} onClick={() => remove.mutate()}>
            {remove.isPending ? 'Deleting…' : `Delete “${c.displayName}”`}
          </button>
          <button type="button" className="btn" onClick={() => setConfirming(false)}>
            Keep it
          </button>
        </div>
      ) : (
        <button type="button" className="btn btn-danger" onClick={() => setConfirming(true)}>
          Delete…
        </button>
      )}
    </section>
  );
}
