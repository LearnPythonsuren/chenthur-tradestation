import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Fragment, useState, type FormEvent } from 'react';
import { Empty, ErrorAlert, Field, Loading, PageHeader, StatusBadge } from '../../components/ui';
import { adminApi } from '../../services/api';
import type { AdminTenantDto, IssueLicenceResponse, LicenceDto } from '../../types/api';
import { formatDate } from '../../utils/time';
import { useMe } from '../auth/AuthProvider';

function LicenceActions({ licence, tenantId }: { licence: LicenceDto; tenantId: string }) {
  const queryClient = useQueryClient();
  const refresh = () => {
    void queryClient.invalidateQueries({ queryKey: ['admin', 'tenant-licences', tenantId] });
    void queryClient.invalidateQueries({ queryKey: ['admin', 'tenants'] });
  };
  const act = useMutation({
    mutationFn: async (action: 'suspend' | 'reinstate' | 'revoke' | 'extend') => {
      if (action === 'reinstate') return adminApi.reinstate(licence.id);
      if (action === 'extend') {
        const value = window.prompt('New expiry date (YYYY-MM-DD, UTC end of day)');
        if (!value) return null;
        return adminApi.extend(licence.id, new Date(`${value}T23:59:59Z`).toISOString());
      }
      const reason = window.prompt(action === 'revoke' ? 'Reason for revoking (permanent)' : 'Reason for suspending');
      if (!reason) return null;
      return action === 'revoke' ? adminApi.revoke(licence.id, reason) : adminApi.suspend(licence.id, reason);
    },
    onSuccess: refresh,
  });
  const terminal = licence.status === 'Revoked';
  return (
    <div className="actions">
      <ErrorAlert error={act.error} />
      {licence.status === 'Suspended' ? (
        <button className="btn btn-sm" type="button" onClick={() => act.mutate('reinstate')} disabled={act.isPending}>
          Reinstate
        </button>
      ) : (
        !terminal && (
          <button className="btn btn-sm" type="button" onClick={() => act.mutate('suspend')} disabled={act.isPending}>
            Suspend
          </button>
        )
      )}
      {!terminal && (
        <>
          <button className="btn btn-sm" type="button" onClick={() => act.mutate('extend')} disabled={act.isPending}>
            Extend
          </button>
          <button
            className="btn btn-sm btn-danger"
            type="button"
            onClick={() => act.mutate('revoke')}
            disabled={act.isPending}
          >
            Revoke
          </button>
        </>
      )}
    </div>
  );
}

function IssueLicenceForm({ tenant }: { tenant: AdminTenantDto }) {
  const queryClient = useQueryClient();
  const plans = useQuery({ queryKey: ['admin', 'plans'], queryFn: adminApi.plans });
  const [planCode, setPlanCode] = useState('');
  const [expiresOn, setExpiresOn] = useState('');
  const [issued, setIssued] = useState<IssueLicenceResponse | null>(null);
  const issue = useMutation({
    mutationFn: () =>
      adminApi.issueLicence({
        tenantId: tenant.id,
        planCode,
        expiresAt: expiresOn ? new Date(`${expiresOn}T23:59:59Z`).toISOString() : null,
      }),
    onSuccess: (res) => {
      setIssued(res);
      void queryClient.invalidateQueries({ queryKey: ['admin', 'tenant-licences', tenant.id] });
      void queryClient.invalidateQueries({ queryKey: ['admin', 'tenants'] });
    },
  });

  if (issued) {
    return (
      <div className="alert alert-success">
        Licence issued. Give this key to the customer now; it is shown only once:
        <div className="mono" style={{ fontSize: '1rem', margin: '0.4rem 0' }}>
          {issued.licenceKey}
        </div>
        <button className="btn btn-sm" type="button" onClick={() => setIssued(null)}>
          Done
        </button>
      </div>
    );
  }

  return (
    <form
      onSubmit={(e: FormEvent) => {
        e.preventDefault();
        issue.mutate();
      }}
    >
      <ErrorAlert error={issue.error} />
      <div className="form-row">
        <div className="field">
          <label htmlFor={`plan-${tenant.id}`}>Plan</label>
          <select id={`plan-${tenant.id}`} value={planCode} onChange={(e) => setPlanCode(e.target.value)}>
            <option value="">Choose…</option>
            {plans.data
              ?.filter((p) => p.active)
              .map((p) => (
                <option key={p.id} value={p.code}>
                  {p.name} ({p.code})
                </option>
              ))}
          </select>
        </div>
        <Field
          label="Expires on (optional)"
          type="date"
          value={expiresOn}
          onChange={(e) => setExpiresOn(e.target.value)}
          hint="Defaults to one billing period."
        />
      </div>
      <button className="btn btn-primary btn-sm" type="submit" disabled={!planCode || issue.isPending}>
        Issue licence
      </button>
    </form>
  );
}

