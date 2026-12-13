import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { StatusBadge } from '../../../components/ui';
import { licenceApi, systemApi } from '../../../services/api';
import { ApiError } from '../../../services/http';
import { formatDate } from '../../../utils/time';
import { useMe } from '../../auth/AuthProvider';
import { summarize, useConnections } from '../../data-connections/model';
import { useLiveMarket } from '../market/MarketProvider';
import { Panel, type FrameProps } from '../Panel';

function ago(ms: number): string {
  const seconds = Math.max(0, Math.round((Date.now() - ms) / 1000));
  return seconds < 60 ? `${seconds} s ago` : `${Math.round(seconds / 60)} min ago`;
}

export function StatusWidget({ frame }: { frame: FrameProps }) {
  const me = useMe();
  const market = useLiveMarket();
  const system = useQuery({ queryKey: ['system-info'], queryFn: systemApi.info, refetchInterval: 60_000, retry: 1 });
  const licence = useQuery({ queryKey: ['licence', 'current'], queryFn: licenceApi.current, retry: false });
  const noLicence = licence.error instanceof ApiError && licence.error.status === 404;
  const connections = useConnections();
  const data = summarize(connections.data ?? []);
  return (
    <Panel title="Account & connections" {...frame}>
      <dl className="kv status-kv">
        <dt>Workspace</dt>
        <dd>
          {me.tenantName} · {me.tenantRole}
        </dd>
        <dt>Licence</dt>
        <dd>
          {licence.data ? (
            <>
              {licence.data.planName} {licence.data.isTrial && <span className="badge">Trial</span>}{' '}
              <StatusBadge status={licence.data.status} />
              <div className="muted">
                {licence.data.expiresAt ? `Until ${formatDate(licence.data.expiresAt, me.timezone)}` : 'No expiry'}
              </div>
            </>
          ) : noLicence ? (
            'None assigned'
          ) : licence.isError ? (
            'Unavailable'
          ) : (
            'Loading…'
          )}{' '}
          <Link to="/settings/licence">Manage</Link>
        </dd>
        <dt>Server</dt>
        <dd>{system.isSuccess ? 'Connected' : system.isError ? 'Unreachable' : 'Checking…'}</dd>
        <dt>Market data</dt>
        <dd>
          {market.mode === 'demo' ? (
            <>
              Demo simulator · updated {ago(market.feed.updatedAt())}
              <div className="muted">Simulated in this browser; no exchange time.</div>
            </>
          ) : data.connected.length > 0 ? (
            <>
              {data.connected.map((c) => c.displayName).join(', ')} connected <Link to="/data-connections">Manage</Link>
              <div className="muted">Session open; quotes arrive with instrument subscriptions (Phase 3).</div>
            </>
          ) : data.total > 0 ? (
            <>
              {data.total} set up, none connected <Link to="/data-connections">Open</Link>
            </>
          ) : (
            <>
              None connected <Link to="/data-connections">Connect</Link>
            </>
          )}
        </dd>
        <dt>Broker</dt>
        <dd>None connected</dd>
        <dt>Trading</dt>
        <dd>
          <span className="badge badge-paper">PAPER</span> Live trading off
        </dd>
        <dt>Sign-in</dt>
        <dd>
          {me.mfaEnabled ? (
            'Two-step verification on'
          ) : (
            <>
              Two-step verification off. <Link to="/settings/security">Enable MFA</Link>
            </>
          )}
        </dd>
      </dl>
      <p className="status-more">
        <Link to="/getting-started">Getting started and modules</Link>
      </p>
    </Panel>
  );
}
