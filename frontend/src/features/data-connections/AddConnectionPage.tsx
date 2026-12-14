import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { ErrorAlert, Field, Loading, PageHeader } from '../../components/ui';
import { connectionApi } from '../../services/api';
import type { ProviderDto, ProviderEnvironment } from '../../types/api';
import { useMe } from '../auth/AuthProvider';
import { DataSeparationNotice } from './DataConnectionsPage';
import { canManageDataConnections, CONNECTIONS_KEY, useProviders } from './model';
import { splitFields, validateFields, type FieldValues } from './fields';
import { CredentialFields, SyntheticBadge, UnverifiedBadge } from './parts';

export function AddConnectionPage() {
  const me = useMe();
  const providers = useProviders();
  const [params] = useSearchParams();
  const available = providers.data?.filter((p) => p.enabled) ?? [];
  const unavailable = providers.data?.filter((p) => !p.enabled) ?? [];
  const requested = params.get('provider')?.toUpperCase();
  const initial = available.find((p) => p.code === requested) ?? (available.length === 1 ? available[0] : undefined);

  if (!canManageDataConnections(me.tenantRole)) {
    return (
      <>
        <PageHeader title="Add data connection" />
        <div className="alert alert-warning">Your role ({me.tenantRole}) cannot add data connections.</div>
        <Link to="/data-connections">Back to Data Connections</Link>
      </>
    );
  }

  return (
    <>
      <PageHeader
        title="Add data connection"
        description="Use credentials from your own account with the provider. They are encrypted before they are stored."
      />
      <DataSeparationNotice />
      {providers.isLoading && <Loading />}
      <ErrorAlert error={providers.error} />
      {providers.data && (
        // Keyed so that choosing another provider starts with a clean form (no secrets carried over).
        <AddConnectionForm
          key={initial?.code ?? 'none'}
          available={available}
          unavailable={unavailable}
          initial={initial}
        />
      )}
    </>
  );
}

function AddConnectionForm({
  available,
  unavailable,
  initial,
}: {
  available: ProviderDto[];
  unavailable: ProviderDto[];
  initial: ProviderDto | undefined;
}) {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [provider, setProvider] = useState<ProviderDto | undefined>(initial);
  const [environment, setEnvironment] = useState<ProviderEnvironment | ''>(initial?.environments[0] ?? '');
  const [displayName, setDisplayName] = useState(initial?.displayName ?? '');
  const [values, setValues] = useState<FieldValues>({});
  const [errors, setErrors] = useState<Record<string, string>>({});

  const create = useMutation({
    mutationFn: connectionApi.create,
    // Do not keep the submitted secrets in the mutation cache after this screen closes.
    gcTime: 0,
    onSuccess: async (created) => {
      setValues({});
      await queryClient.invalidateQueries({ queryKey: CONNECTIONS_KEY });
      navigate(`/data-connections/${created.id}`, { replace: true, state: { created: true } });
    },
  });

  const choose = (p: ProviderDto) => {
    setProvider(p);
    setEnvironment(p.environments[0] ?? '');
    setDisplayName((name) => (name.trim() === '' || name === provider?.displayName ? p.displayName : name));
    setValues({});
    setErrors({});
  };

  const submit = (e: FormEvent) => {
    e.preventDefault();
    if (!provider || !environment) return;
    const found = validateFields(provider.fields, values);
    if (!displayName.trim()) found.displayName = 'Name is required.';
    setErrors(found);
    if (Object.keys(found).length > 0) return;
    const { settings, secrets } = splitFields(provider.fields, values);
    create.mutate({ providerCode: provider.code, displayName: displayName.trim(), environment, settings, secrets });
  };

  return (
    <form className="card" onSubmit={submit} noValidate aria-label="New data connection">
      <fieldset className="provider-choice">
        <legend>Provider</legend>
        {available.map((p) => (
          <label key={p.code} className="choice">
            <input
              type="radio"
              name="provider"
              value={p.code}
              checked={provider?.code === p.code}
              onChange={() => choose(p)}
            />
            <span>
              <strong>{p.displayName}</strong> {p.synthetic && <SyntheticBadge />}
              {p.availability === 'Unverified' && <UnverifiedBadge />}
              <span className="muted"> {p.description}</span>
            </span>
          </label>
        ))}
        {unavailable.map((p) => (
          <label key={p.code} className="choice choice-disabled">
            <input type="radio" name="provider" value={p.code} disabled />
            <span>
              <strong>{p.displayName}</strong> <span className="badge badge-warning">Not available yet</span>
              <span className="muted"> {p.availabilityNote}</span>
            </span>
          </label>
        ))}
        {available.length === 0 && <p className="muted">No provider is available in this installation yet.</p>}
      </fieldset>

      {provider && (
        <>
          {provider.synthetic && (
            <div className="alert alert-warning">
              {provider.displayName} is a simulator for trying the connection flow. It never delivers real market data.
            </div>
          )}
          {provider.availability === 'Unverified' && provider.availabilityNote && (
            <div className="alert alert-warning" role="note">
              {provider.availabilityNote}
            </div>
          )}
          <div className="form-row">
            <Field
              label="Name"
              value={displayName}
              maxLength={100}
              onChange={(e) => setDisplayName(e.target.value)}
              hint="Shown in your workspace, for example “NSE feed”."
              error={errors.displayName}
            />
            <div className="field">
              <label htmlFor="dc-environment">Environment</label>
              <select
                id="dc-environment"
                value={environment}
                onChange={(e) => setEnvironment(e.target.value as ProviderEnvironment)}
                disabled={provider.environments.length < 2}
              >
                {provider.environments.map((env) => (
                  <option key={env} value={env}>
                    {env}
                  </option>
                ))}
              </select>
              {provider.environments.length < 2 && (
                <span className="hint">This provider offers {provider.environments[0] ?? 'no'} access only.</span>
              )}
            </div>
          </div>
          <CredentialFields
            fields={provider.fields}
            values={values}
            errors={errors}
            onChange={(id, value) => setValues((v) => ({ ...v, [id]: value }))}
            disabled={create.isPending}
          />
          <ErrorAlert error={create.error} />
          <div className="actions">
            <button type="submit" className="btn btn-primary" disabled={create.isPending}>
              {create.isPending ? 'Saving…' : 'Save connection'}
            </button>
            <Link to="/data-connections" className="btn">
              Cancel
            </Link>
          </div>
          <p className="muted" style={{ marginTop: '0.75rem' }}>
            Saving does not contact the provider. Test the connection next to check the credentials.
          </p>
        </>
      )}
    </form>
  );
}
