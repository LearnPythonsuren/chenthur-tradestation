import type { InstrumentDto, InstrumentType } from '../../types/api';
import { Dec } from '../../utils/decimal';
import type { AssetClass } from './market/types';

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

const KIND_OF: Record<InstrumentType, AssetClass> = {
  Index: 'IDX',
  Equity: 'EQ',
  Future: 'FUT',
  Option: 'OPT',
  Other: 'OTH',
};

/** Badge kind for a server instrument type. */
export function assetKind(type: InstrumentType): AssetClass {
  return KIND_OF[type] ?? 'OTH';
}

/** Decimals to show: at least 2, enough for the tick size and for every digit the provider sent. */
export function priceDp(
  instrument: Pick<InstrumentDto, 'tickSize'> | undefined,
  ...values: (Dec | null | undefined)[]
): number {
  const decimals = (text: string | null | undefined) => (text?.split('.')[1] ?? '').replace(/0+$/, '').length;
  return Math.min(8, Math.max(2, decimals(instrument?.tickSize), ...values.map((v) => decimals(v?.toString()))));
}
