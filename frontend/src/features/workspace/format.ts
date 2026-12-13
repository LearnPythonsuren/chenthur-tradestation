import { Dec } from '../../utils/decimal';

const MINUS = '−';

export const DASH = '—';

export function fmtPrice(value: Dec | null | undefined, dp = 2): string {
  if (!value) return DASH;
  return value.format(dp).replace('-', MINUS);
}

export function fmtQty(value: Dec | null | undefined): string {
  if (!value) return DASH;
  return value.format(value.isMultipleOf(Dec.ONE) ? 0 : 2).replace('-', MINUS);
}

/** "₹10,00,000.00"; signed adds "+" or "−". */
export function fmtMoney(value: Dec | null | undefined, signed = false): string {
  if (!value) return DASH;
  const abs = `₹${value.abs().format(2)}`;
  if (value.sign() < 0) return `${MINUS}${abs}`;
  return signed && value.sign() > 0 ? `+${abs}` : abs;
}

export function fmtSigned(value: Dec, dp = 2): string {
  const abs = value.abs().format(dp);
  return value.sign() < 0 ? `${MINUS}${abs}` : value.sign() > 0 ? `+${abs}` : abs;
}

/** Direction class for colour; text always carries the sign and an arrow too. */
export function tone(value: Dec | null | undefined): 'up' | 'down' | 'flat' {
  if (!value) return 'flat';
  return value.sign() > 0 ? 'up' : value.sign() < 0 ? 'down' : 'flat';
}

export function arrow(value: Dec): string {
  return value.sign() > 0 ? '▲' : value.sign() < 0 ? '▼' : '◆';
}

export function fmtTime(ms: number, timeZone: string, seconds = true): string {
  return new Intl.DateTimeFormat('en-IN', {
    timeZone,
    hour: '2-digit',
    minute: '2-digit',
    ...(seconds ? { second: '2-digit' } : {}),
    hour12: false,
  }).format(new Date(ms));
}
