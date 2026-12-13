export const INDIA_TIMEZONE = 'Asia/Kolkata';

/** Formats a UTC instant from the API in the user's configured IANA timezone (never the browser's by accident). */
export function formatDateTime(iso: string | null | undefined, timeZone: string, withSeconds = false): string {
  if (!iso) return '—';
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return '—';
  return new Intl.DateTimeFormat('en-IN', {
    timeZone,
    year: 'numeric',
    month: 'short',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
    second: withSeconds ? '2-digit' : undefined,
    hour12: false,
    timeZoneName: 'short',
  }).format(date);
}

export function formatDate(iso: string | null | undefined, timeZone: string): string {
  if (!iso) return '—';
  return new Intl.DateTimeFormat('en-IN', { timeZone, year: 'numeric', month: 'short', day: '2-digit' }).format(
    new Date(iso),
  );
}

export function isValidTimeZone(zone: string): boolean {
  try {
    new Intl.DateTimeFormat('en', { timeZone: zone });
    return true;
  } catch {
    return false;
  }
}

export function supportedTimeZones(): string[] {
  const intl = Intl as unknown as { supportedValuesOf?: (key: string) => string[] };
  const zones = intl.supportedValuesOf?.('timeZone') ?? [INDIA_TIMEZONE, 'UTC'];
  return zones.includes(INDIA_TIMEZONE) ? zones : [INDIA_TIMEZONE, ...zones];
}
