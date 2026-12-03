import { describe, expect, it } from 'vitest';
import { formatVietnamDeadline, fromVietnamFields, toVietnamFields } from './cycle-deadline';

describe('Vietnam business deadlines', () => {
  it('converts local time and retains seven fractional digits', () => {
    const utc = '2026-11-30T10:00:00.1234567Z';
    expect(fromVietnamFields('2026-11-30', '17:00:00.1234567')).toBe(utc);
    expect(toVietnamFields(utc)).toEqual({ date: '2026-11-30', time: '17:00:00.1234567' });
    expect(formatVietnamDeadline('2026-11-30T10:00:00+00:00')).toBe('30/11/2026 17:00:00');
  });

  it('handles the UTC day boundary and rejects malformed local values', () => {
    expect(fromVietnamFields('2027-01-01', '00:00')).toBe('2026-12-31T17:00:00Z');
    expect(fromVietnamFields('2026-02-29', '12:30')).toBeNull();
    expect(fromVietnamFields('2026-11-30', '24:01')).toBeNull();
    expect(fromVietnamFields('2026-11-30', '12:00:00.12345678')).toBeNull();
  });
});
