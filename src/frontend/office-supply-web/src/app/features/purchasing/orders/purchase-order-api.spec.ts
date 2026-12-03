import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { CurrentUser } from '../../../core/auth/auth-session';
import { OrderInput, PurchaseOrder, PurchaseOrderApi } from './purchase-order-api';
import { maximumQuantity, quantity, units, visibleOrder } from './purchase-order-values';

describe('purchase order HTTP contracts', () => {
  let api: PurchaseOrderApi;
  let http: HttpTestingController;
  const base = '/api/v1/purchase-orders';
  const order: PurchaseOrder = {
    id: 'po',
    number: 'PO-1',
    status: 'Draft',
    supplierId: 'supplier',
    warehouseId: 'central',
    currency: 'VND',
    orderedAt: null,
    expectedDate: null,
    createdAt: '2026-12-02T00:00:00Z',
    version: 'AAAAAAAABBE=',
    items: [],
  };
  const body: OrderInput = {
    supplierId: order.supplierId,
    warehouseId: order.warehouseId,
    currency: 'VND',
    expectedDate: '2042-02-03',
    notes: null,
    items: [
      {
        productId: 'product',
        priceId: null,
        quotationItemId: 'quote-item',
        quantity: '2.235',
        allocations: [
          { requisitionItemId: 'first', quantity: '1.234' },
          { requisitionItemId: 'second', quantity: '1.001' },
        ],
      },
    ],
  };

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    api = TestBed.inject(PurchaseOrderApi);
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('passes server filters and preserves calendar dates in the draft contract', () => {
    api
      .list({
        page: 2,
        warehouseId: 'central',
        from: '2042-02-03',
        to: '2042-02-04',
        status: 'Draft',
      })
      .subscribe();
    const read = http.expectOne((request) => request.url === base);
    expect(read.request.params.get('page')).toBe('2');
    expect(read.request.params.get('warehouseId')).toBe('central');
    expect(read.request.params.get('from')).toBe('2042-02-03');
    expect(read.request.params.get('to')).toBe('2042-02-04');
    read.flush({ items: [] });
    api.create(body, 'same-key').subscribe();
    http.expectOne('/api/v1/auth/csrf').flush(null);
    const create = http.expectOne({ method: 'POST', url: base });
    expect(create.request.body).toEqual(body);
    expect(create.request.headers.get('Idempotency-Key')).toBe('same-key');
    create.flush(order);
  });

  it('uses a versioned PUT and posts confirmation without a body', () => {
    api.update(order, body).subscribe();
    http.expectOne('/api/v1/auth/csrf').flush(null);
    const edit = http.expectOne({ method: 'PUT', url: base + '/po' });
    expect(edit.request.headers.get('If-Match')).toBe('"AAAAAAAABBE="');
    expect(edit.request.headers.has('Idempotency-Key')).toBe(false);
    edit.flush(order);
    api.action(order, { kind: 'confirm' }, 'confirm-key').subscribe();
    http.expectOne('/api/v1/auth/csrf').flush(null);
    const confirm = http.expectOne({ method: 'POST', url: base + '/po/confirm' });
    expect(confirm.request.body).toBeNull();
    expect(confirm.request.headers.get('Idempotency-Key')).toBe('confirm-key');
    expect(confirm.request.headers.get('If-Match')).toBe('"AAAAAAAABBE="');
    confirm.flush({ ...order, status: 'Confirmed' });
  });

  it('keeps exact quantity decimals up to SQL scale and bounds', () => {
    expect(units('999999999999999.999')).toBe(maximumQuantity);
    expect(quantity((units('123456789876543,001') ?? 0n) + 2n)).toBe('123456789876543.003');
    expect(units('0.0001')).toBeNull();
    expect(units('1000000000000000')).toBeNull();
  });

  it('purges nested and monetary fields when viewing scope is reduced', () => {
    const grants: CurrentUser = {
      userId: 'user',
      displayName: 'User',
      roles: [],
      mustChangePassword: false,
      departmentId: null,
      permissions: [{ permission: 'purchase-orders.view', scope: 'Assigned' }],
    };
    const result = visibleOrder(
      {
        ...order,
        totalAmount: '1234.5678',
        notes: 'restricted',
        items: [
          {
            id: 'line',
            productId: 'product',
            unitPrice: '1234.5678',
            lineAmount: '1235.0000',
            priceId: 'price',
            quotationItemId: 'quote',
            quantity: '1.000',
            allocations: [
              {
                id: 'alloc',
                requisitionItemId: 'demand',
                quantity: '1.000',
                receivedQuantity: '0.000',
                cancelledQuantity: '0.000',
              },
            ],
          },
        ],
      },
      grants,
    );
    expect(JSON.stringify(result)).not.toMatch(
      /restricted|1234|priceId|quotationItemId|allocations/,
    );
  });
});
