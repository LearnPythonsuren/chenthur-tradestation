/**
 * Display-only formatting of a decimal amount that the server computed. The UI never performs
 * arithmetic on prices, quantities, fees or P&L (spec rule 13); the server uses decimal types.
 */
export function formatMoney(amount: number, currency: string): string {
  return new Intl.NumberFormat('en-IN', { style: 'currency', currency, minimumFractionDigits: 2 }).format(amount);
}

export function humanizeKey(key: string): string {
  return key
    .split('.')
    .map((part) => part.replace(/([a-z])([A-Z])/g, '$1 $2'))
    .join(' · ')
    .replace(/^\w/, (c) => c.toUpperCase());
}
