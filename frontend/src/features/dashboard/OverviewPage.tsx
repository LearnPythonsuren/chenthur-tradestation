import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { MAIN_NAV } from '../../app/navigation';
import { Empty, ErrorAlert, PageHeader, StatusBadge } from '../../components/ui';
import { licenceApi } from '../../services/api';
import { ApiError } from '../../services/http';
import { formatDate } from '../../utils/time';
import { useMe } from '../auth/AuthProvider';
import { summarize, useConnections } from '../data-connections/model';

export function OverviewPage() {
  const me = useMe();
  const licence = useQuery({ queryKey: ['licence', 'current'], queryFn: licenceApi.current, retry: false });
  const entitlements = useQuery({ queryKey: ['entitlements'], queryFn: licenceApi.features });
  const noLicence = licence.error instanceof ApiError && licence.error.status === 404;
  const enabled = Object.entries(entitlements.data?.features ?? {}).filter(([, on]) => on).length;
  const connections = useConnections();
  const data = summarize(connections.data ?? []);

  return (
    <>
      <PageHeader title={`Welcome, ${me.displayName}`} description={`${me.tenantName} · ${me.tenantRole}`} />
      {!me.mfaEnabled && (
        <div className="alert alert-warning">
          Protect your account with two-step verification. <Link to="/settings/security">Enable MFA</Link>
        </div>
      )}
      <div className="grid">
        <section className="card" aria-labelledby="ov-licence">
          <div className="card-header">
            <h2 id="ov-licence">Licence</h2>
            <Link to="/settings/licence">Manage</Link>
          </div>
          {licence.isLoading && <p className="muted">Loading…</p>}
          {noLicence && <p>No licence is assigned to this workspace.</p>}
          {licence.error && !noLicence && <ErrorAlert error={licence.error} />}
          {licence.data && (
            <dl className="kv">
              <dt>Plan</dt>
              <dd>
                {licence.data.planName} {licence.data.isTrial && <span className="badge">Trial</span>}
              </dd>
              <dt>Status</dt>
              <dd>
                <StatusBadge status={licence.data.status} />
              </dd>
              <dt>Valid until</dt>
              <dd>{licence.data.expiresAt ? formatDate(licence.data.expiresAt, me.timezone) : 'No expiry'}</dd>
              <dt>Devices</dt>
              <dd>
                {licence.data.activeDevices} of {licence.data.maxDevices}
              </dd>
              <dt>Features</dt>
              <dd>{enabled} enabled</dd>
            </dl>
          )}
        </section>

        <section className="card" aria-labelledby="ov-data">
          <div className="card-header">
            <h2 id="ov-data">Market data</h2>
            {data.connected.length > 0 ? (
              <span className="badge badge-success">Connected</span>
            ) : (
              <span className="badge">Not connected</span>
            )}
          </div>
          {data.total === 0 ? (
            <Empty>
              No data connection. Connect your own authorized market-data provider under{' '}
              <Link to="/data-connections">Data Connections</Link>. Outside demo mode, prices are never simulated.
            </Empty>
          ) : (
            <>
              <p>
                {data.total} data connection{data.total === 1 ? '' : 's'} set up, {data.connected.length} connected.{' '}
                <Link to="/data-connections">Manage</Link>
              </p>
              <p className="muted">
                Live quotes stream to the <Link to="/">workspace</Link> watchlist for instruments your connections are
                entitled to. Nothing is simulated outside demo mode.
              </p>
            </>
          )}
        </section>

        <section className="card" aria-labelledby="ov-trading">
          <div className="card-header">
            <h2 id="ov-trading">Trading mode</h2>
            <span className="badge badge-paper">PAPER</span>
          </div>
          <p>Automated and live order execution is off.</p>
          <p className="muted">
            Paper trading arrives in Phase 5. Live trading will need your explicit opt-in, a separately authorized
            broker connection, risk limits and a kill switch.
          </p>
        </section>

        <section className="card" aria-labelledby="ov-start">
          <h2 id="ov-start">Getting started</h2>
          <ol style={{ margin: 0, paddingLeft: '1.2rem' }}>
            <li>E-mail verified {me.emailVerified ? '✓' : ''}</li>
            <li>Two-step verification {me.mfaEnabled ? '✓' : <Link to="/settings/security">— enable now</Link>}</li>
            <li>
              Workspace timezone: <span className="mono">{me.timezone}</span> (
              <Link to="/settings/organization">change</Link>)
            </li>
            <li>
              Data provider {data.connected.length > 0 ? '✓' : <Link to="/data-connections">— connect yours</Link>}
            </li>
          </ol>
        </section>
      </div>

      <section className="card" style={{ marginTop: '1rem' }} aria-labelledby="ov-roadmap">
        <h2 id="ov-roadmap">Modules</h2>
        <table className="table">
          <thead>
            <tr>
              <th>Module</th>
              <th>Availability</th>
              <th>In your plan</th>
            </tr>
          </thead>
          <tbody>
            {MAIN_NAV.filter((n) => n.phase).map((n) => (
              <tr key={n.path}>
                <td>
                  <Link to={n.path}>{n.label}</Link>
                </td>
                <td className="muted">Phase {n.phase}</td>
                <td>{n.feature ? (entitlements.data?.features[n.feature] ? 'Yes' : 'No') : '—'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
    </>
  );
}
