import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { beforeEach, describe, expect, it } from 'vitest';
import { CurrentUser } from '../../../core/auth/auth-session';
import { canReadQuotes, canUsePrices, canWriteQuotes } from './purchasing-access';
import { PriceInput, PurchasingApi, QuoteInput } from './purchasing-api';
import { displayDecimal, exactDecimal, PostIntent } from './purchasing-values';
import { priceState } from './supplier-price-page';

const price: PriceInput = {
  supplierId: 'supplier',
  productId: 'product',
  currency: 'VND',
  unitPrice: '999999999999999.9999',
  effectiveFrom: '2042-01-01',
  quotationItemId: null,
  reason: 'Contract test',
};

describe('Quotation and price history', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
  });

  it('validates and formats decimals at the storage limit without numerical conversion', () => {
    expect(exactDecimal('999999999999999,9999', 4)).toBe(price.unitPrice);
    expect(exactDecimal('1000000000000000', 4)).toBeNull();
    expect(exactDecimal('1.0001', 3)).toBeNull();
    expect(exactDecimal('0.0000', 4)).toBeNull();
    expect(exactDecimal('1e4', 4)).toBeNull();
    expect(displayDecimal(price.unitPrice)).toBe('999.999.999.999.999,9999');
  });

  it('classifies half-open intervals independently of creation time', () => {
    const row = { effectiveFrom: '2042-01-01', effectiveTo: '2042-02-01' };
    expect(priceState(row, '2042-01-01')).toBe('effective');
    expect(priceState(row, '2042-02-01')).toBe('history');
    expect(priceState({ ...row, effectiveTo: null }, '2041-12-31')).toBe('future');
  });

  it('reserves one key per intent and keeps the frozen payload for retry', () => {
    const intent = new PostIntent<PriceInput>();
    const one = intent.prepare(price);
    expect(intent.prepare({ ...price })).toBe(one);
    expect(intent.prepare({ ...price, reason: 'Changed' }).key).not.toBe(one.key);
  });

  it('requires explicit All grants independently for each workflow', () => {
    const user: CurrentUser = {
      userId: 'user',
      displayName: 'User',
      departmentId: null,
      roles: ['SystemAdmin'],
      mustChangePassword: false,
      permissions: [],
    };
    const withPermissions = (...permissions: { permission: string; scope: string }[]) => ({
      ...user,
      permissions,
    });
    const reads = withPermissions({ permission: 'prices.view', scope: 'All' });
    const managed = withPermissions({ permission: 'prices.manage', scope: 'All' });
    const quote = withPermissions(
      { permission: 'quotations.manage', scope: 'All' },
      { permission: 'prices.view', scope: 'Department' },
    );
    expect(canUsePrices(user)).toBe(false);
    expect(canUsePrices(reads)).toBe(true);
    expect(canUsePrices(managed)).toBe(true);
    expect(canReadQuotes(reads)).toBe(false);
    expect(canReadQuotes(quote)).toBe(true);
    expect(canWriteQuotes(quote)).toBe(false);
  });

  it('sends only actual filters, exact strings, and the preconditions supported by each endpoint', () => {
    const api = TestBed.inject(PurchasingApi);
    const http = TestBed.inject(HttpTestingController);
    api
      .quoteList({ page: 2, supplierId: 'supplier', status: 'Accepted', from: '2042-01-01' })
      .subscribe();
    const query = http.expectOne((request) => request.url === '/api/v1/quotations');
    expect(query.request.params.get('status')).toBe('Accepted');
    expect(query.request.params.get('sort')).toBeNull();
    query.flush({ items: [], page: 2, pageSize: 25, totalCount: 0 });
    api.createPrice(price, 'same-intent').subscribe();
    http.expectOne('/api/v1/auth/csrf').flush(null);
    const posting = http.expectOne('/api/v1/supplier-prices');
    expect(posting.request.body.unitPrice).toBe(price.unitPrice);
    expect(posting.request.headers.get('Idempotency-Key')).toBe('same-intent');
    expect(posting.request.headers.has('If-Match')).toBe(false);
    posting.flush(price);
    const quote: QuoteInput = {
      supplierId: 'supplier',
      validUntil: '2042-01-01',
      currency: 'VND',
      notes: null,
      items: [],
    };
    api.editQuote('quote', 'version', quote).subscribe();
    http.expectOne('/api/v1/auth/csrf').flush(null);
    const edit = http.expectOne('/api/v1/quotations/quote');
    expect(edit.request.headers.get('If-Match')).toBe('"version"');
    expect(edit.request.headers.has('Idempotency-Key')).toBe(false);
    expect(edit.request.method).toBe('PUT');
    edit.flush(quote);
    http.verify();
  });
});
