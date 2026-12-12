import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { ErrorAlert, Field, Loading } from '../../components/ui';
import { tenantApi } from '../../services/api';
import type { TenantDto } from '../../types/api';
import { formatDate, supportedTimeZones } from '../../utils/time';
import { useAuth, useMe } from '../auth/AuthProvider';

function WorkspaceForm({ tenant }: { tenant: TenantDto }) {
  const me = useMe();
  const { reloadMe } = useAuth();
  const queryClient = useQueryClient();
  const [name, setName] = useState(tenant.name);
  const [timezone, setTimezone] = useState(tenant.timezone);
  const isOwner = me.tenantRole === 'TenantOwner';

  const update = useMutation({
    mutationFn: () => tenantApi.update({ name: name.trim(), timezone }),
    onSuccess: async (data) => {
      queryClient.setQueryData(['tenant'], data);
      await reloadMe();
    },
  });

  function onSubmit(e: FormEvent) {
    e.preventDefault();
    update.mutate();
  }

  return (
    <section className="card">
      <h2>Workspace</h2>
      <ErrorAlert error={update.error} />
      {update.isSuccess && <div className="alert alert-success">Saved.</div>}
      <form onSubmit={onSubmit}>
        <div className="form-row">
          <Field label="Name" value={name} onChange={(e) => setName(e.target.value)} disabled={!isOwner} />
          <div className="field">
            <label htmlFor="org-tz">Timezone</label>
            <select id="org-tz" value={timezone} onChange={(e) => setTimezone(e.target.value)} disabled={!isOwner}>
              {supportedTimeZones().map((z) => (
                <option key={z} value={z}>
                  {z}
                </option>
              ))}
            </select>
            <span className="hint">All times are stored in UTC and displayed in this timezone.</span>
          </div>
        </div>
        <p className="muted">
          {tenant.tenantType} · {tenant.deploymentMode} deployment · created {formatDate(tenant.createdAt, me.timezone)}
        </p>
        {isOwner && (
          <button className="btn btn-primary" type="submit" disabled={update.isPending || !name}>
            Save
          </button>
        )}
      </form>
    </section>
  );
}

export function OrganizationSettings() {
  const me = useMe();
  const tenant = useQuery({ queryKey: ['tenant'], queryFn: tenantApi.get });
  const members = useQuery({ queryKey: ['members'], queryFn: tenantApi.members });

  if (tenant.isLoading) return <Loading />;
  return (
    <>
      <ErrorAlert error={tenant.error} />
      {tenant.data && <WorkspaceForm key={tenant.data.id} tenant={tenant.data} />}
      <section className="card">
        <h2>Members</h2>
        <ErrorAlert error={members.error} />
        <table className="table">
          <thead>
            <tr>
              <th>Name</th>
              <th>E-mail</th>
              <th>Role</th>
              <th>Joined</th>
            </tr>
          </thead>
          <tbody>
            {members.data?.map((m) => (
              <tr key={m.userId}>
                <td>{m.displayName}</td>
                <td>{m.email}</td>
                <td>{m.role}</td>
                <td>{formatDate(m.joinedAt, me.timezone)}</td>
              </tr>
            ))}
          </tbody>
        </table>
        <p className="muted" style={{ marginTop: '0.75rem' }}>
          Inviting team members is planned; the role model (owner, trader, strategy operator, read-only) is already
          enforced by the server.
        </p>
      </section>
    </>
  );
}
