import { Link } from 'react-router-dom';
import { Empty, ErrorAlert, Loading, PageHeader } from '../../components/ui';
import type { ProviderDto } from '../../types/api';
import { formatDateTime } from '../../utils/time';
import { useMe } from '../auth/AuthProvider';
import { canManageDataConnections, useConnectionAllowance, useConnections, useProviders } from './model';
import { ConnectionStatusBadge, SyntheticBadge, UnverifiedBadge } from './parts';

export function DataSeparationNotice() {
  return (
    <div className="alert alert-info">
      A data connection only receives market data with your own provider account. It can never place orders: broker
      accounts are connected separately (Phase 6), and live trading stays off until you opt in.
    </div>
  );
}

export function DataConnectionsPage() {
  const me = useMe();
  const canManage = canManageDataConnections(me.tenantRole);
  const connections = useConnections();
  const providers = useProviders();
  const allowance = useConnectionAllowance();
  const count = connections.data?.length ?? 0;
  const atLimit = allowance !== null && count >= allowance;

  return (
    <>
      <PageHeader
        title="Data Connections"
        description="Connect market-data providers with your own credentials. Secrets are encrypted when saved and never shown again."
        actions={
          canManage && (
            <Link
              to="new"
              className="btn btn-primary"
              aria-disabled={atLimit || undefined}
              onClick={(e) => atLimit && e.preventDefault()}
            >
              Add connection
            </Link>
          )
        }
      />
      <DataSeparationNotice />
      {!canManage && (
        <div className="alert alert-warning">
          Your role ({me.tenantRole}) can view data connections. The workspace owner manages them.
        </div>
      )}

      <section className="card" aria-labelledby="dc-list">
        <div className="card-header">
          <h2 id="dc-list">Your connections</h2>
          {allowance !== null && (
            <span className="muted">
              {count} of {allowance} on your plan
            </span>
          )}
        </div>
        {atLimit && canManage && (
          <p className="muted">Your plan allows no more connections. Delete one, or upgrade the plan to add another.</p>
        )}
        <ErrorAlert error={connections.error} />
        {connections.isLoading ? (
          <Loading />
        ) : connections.data && connections.data.length > 0 ? (
          <table className="table">
            <thead>
              <tr>
                <th>Name</th>
                <th>Provider</th>
                <th>Environment</th>
                <th>Status</th>
                <th>Last test</th>
                <th>Last connected</th>
              </tr>
            </thead>
            <tbody>
              {connections.data.map((c) => (
                <tr key={c.id}>
                  <td>
                    <Link to={c.id}>{c.displayName}</Link>
                  </td>
                  <td>
                    {c.providerName} {c.synthetic && <SyntheticBadge />}
                  </td>
                  <td>{c.environment}</td>
                  <td>
                    <ConnectionStatusBadge status={c.status} />
                    {c.lastError && c.status === 'Failed' && <div className="muted mono">{c.lastError.code}</div>}
                  </td>
                  <td>
                    {c.lastTest
                      ? `${c.lastTest.succeeded ? 'Passed' : 'Failed'} · ${formatDateTime(c.lastTest.testedAt, me.timezone)}`
                      : 'Never'}
                  </td>
                  <td>{formatDateTime(c.lastConnectedAt, me.timezone)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        ) : (
          connections.data && (
            <Empty>
              No data connections yet.
              {canManage && ' Add one with your provider account to test the credentials and open a session.'}
            </Empty>
          )
        )}
      </section>

      <section className="card" aria-labelledby="dc-providers">
        <h2 id="dc-providers">Providers</h2>
        <ErrorAlert error={providers.error} />
        {providers.isLoading && <Loading />}
        <ul className="provider-list">
          {providers.data?.map((p) => (
            <ProviderCard key={p.code} provider={p} canAdd={canManage && !atLimit} />
          ))}
        </ul>
      </section>
    </>
  );
}

function ProviderCard({ provider: p, canAdd }: { provider: ProviderDto; canAdd: boolean }) {
  return (
    <li className="provider-card" aria-label={p.displayName}>
      <div className="card-header">
        <h3>
          {p.displayName} {p.synthetic && <SyntheticBadge />}
        </h3>
        {p.enabled && p.availability === 'Unverified' ? (
          <UnverifiedBadge />
        ) : p.enabled ? (
          <span className="badge badge-success">Available</span>
        ) : (
          <span className="badge badge-warning">Not available yet</span>
        )}
      </div>
      <p>{p.description}</p>
      {p.availabilityNote && <p className="muted">{p.availabilityNote}</p>}
      {p.enabled && (
        <p className="muted">
          Environments: {p.environments.join(', ')} · Fields: {p.fields.map((f) => f.label).join(', ')}
        </p>
      )}
      <div className="actions">
        {p.enabled && canAdd && (
          <Link to={`new?provider=${encodeURIComponent(p.code)}`} className="btn btn-sm">
            Connect {p.displayName}
          </Link>
        )}
        {p.documentationUrl && (
          <a href={p.documentationUrl} target="_blank" rel="noopener noreferrer" className="btn btn-sm btn-link">
            Provider documentation
          </a>
        )}
      </div>
    </li>
  );
}
