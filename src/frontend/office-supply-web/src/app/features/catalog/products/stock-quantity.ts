export function canonicalStockQuantity(input: string): string | null {
  const trimmed = input.trim();
  if (trimmed.length > 64 || !/^[0-9]+(?:[.,][0-9]{1,3})?$/.test(trimmed)) {
    return null;
  }
  const [integer, fraction = ''] = trimmed.split(/[.,]/);
  const digits = integer.replace(/^0+(?=[0-9])/, '');
  return digits.length > 15 ? null : `${digits}.${fraction.padEnd(3, '0')}`;
}

export function displayStockQuantity(quantity: string): string {
  return quantity.replace('.', ',');
}
