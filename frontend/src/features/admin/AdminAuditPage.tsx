import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { ErrorAlert, Loading, PageHeader } from '../../components/ui';
import { adminApi } from '../../services/api';
import { useMe } from '../auth/AuthProvider';
import { AuditTable, Pager } from '../settings/AuditLog';

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export function AdminAuditPage() {
  const me = useMe();
  const [tenantId, setTenantId] = useState('');
  const [page, setPage] = useState(1);
  const filter = GUID.test(tenantId.trim()) ? tenantId.trim() : undefined;
  const events = useQuery({
    queryKey: ['admin', 'audit', filter, page],
    queryFn: () => adminApi.auditEvents(filter, page),
  });
  return (
    <>
      <PageHeader title="Platform audit log" />
      <section className="card">
        <div className="field" style={{ maxWidth: '28rem' }}>
          <label htmlFor="audit-tenant">Filter by tenant ID</label>
          <input
            id="audit-tenant"
            className="mono"
            value={tenantId}
            onChange={(e) => {
              setTenantId(e.target.value);
              setPage(1);
            }}
            placeholder="All tenants"
          />
        </div>
        {events.isLoading && <Loading />}
        <ErrorAlert error={events.error} />
        {events.data && <AuditTable events={events.data.items} timezone={me.timezone} />}
        <Pager data={events.data} page={page} setPage={setPage} />
      </section>
    </>
  );
}
