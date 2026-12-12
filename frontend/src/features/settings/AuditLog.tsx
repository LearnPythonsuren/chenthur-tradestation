import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { Empty, ErrorAlert, Loading } from '../../components/ui';
import { ApiError } from '../../services/http';
import type { AuditEventDto, PagedResult } from '../../types/api';
import { formatDateTime } from '../../utils/time';
import { useMe } from '../auth/AuthProvider';

export function AuditTable({ events, timezone }: { events: AuditEventDto[]; timezone: string }) {
  if (events.length === 0) return <Empty>No audit events.</Empty>;
  return (
    <table className="table">
      <thead>
        <tr>
          <th>Time</th>
          <th>Action</th>
          <th>Resource</th>
          <th>Details</th>
        </tr>
      </thead>
      <tbody>
        {events.map((e) => (
          <tr key={e.id}>
            <td style={{ whiteSpace: 'nowrap' }}>{formatDateTime(e.createdAt, timezone, true)}</td>
            <td className="mono">{e.action}</td>
            <td>
              {e.resourceType}
              {e.resourceId && <div className="muted mono">{e.resourceId}</div>}
            </td>
            <td className="muted">
              {Object.entries(e.metadata)
                .map(([k, v]) => `${k}: ${v ?? '—'}`)
                .join(' · ')}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

export function Pager({
  data,
  page,
  setPage,
}: {
  data?: PagedResult<unknown>;
  page: number;
  setPage: (p: number) => void;
}) {
  if (!data) return null;
  const pages = Math.max(1, Math.ceil(data.total / data.pageSize));
  return (
    <div className="actions" style={{ marginTop: '0.75rem', justifyContent: 'flex-end' }}>
      <span className="muted">
        Page {page} of {pages} · {data.total} events
      </span>
      <button className="btn btn-sm" type="button" disabled={page <= 1} onClick={() => setPage(page - 1)}>
        Previous
      </button>
      <button className="btn btn-sm" type="button" disabled={page >= pages} onClick={() => setPage(page + 1)}>
        Next
      </button>
    </div>
  );
}

export function AuditLog({
  scope,
  load,
}: {
  scope: string;
  load: (page: number) => Promise<PagedResult<AuditEventDto>>;
}) {
  const me = useMe();
  const [page, setPage] = useState(1);
  const events = useQuery({ queryKey: ['audit', scope, page], queryFn: () => load(page) });
  const notEntitled = events.error instanceof ApiError && events.error.code === 'FEATURE_NOT_ENTITLED';
  return (
    <section className="card">
      <h2>Audit log</h2>
      {events.isLoading && <Loading />}
      {notEntitled ? (
        <div className="alert alert-warning">The audit log is not included in your current plan.</div>
      ) : (
        <ErrorAlert error={events.error} />
      )}
      {events.data && <AuditTable events={events.data.items} timezone={me.timezone} />}
      <Pager data={events.data} page={page} setPage={setPage} />
    </section>
  );
}
