import { useId, type InputHTMLAttributes, type ReactNode } from 'react';
import { ApiError } from '../services/http';
import { errorMessage } from '../utils/errors';

export function Logo({ size = 24 }: { size?: number }) {
  return (
    <svg width={size} height={size} viewBox="0 0 32 32" aria-hidden="true">
      <rect width="32" height="32" rx="7" fill="var(--accent)" />
      <path
        d="M7 21l6-7 5 4 7-9"
        fill="none"
        stroke="var(--accent-contrast)"
        strokeWidth="3"
        strokeLinecap="round"
        strokeLinejoin="round"
      />
    </svg>
  );
}

export function ErrorAlert({ error }: { error: unknown }) {
  if (!error) return null;
  const correlationId = error instanceof ApiError ? error.correlationId : undefined;
  const details = error instanceof ApiError ? error.details : undefined;
  return (
    <div className="alert alert-error" role="alert">
      <div>{errorMessage(error)}</div>
      {details && (
        <ul style={{ margin: '0.35rem 0 0', paddingLeft: '1.1rem' }}>
          {Object.entries(details).flatMap(([field, messages]) =>
            messages.map((m) => <li key={`${field}:${m}`}>{m}</li>),
          )}
        </ul>
      )}
      {correlationId && (
        <div className="muted" style={{ fontSize: '0.75rem', marginTop: '0.25rem' }}>
          Reference: <span className="mono">{correlationId}</span>
        </div>
      )}
    </div>
  );
}

type FieldProps = InputHTMLAttributes<HTMLInputElement> & { label: string; hint?: ReactNode; error?: string };

export function Field({ label, hint, error, id, ...input }: FieldProps) {
  const generated = useId();
  const inputId = id ?? generated;
  const hintId = hint ? `${inputId}-hint` : undefined;
  const errorId = error ? `${inputId}-error` : undefined;
  return (
    <div className="field">
      <label htmlFor={inputId}>{label}</label>
      <input
        id={inputId}
        aria-invalid={error ? true : undefined}
        aria-describedby={[hintId, errorId].filter(Boolean).join(' ') || undefined}
        {...input}
      />
      {hint && (
        <span id={hintId} className="hint">
          {hint}
        </span>
      )}
      {error && (
        <span id={errorId} className="error">
          {error}
        </span>
      )}
    </div>
  );
}

export function Loading({ label = 'Loading…' }: { label?: string }) {
  return (
    <div className="empty" role="status" aria-live="polite">
      {label}
    </div>
  );
}

export function Empty({ children }: { children: ReactNode }) {
  return <div className="empty">{children}</div>;
}

const statusTone: Record<string, string> = {
  Active: 'badge-success',
  Grace: 'badge-warning',
  Pending: 'badge-warning',
  Suspended: 'badge-danger',
  Expired: 'badge-danger',
  Revoked: 'badge-danger',
  None: 'badge-danger',
};

export function StatusBadge({ status }: { status: string }) {
  return <span className={`badge ${statusTone[status] ?? ''}`}>{status}</span>;
}

export function PageHeader({
  title,
  description,
  actions,
}: {
  title: string;
  description?: ReactNode;
  actions?: ReactNode;
}) {
  return (
    <div className="page-header">
      <div>
        <h1>{title}</h1>
        {description && <p className="muted">{description}</p>}
      </div>
      {actions && <div className="actions">{actions}</div>}
    </div>
  );
}
