import { Link } from 'react-router-dom';
import { summarize, useConnections, useHasLiveConnection } from './model';

/**
 * The top-bar data status. It reports the customer's own connection and nothing more: a Phase 2
 * session carries no quotes, so it never suggests that prices are flowing.
 */
export function DataStatusChip() {
  const connections = useConnections();
  const s = summarize(connections.data ?? []);
  const quotesNote = 'Quotes appear once instrument subscriptions arrive (Phase 3).';
  let tone = 'var(--text-muted)';
  let text = 'No data connection';
  let title = 'Connect your own authorized provider under Data Connections.';
  if (s.connected.length > 0) {
    tone = 'var(--success)';
    text =
      s.connected.length === 1
        ? `Data: ${s.connected[0]?.displayName} connected`
        : `Data: ${s.connected.length} connected`;
    title = `Session open with your provider. ${quotesNote}`;
  } else if (s.pending.length > 0) {
    tone = 'var(--warning)';
    text = 'Data: connecting…';
    title = 'Waiting for the provider session to open.';
  } else if (s.failed.length > 0) {
    tone = 'var(--danger)';
    text = 'Data connection failed';
    title = 'Open Data Connections for the error and to reconnect.';
  } else if (s.total > 0) {
    text = 'Data: not connected';
    title = 'A data connection is set up but not connected.';
  }
  return (
    <Link to="/data-connections" className="status" style={{ color: tone }} title={title}>
      <span className="dot" aria-hidden="true" /> {text}
    </Link>
  );
}

/** Body of a market panel that has nothing to show. Says why, truthfully, for the current connection state. */
export function NoMarketData({ children }: { children: React.ReactNode }) {
  const live = useHasLiveConnection();
  return (
    <>
      <p>{children}</p>
      {live ? (
        <p>
          Your data connection is open, but instrument subscriptions and quotes arrive in Phase 3. Nothing is simulated
          meanwhile.
        </p>
      ) : (
        <p>
          Connect your own authorized provider under <Link to="/data-connections">Data Connections</Link>.
        </p>
      )}
    </>
  );
}
