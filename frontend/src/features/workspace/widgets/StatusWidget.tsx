import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { StatusBadge } from '../../../components/ui';
import { licenceApi, systemApi } from '../../../services/api';
import { ApiError } from '../../../services/http';
import { formatDate, formatDateTime } from '../../../utils/time';
import { useMe } from '../../auth/AuthProvider';
import { summarize, useConnections } from '../../data-connections/model';
import type { LiveMarket } from '../market/liveMarket';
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
          ) : market.mode === 'live' ? (
            <LiveFeedStatus live={market.live} names={new Map(connections.data?.map((c) => [c.id, c.displayName]))} />
          ) : data.connected.length > 0 ? (
            <>
              {data.connected.map((c) => c.displayName).join(', ')} connected <Link to="/data-connections">Manage</Link>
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

const HUB_LABEL = {
  idle: 'Not started',
  connecting: 'Connecting…',
  connected: 'Live',
  reconnecting: 'Reconnecting…',
  disconnected: 'Offline, retrying',
} as const;

function LiveFeedStatus({ live, names }: { live: LiveMarket; names: Map<string, string> }) {
  const me = useMe();
  const rtt = live.roundTripMs();
  const feeds = live.feeds();
  return (
    <>
      Quote stream: {HUB_LABEL[live.state()]}
      {rtt !== null && <span className="muted"> · {rtt} ms round trip</span>} <Link to="/data-connections">Manage</Link>
      <div className="muted">
        Watching {live.watched().length}
        {live.limit() !== null && ` of at most ${live.limit()}`} instruments.
      </div>
      {feeds.length === 0 ? (
        <div className="muted">No feed status received yet.</div>
      ) : (
        <ul className="feed-list">
          {feeds.map((f) => (
            <li key={f.connectionId}>
              <strong>{names.get(f.connectionId) ?? f.providerCode}</strong>: {f.state}
              {f.lastEventAt !== null &&
                ` · last message ${formatDateTime(new Date(f.lastEventAt).toISOString(), me.timezone, true)}`}
              {f.staleInstruments > 0 && ` · ${f.staleInstruments} quiet`}
              {f.sequenceGaps > 0 && ` · ${f.sequenceGaps} sequence gaps`}
              {f.notice && <div className="muted">Provider: {f.notice}</div>}
            </li>
          ))}
        </ul>
      )}
    </>
  );
}
