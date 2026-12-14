import { useId } from 'react';
import { Field } from '../../components/ui';
import type { ConnectionStatus, ProviderFieldDto } from '../../types/api';
import { fieldId, isUnencryptedEndpoint, type FieldValues } from './fields';
import { STATUS_TONES, statusLabel } from './model';

export function ConnectionStatusBadge({ status }: { status: ConnectionStatus }) {
  return <span className={`badge ${STATUS_TONES[status] ?? ''}`}>{statusLabel(status)}</span>;
}

export function UnverifiedBadge() {
  return (
    <span
      className="badge badge-warning"
      title="Built from the vendor's public documentation and not yet tested against their live service."
    >
      Unverified
    </span>
  );
}

export function SyntheticBadge() {
  return (
    <span className="badge badge-demo" title="A simulator. It never delivers real market data.">
      SYNTHETIC
    </span>
  );
}

/**
 * The provider's declared fields. Secrets use password inputs that are never prefilled: stored values
 * cannot be read back, only replaced.
 */
export function CredentialFields({
  fields,
  values,
  errors,
  onChange,
  disabled,
}: {
  fields: readonly ProviderFieldDto[];
  values: FieldValues;
  errors: Record<string, string>;
  onChange: (id: string, value: string) => void;
  disabled?: boolean;
}) {
  const prefix = useId();
  return (
    <>
      {fields.map((f) => {
        const id = fieldId(f);
        const secret = f.kind === 'secret';
        return (
          <Field
            key={id}
            id={`${prefix}-${f.kind}-${f.key}`}
            label={`${f.label}${f.required ? '' : ' (optional)'}`}
            type={secret ? 'password' : 'text'}
            autoComplete={secret ? 'new-password' : 'off'}
            spellCheck={false}
            autoCapitalize="off"
            maxLength={f.maxLength}
            value={values[id] ?? ''}
            onChange={(e) => onChange(id, e.target.value)}
            hint={[
              secret ? 'Write-only: encrypted when saved and never shown again.' : null,
              f.help,
              !secret && isUnencryptedEndpoint(values[id]) ? 'Warning: this address is not encrypted.' : null,
            ]
              .filter(Boolean)
              .join(' ')}
            error={errors[id]}
            disabled={disabled}
          />
        );
      })}
    </>
  );
}
