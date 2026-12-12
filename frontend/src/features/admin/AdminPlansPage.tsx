import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { FeatureKeys } from '../../app/features';
import { ErrorAlert, Field, Loading, PageHeader } from '../../components/ui';
import { adminApi } from '../../services/api';
import type { PlanDto, UpsertPlanRequest } from '../../types/api';
import { formatMoney, humanizeKey } from '../../utils/format';

const LIMIT_KEYS = [
  'devices.max',
  'watchlists.max',
  'watchlistItems.max',
  'providerConnections.max',
  'brokerConnections.max',
  'alerts.max',
  'strategies.max',
  'chartLayouts.max',
];

const blankPlan: UpsertPlanRequest = {
  code: '',
  name: '',
  billingPeriod: 'Monthly',
  price: 0,
  currency: 'INR',
  taxRatePercent: 18,
  priceIncludesTax: false,
  features: {},
  limits: { 'devices.max': 1 },
  active: true,
};

/**
 * At most 15 significant digits with 2 decimals, so the JSON number round-trips exactly into the
 * server's decimal. The UI never does arithmetic with it.
 */
const DECIMAL = /^\d{1,13}(\.\d{1,2})?$/;

function PlanEditor({ plan, onDone }: { plan: PlanDto | null; onDone: () => void }) {
  const queryClient = useQueryClient();
  const [draft, setDraft] = useState<UpsertPlanRequest>(plan ? { ...plan } : blankPlan);
  const [priceText, setPriceText] = useState(plan ? String(plan.price) : '');
  const [taxText, setTaxText] = useState(String(plan?.taxRatePercent ?? 18));
  const save = useMutation({
    mutationFn: () => {
      const body = { ...draft, price: Number(priceText), taxRatePercent: Number(taxText) };
      return plan ? adminApi.updatePlan(plan.id, body) : adminApi.createPlan(body);
    },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['admin', 'plans'] });
      onDone();
    },
  });
  const priceValid = DECIMAL.test(priceText) && DECIMAL.test(taxText);

  return (
    <form
      className="card"
      onSubmit={(e: FormEvent) => {
        e.preventDefault();
        save.mutate();
      }}
    >
      <h2>{plan ? `Edit ${plan.code}` : 'New plan'}</h2>
      <ErrorAlert error={save.error} />
      <div className="form-row">
        <Field
          label="Code"
          value={draft.code}
          disabled={!!plan}
          onChange={(e) => setDraft({ ...draft, code: e.target.value.toUpperCase() })}
          hint={plan ? 'Codes cannot change: licences refer to them.' : 'Uppercase letters, digits, - or _.'}
        />
        <Field label="Name" value={draft.name} onChange={(e) => setDraft({ ...draft, name: e.target.value })} />
        <div className="field">
          <label htmlFor="billing">Billing period</label>
          <select
            id="billing"
            value={draft.billingPeriod}
            onChange={(e) => setDraft({ ...draft, billingPeriod: e.target.value })}
          >
            {['Monthly', 'Quarterly', 'Yearly', 'Lifetime'].map((b) => (
              <option key={b}>{b}</option>
            ))}
          </select>
        </div>
      </div>
      <div className="form-row">
        <Field
          label="Price"
          inputMode="decimal"
          value={priceText}
          onChange={(e) => setPriceText(e.target.value)}
          error={priceText && !DECIMAL.test(priceText) ? 'Up to 2 decimal places.' : undefined}
        />
        <Field
          label="Currency"
          value={draft.currency}
          maxLength={3}
          onChange={(e) => setDraft({ ...draft, currency: e.target.value.toUpperCase() })}
        />
        <Field label="Tax rate %" inputMode="decimal" value={taxText} onChange={(e) => setTaxText(e.target.value)} />
      </div>
      <label style={{ display: 'flex', gap: '0.5rem', marginBottom: '0.75rem' }}>
        <input
          type="checkbox"
          checked={draft.priceIncludesTax}
          onChange={(e) => setDraft({ ...draft, priceIncludesTax: e.target.checked })}
        />
        Price includes tax
      </label>
      <h3>Features</h3>
      <div style={{ columns: 3, marginBottom: '0.75rem' }}>
        {Object.values(FeatureKeys).map((key) => (
          <label key={key} style={{ display: 'flex', gap: '0.4rem' }}>
            <input
              type="checkbox"
              checked={!!draft.features[key]}
              onChange={(e) => setDraft({ ...draft, features: { ...draft.features, [key]: e.target.checked } })}
            />
            {humanizeKey(key)}
          </label>
        ))}
      </div>
      <h3>Limits</h3>
      <div className="form-row">
        {LIMIT_KEYS.map((key) => (
          <Field
            key={key}
            label={humanizeKey(key)}
            type="number"
            min={0}
            value={draft.limits[key] ?? 0}
            onChange={(e) =>
              setDraft({
                ...draft,
                limits: { ...draft.limits, [key]: Math.max(0, Math.trunc(Number(e.target.value))) },
              })
            }
          />
        ))}
      </div>
      <label style={{ display: 'flex', gap: '0.5rem', marginBottom: '0.75rem' }}>
        <input
          type="checkbox"
          checked={draft.active}
          onChange={(e) => setDraft({ ...draft, active: e.target.checked })}
        />
        Active (available for new licences)
      </label>
      <div className="actions">
        <button
          className="btn btn-primary"
          type="submit"
          disabled={save.isPending || !priceValid || !draft.code || !draft.name}
        >
          Save plan
        </button>
        <button className="btn" type="button" onClick={onDone}>
          Cancel
        </button>
      </div>
    </form>
  );
}

export function AdminPlansPage() {
  const plans = useQuery({ queryKey: ['admin', 'plans'], queryFn: adminApi.plans });
  const [editing, setEditing] = useState<PlanDto | 'new' | null>(null);
  return (
    <>
      <PageHeader
        title="Plans"
        description="Prices, features and limits are configuration, not code. Changes apply to licences immediately."
        actions={
          !editing && (
            <button className="btn btn-primary" type="button" onClick={() => setEditing('new')}>
              New plan
            </button>
          )
        }
      />
      {editing && <PlanEditor plan={editing === 'new' ? null : editing} onDone={() => setEditing(null)} />}
      <section className="card">
        {plans.isLoading && <Loading />}
        <ErrorAlert error={plans.error} />
        <table className="table">
          <thead>
            <tr>
              <th>Code</th>
              <th>Name</th>
              <th className="num">Price</th>
              <th>Period</th>
              <th>Features</th>
              <th>Devices</th>
              <th>Status</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {plans.data?.map((p) => (
              <tr key={p.id}>
                <td className="mono">{p.code}</td>
                <td>{p.name}</td>
                <td className="num">
                  {formatMoney(p.price, p.currency)}
                  <div className="muted">
                    {p.priceIncludesTax ? 'incl.' : '+'} {p.taxRatePercent}% tax
                  </div>
                </td>
                <td>{p.billingPeriod}</td>
                <td>{Object.values(p.features).filter(Boolean).length}</td>
                <td>{p.limits['devices.max'] ?? 0}</td>
                <td>{p.active ? 'Active' : 'Inactive'}</td>
                <td className="num">
                  <button className="btn btn-sm" type="button" onClick={() => setEditing(p)}>
                    Edit
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
    </>
  );
}
