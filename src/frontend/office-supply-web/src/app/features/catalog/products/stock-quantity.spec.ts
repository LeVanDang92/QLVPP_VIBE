import { describe, expect, it } from 'vitest';
import { canonicalStockQuantity, displayStockQuantity } from './stock-quantity';

describe('product stock threshold', () => {
  it.each([
    ['0', '0.000'],
    [' 01,025 ', '1.025'],
    ['999999999999999.999', '999999999999999.999'],
    ['3.1', '3.100'],
  ])('canonicalizes %s without floating point', (input, expected) => {
    expect(canonicalStockQuantity(input)).toBe(expected);
  });

  it.each(['', '-1', '1.0000', '1e3', '1.000,00', '1000000000000000', 'NaN', '1,'])(
    'rejects %s',
    (input) => expect(canonicalStockQuantity(input)).toBeNull(),
  );

  it('displays large values with a Vietnamese decimal separator', () => {
    expect(displayStockQuantity('999999999999999.999')).toBe('999999999999999,999');
  });
});
