import { describe, expect, it } from 'vitest';
import { Dec } from './decimal';

const d = Dec.parse;

describe('Dec', () => {
  it('parses and prints exactly', () => {
    expect(d('0.05').toString()).toBe('0.05');
    expect(d('-1234.5').toString()).toBe('-1234.5');
    expect(d('+7').toString()).toBe('7');
    expect(d('0.00000001').toString()).toBe('0.00000001');
    expect(Dec.tryParse('1.000000001')).toBeNull();
    expect(Dec.tryParse('1e3')).toBeNull();
    expect(Dec.tryParse('')).toBeNull();
    expect(() => d('abc')).toThrow(RangeError);
  });

  it('adds without binary floating-point error', () => {
    expect(d('0.1').plus(d('0.2')).toString()).toBe('0.3');
    expect(d('1000000.05').minus(d('0.15')).toString()).toBe('999999.9');
  });

  it('multiplies and divides with half-even rounding', () => {
    expect(d('405.90').times(d('20')).toString()).toBe('8118');
    expect(d('1').div(d('3')).toString()).toBe('0.33333333');
    expect(d('2').div(d('3')).toString()).toBe('0.66666667');
  });

  it('rounds half to even', () => {
    expect(d('2.345').round(2).toString()).toBe('2.34');
    expect(d('2.355').round(2).toString()).toBe('2.36');
    expect(d('-2.345').round(2).toString()).toBe('-2.34');
    expect(d('-2.355').round(2).toString()).toBe('-2.36');
    expect(d('1234.57').roundToStep(d('0.05')).toString()).toBe('1234.55');
    expect(d('1234.575').roundToStep(d('0.05')).toString()).toBe('1234.6');
  });

  it('formats with Indian digit grouping', () => {
    expect(d('1000000').format(2)).toBe('10,00,000.00');
    expect(d('-1234567.891').format(2)).toBe('-12,34,567.89');
    expect(d('0.5').format(0)).toBe('0');
    expect(d('1234.5').toFixed(2)).toBe('1234.50');
  });

  it('compares and checks steps', () => {
    expect(d('10').isMultipleOf(d('5'))).toBe(true);
    expect(d('1234.55').isMultipleOf(d('0.05'))).toBe(true);
    expect(d('1234.56').isMultipleOf(d('0.05'))).toBe(false);
    expect(d('-3').sign()).toBe(-1);
    expect(Dec.max(d('1'), d('2')).toString()).toBe('2');
    expect(Dec.sum([d('0.1'), d('0.2'), d('0.3')]).toString()).toBe('0.6');
    expect(() => d('1').div(Dec.ZERO)).toThrow(RangeError);
  });
});