function TenantDetail({ tenant }: { tenant: AdminTenantDto }) {
  const me = useMe();
  const licences = useQuery({
    queryKey: ['admin', 'tenant-licences', tenant.id],
    queryFn: () => adminApi.tenantLicences(tenant.id),
  });
  return (
    <div style={{ padding: '0.5rem 0 1rem' }}>
      <h3>Licences</h3>
      {licences.isLoading && <Loading />}
      <ErrorAlert error={licences.error} />
      {licences.data && licences.data.length === 0 && <Empty>No licences.</Empty>}
      {licences.data && licences.data.length > 0 && (
        <table className="table">
          <thead>
            <tr>
              <th>Plan</th>
              <th>Status</th>
              <th>Period</th>
              <th>Devices</th>
              <th>Key</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {licences.data.map((l) => (
              <tr key={l.id}>
                <td>
                  {l.planName} {l.isTrial && <span className="badge">Trial</span>}
                </td>
                <td>
                  <StatusBadge status={l.status} />
                  {l.statusReason && <div className="muted">{l.statusReason}</div>}
                </td>
                <td>
                  {formatDate(l.startsAt, me.timezone)} –{' '}
                  {l.expiresAt ? formatDate(l.expiresAt, me.timezone) : 'no expiry'}
                </td>
                <td>
                  {l.activeDevices}/{l.maxDevices}
                </td>
                <td className="mono">…{l.keyHint}</td>
                <td>
                  <LicenceActions licence={l} tenantId={tenant.id} />
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <h3 style={{ marginTop: '1rem' }}>Issue a licence</h3>
      <IssueLicenceForm tenant={tenant} />
    </div>
  );
}

export function AdminTenantsPage() {
  const me = useMe();
  const [search, setSearch] = useState('');
  const [submitted, setSubmitted] = useState('');
  const [open, setOpen] = useState<string | null>(null);
  const tenants = useQuery({ queryKey: ['admin', 'tenants', submitted], queryFn: () => adminApi.tenants(submitted) });

  return (
    <>
      <PageHeader title="Tenants & licences" description="Every change here is recorded in the audit log." />
      <section className="card">
        <form
          className="actions"
          onSubmit={(e) => {
            e.preventDefault();
            setSubmitted(search.trim());
          }}
        >
          <input
            aria-label="Search tenants by name or owner e-mail"
            placeholder="Search by workspace name or owner e-mail"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            style={{ maxWidth: '28rem' }}
          />
          <button className="btn" type="submit">
            Search
          </button>
        </form>
      </section>
      <section className="card">
        {tenants.isLoading && <Loading />}
        <ErrorAlert error={tenants.error} />
        {tenants.data && tenants.data.items.length === 0 && <Empty>No tenants match.</Empty>}
        {tenants.data && tenants.data.items.length > 0 && (
          <table className="table">
            <thead>
              <tr>
                <th>Workspace</th>
                <th>Owner</th>
                <th>Current licence</th>
                <th>Created</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {tenants.data.items.map((t) => (
                <Fragment key={t.id}>
                  <tr>
                    <td>
                      {t.name}
                      <div className="muted">
                        {t.tenantType} · {t.status}
                      </div>
                    </td>
                    <td>{t.ownerEmail}</td>
                    <td>
                      {t.currentLicence ? (
                        <>
                          {t.currentLicence.planCode} <StatusBadge status={t.currentLicence.status} />
                        </>
                      ) : (
                        <span className="muted">None</span>
                      )}
                    </td>
                    <td>{formatDate(t.createdAt, me.timezone)}</td>
                    <td className="num">
                      <button
                        className="btn btn-sm"
                        type="button"
                        aria-expanded={open === t.id}
                        onClick={() => setOpen(open === t.id ? null : t.id)}
                      >
                        {open === t.id ? 'Close' : 'Manage'}
                      </button>
                    </td>
                  </tr>
                  {open === t.id && (
                    <tr>
                      <td colSpan={5}>
                        <TenantDetail tenant={t} />
                      </td>
                    </tr>
                  )}
                </Fragment>
              ))}
            </tbody>
          </table>
        )}
      </section>
    </>
  );
}
