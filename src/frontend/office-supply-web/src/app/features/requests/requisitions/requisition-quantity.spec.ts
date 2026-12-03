import { describe, expect, it } from 'vitest';
import { canonicalRequisitionQuantity } from './requisition-quantity';

describe('requisition quantity', () => {
  it('uses an exact decimal string for Vietnamese input and database bounds', () => {
    expect(canonicalRequisitionQuantity('2,500')).toBe('2.500');
    expect(canonicalRequisitionQuantity('999999999999999,999')).toBe('999999999999999.999');
    for (const input of ['0,000', '-1', '0,0001', '1.234,5', '1000000000000000']) {
      expect(canonicalRequisitionQuantity(input)).toBeNull();
    }
  });
});
