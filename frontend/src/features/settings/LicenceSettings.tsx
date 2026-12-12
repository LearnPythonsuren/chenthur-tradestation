import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Empty, ErrorAlert, Loading, StatusBadge } from '../../components/ui';
import { licenceApi } from '../../services/api';
import { ApiError } from '../../services/http';
import { humanizeKey } from '../../utils/format';
import { formatDate, formatDateTime } from '../../utils/time';
import { useMe } from '../auth/AuthProvider';

export function LicenceSettings() {
  const me = useMe();
  const queryClient = useQueryClient();
  const licence = useQuery({ queryKey: ['licence', 'current'], queryFn: licenceApi.current, retry: false });
  const entitlements = useQuery({ queryKey: ['entitlements'], queryFn: licenceApi.features });
  const devices = useQuery({ queryKey: ['devices'], queryFn: licenceApi.devices, retry: false });
  const canManage = me.tenantRole === 'TenantOwner' || me.tenantRole === 'IndividualClient';
  const deactivate = useMutation({
    mutationFn: licenceApi.deactivateDevice,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['devices'] }),
  });
  const noLicence = licence.error instanceof ApiError && licence.error.status === 404;

  return (
    <>
      <div className="grid">
        <section className="card">
          <h2>Current licence</h2>
          {licence.isLoading && <Loading />}
          {noLicence && <Empty>No licence is assigned to this workspace.</Empty>}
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
                {licence.data.statusReason && <span className="muted"> {licence.data.statusReason}</span>}
              </dd>
              <dt>Starts</dt>
              <dd>{formatDate(licence.data.startsAt, me.timezone)}</dd>
              <dt>Expires</dt>
              <dd>{licence.data.expiresAt ? formatDate(licence.data.expiresAt, me.timezone) : 'No expiry'}</dd>
              <dt>Grace until</dt>
              <dd>{licence.data.graceUntil ? formatDate(licence.data.graceUntil, me.timezone) : '—'}</dd>
              <dt>Licence key</dt>
              <dd className="mono">…{licence.data.keyHint}</dd>
            </dl>
          )}
        </section>
        <section className="card">
          <h2>Plan features</h2>
          {entitlements.data && (
            <>
              <ul style={{ margin: 0, paddingLeft: '1.1rem', columns: 2 }}>
                {Object.entries(entitlements.data.features)
                  .filter(([, on]) => on)
                  .map(([key]) => (
                    <li key={key}>{humanizeKey(key)}</li>
                  ))}
              </ul>
              <p className="muted" style={{ marginTop: '0.75rem' }}>
                {entitlements.data.notice}
              </p>
            </>
          )}
        </section>
      </div>

      <section className="card">
        <div className="card-header">
          <h2>Activated devices</h2>
          {licence.data && (
            <span className="muted">
              {licence.data.activeDevices} of {licence.data.maxDevices} in use
            </span>
          )}
        </div>
        <p className="muted">
          Devices are activated by the Windows desktop app. Deactivate one here to free a slot, for example after
          replacing a computer.
        </p>
        <ErrorAlert error={deactivate.error} />
        {devices.isLoading ? (
          <Loading />
        ) : devices.data && devices.data.length > 0 ? (
          <table className="table">
            <thead>
              <tr>
                <th>Device</th>
                <th>Activated</th>
                <th>Last seen</th>
                <th>Status</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {devices.data.map((d) => (
                <tr key={d.id}>
                  <td>{d.deviceName}</td>
                  <td>{formatDateTime(d.activatedAt, me.timezone)}</td>
                  <td>{formatDateTime(d.lastSeenAt, me.timezone)}</td>
                  <td>{d.deactivatedAt ? 'Deactivated' : 'Active'}</td>
                  <td className="num">
                    {!d.deactivatedAt && canManage && (
                      <button
                        type="button"
                        className="btn btn-sm btn-danger"
                        disabled={deactivate.isPending}
                        onClick={() => deactivate.mutate(d.id)}
                      >
                        Deactivate
                      </button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        ) : (
          <Empty>No devices activated yet.</Empty>
        )}
      </section>
    </>
  );
}
