import { canonicalStockQuantity } from '../../catalog/products/stock-quantity';

export function canonicalRequisitionQuantity(input: string): string | null {
  const result = canonicalStockQuantity(input);
  return result === '0.000' ? null : result;
}
