import type { ProviderFieldDto } from '../../types/api';

export type FieldValues = Record<string, string>;

export const fieldId = (f: ProviderFieldDto) => `${f.kind}:${f.key}`;

/** Same checks as the server (which re-validates); values are trimmed before sending. */
export function validateFields(fields: readonly ProviderFieldDto[], values: FieldValues): Record<string, string> {
  const errors: Record<string, string> = {};
  for (const f of fields) {
    const value = (values[fieldId(f)] ?? '').trim();
    if (!value) {
      if (f.required) errors[fieldId(f)] = `${f.label} is required.`;
    } else if (value.length > f.maxLength) {
      errors[fieldId(f)] = `${f.label} must be at most ${f.maxLength} characters.`;
    } else if (f.minLength !== null && value.length < f.minLength) {
      errors[fieldId(f)] = `${f.label} must be at least ${f.minLength} characters.`;
    }
  }
  return errors;
}

export function splitFields(fields: readonly ProviderFieldDto[], values: FieldValues) {
  const settings: Record<string, string> = {};
  const secrets: Record<string, string> = {};
  for (const f of fields) {
    const value = (values[fieldId(f)] ?? '').trim();
    if (!value) continue;
    (f.kind === 'secret' ? secrets : settings)[f.key] = value;
  }
  return { settings, secrets };
}

/** A plain-text endpoint sends the API key and the data unencrypted. */
export function isUnencryptedEndpoint(value: string | undefined): boolean {
  return /^(ws|http):\/\//i.test((value ?? '').trim());
}
