import { describe, expect, it } from 'vitest';
import { MAIN_NAV } from '../app/navigation';
import { formatMoney } from './format';
import { formatDateTime, isValidTimeZone } from './time';

describe('time', () => {
  it('shows UTC instants in the configured timezone (NSE open 03:45Z = 09:15 IST)', () => {
    const text = formatDateTime('2026-12-14T03:45:00Z', 'Asia/Kolkata');
    expect(text).toContain('09:15');
    expect(text).toMatch(/IST|GMT\+5:30/);
  });

  it('respects other zones', () => {
    expect(formatDateTime('2026-12-14T03:45:00Z', 'UTC')).toContain('03:45');
  });

  it('handles missing values', () => {
    expect(formatDateTime(null, 'Asia/Kolkata')).toBe('—');
  });

  it('validates IANA zones', () => {
    expect(isValidTimeZone('Asia/Kolkata')).toBe(true);
    expect(isValidTimeZone('Mars/Base')).toBe(false);
  });
});

describe('navigation', () => {
  it('has the 17 spec items in order', () => {
    expect(MAIN_NAV.map((n) => n.label)).toEqual([
      'Overview',
      'Market Watch',
      'Charts',
      'Options Analytics',
      'Futures',
      'Heatmaps',
      'Market Breadth',
      'Screener',
      'Portfolio',
      'Strategy Lab',
      'Backtesting',
      'Orders',
      'Alerts',
      'Data Connections',
      'Broker Connections',
      'Reports',
      'Settings',
    ]);
  });
});

describe('money', () => {
  it('formats server decimals for display in INR', () => {
    expect(formatMoney(2499, 'INR')).toBe('₹2,499.00');
  });
});
