/**
 * Fixed-point decimal with 8 fractional digits, backed by BigInt.
 *
 * Spec §0 rule 13: prices, quantities, fees, P&L and risk figures never use binary floating point.
 * `toNumber()` exists only to place marks on a chart; never calculate with its result.
 */
const SCALE = 8;
const ONE = 10n ** BigInt(SCALE);
const PATTERN = /^([+-])?(\d+)(?:\.(\d+))?$/;

/** Integer division rounded half to even (banker's rounding). */
function divRound(numerator: bigint, denominator: bigint): bigint {
  if (denominator === 0n) throw new RangeError('Division by zero.');
  if (denominator < 0n) {
    numerator = -numerator;
    denominator = -denominator;
  }
  const quotient = numerator / denominator;
  const remainder = numerator % denominator;
  if (remainder === 0n) return quotient;
  const twice = 2n * (remainder < 0n ? -remainder : remainder);
  const away = numerator < 0n ? -1n : 1n;
  if (twice > denominator) return quotient + away;
  if (twice < denominator) return quotient;
  return quotient % 2n === 0n ? quotient : quotient + away;
}

export class Dec {
  /** The value times 10^8. */
  readonly units: bigint;

  private constructor(units: bigint) {
    this.units = units;
  }

  static readonly ZERO = new Dec(0n);
  static readonly ONE = new Dec(ONE);
  static readonly SCALE = SCALE;

  /** Parses "123", "-0.05" or "1234.5678". Throws on anything else, including more than 8 decimals. */
  static parse(text: string): Dec {
    const parsed = Dec.tryParse(text);
    if (!parsed) throw new RangeError(`Not a decimal number: "${text}"`);
    return parsed;
  }

  static tryParse(text: string): Dec | null {
    const match = PATTERN.exec(text.trim());
    if (!match) return null;
    const [, sign, whole = '0', fraction = ''] = match;
    if (fraction.length > SCALE) return null;
    const units = BigInt(whole) * ONE + BigInt(fraction.padEnd(SCALE, '0') || '0');
    return new Dec(sign === '-' ? -units : units);
  }

  static fromInt(value: number | bigint): Dec {
    if (typeof value === 'number' && !Number.isSafeInteger(value)) {
      throw new RangeError(`Not a safe integer: ${value}`);
    }
    return new Dec(BigInt(value) * ONE);
  }

  static fromUnits(units: bigint): Dec {
    return new Dec(units);
  }

  static max(a: Dec, b: Dec): Dec {
    return a.units >= b.units ? a : b;
  }

  static min(a: Dec, b: Dec): Dec {
    return a.units <= b.units ? a : b;
  }

  static sum(values: Iterable<Dec>): Dec {
    let total = 0n;
    for (const v of values) total += v.units;
    return new Dec(total);
  }

  plus(other: Dec): Dec {
    return new Dec(this.units + other.units);
  }

  minus(other: Dec): Dec {
    return new Dec(this.units - other.units);
  }

  /** Product rounded half-even to 8 decimals. */
  times(other: Dec): Dec {
    return new Dec(divRound(this.units * other.units, ONE));
  }

  /** Exact product with an integer. */
  timesInt(value: number | bigint): Dec {
    if (typeof value === 'number' && !Number.isSafeInteger(value)) {
      throw new RangeError(`Not a safe integer: ${value}`);
    }
    return new Dec(this.units * BigInt(value));
  }

  /** Quotient rounded half-even to 8 decimals. Throws on division by zero. */
  div(other: Dec): Dec {
    return new Dec(divRound(this.units * ONE, other.units));
  }

  neg(): Dec {
    return new Dec(-this.units);
  }

  abs(): Dec {
    return this.units < 0n ? new Dec(-this.units) : this;
  }

  sign(): -1 | 0 | 1 {
    return this.units > 0n ? 1 : this.units < 0n ? -1 : 0;
  }

  isZero(): boolean {
    return this.units === 0n;
  }

  cmp(other: Dec): -1 | 0 | 1 {
    return this.units > other.units ? 1 : this.units < other.units ? -1 : 0;
  }

  eq(other: Dec): boolean {
    return this.units === other.units;
  }

  lt(other: Dec): boolean {
    return this.units < other.units;
  }

  lte(other: Dec): boolean {
    return this.units <= other.units;
  }

  gt(other: Dec): boolean {
    return this.units > other.units;
  }

  gte(other: Dec): boolean {
    return this.units >= other.units;
  }

  /** True when this is a whole multiple of `step` (for tick and lot size checks). */
  isMultipleOf(step: Dec): boolean {
    if (step.units === 0n) return false;
    return this.units % step.units === 0n;
  }

  /** Rounds half-even to `dp` decimals (0–8). */
  round(dp: number): Dec {
    const factor = 10n ** BigInt(SCALE - Math.max(0, Math.min(SCALE, dp)));
    return new Dec(divRound(this.units, factor) * factor);
  }

  /** Rounds to the nearest multiple of `step` (half-even). */
  roundToStep(step: Dec): Dec {
    return new Dec(divRound(this.units, step.units) * step.units);
  }

  /** Plain string with exactly `dp` decimals, e.g. "-1234.50". */
  toFixed(dp: number): string {
    const rounded = this.round(dp).units;
    const negative = rounded < 0n;
    const abs = negative ? -rounded : rounded;
    const whole = abs / ONE;
    const fraction = (abs % ONE).toString().padStart(SCALE, '0').slice(0, dp);
    return `${negative ? '-' : ''}${whole}${dp > 0 ? `.${fraction}` : ''}`;
  }

  /** Grouped for display, e.g. "12,34,567.50" in en-IN. */
  format(dp: number, locale = 'en-IN'): string {
    const rounded = this.round(dp).units;
    const negative = rounded < 0n;
    const abs = negative ? -rounded : rounded;
    const whole = new Intl.NumberFormat(locale, { useGrouping: true }).format(abs / ONE);
    const fraction = (abs % ONE).toString().padStart(SCALE, '0').slice(0, dp);
    return `${negative ? '-' : ''}${whole}${dp > 0 ? `.${fraction}` : ''}`;
  }

  /** Shortest exact representation, e.g. "0.05". */
  toString(): string {
    const negative = this.units < 0n;
    const abs = negative ? -this.units : this.units;
    const fraction = (abs % ONE).toString().padStart(SCALE, '0').replace(/0+$/, '');
    return `${negative ? '-' : ''}${abs / ONE}${fraction ? `.${fraction}` : ''}`;
  }

  /** For chart geometry only. Never use the result in a price, quantity or money calculation. */
  toNumber(): number {
    return Number(this.units) / Number(ONE);
  }
}
