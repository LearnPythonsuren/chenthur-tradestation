import { Link } from 'react-router-dom';
import { summarize, useConnections, useHasLiveConnection } from './model';

/**
 * The top-bar data status. It reports the customer's own connection; whether quotes are flowing is shown by the
 * watchlist and the status panel, which see the live stream itself.
 */
export function DataStatusChip() {
  const connections = useConnections();
  const s = summarize(connections.data ?? []);
  const quotesNote = 'Add instruments to a workspace watchlist to stream their quotes.';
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
        <p>Your data connection is open. Live quotes stream to the workspace watchlist; nothing is simulated.</p>
      ) : (
        <p>
          Connect your own authorized provider under <Link to="/data-connections">Data Connections</Link>.
        </p>
      )}
    </>
  );
}
