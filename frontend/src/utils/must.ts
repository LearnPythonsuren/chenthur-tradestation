/** Returns the value, or throws when it is missing (for lookups that cannot fail by construction). */
export function must<T>(value: T | null | undefined, what = 'value'): T {
  if (value === null || value === undefined) throw new Error(`Expected ${what}.`);
  return value;
}
