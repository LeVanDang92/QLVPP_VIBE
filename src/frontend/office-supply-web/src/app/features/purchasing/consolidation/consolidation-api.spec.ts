import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { beforeEach, describe, expect, it } from 'vitest';
import { reservationQuantity } from './consolidation-action-dialog';
import { ConsolidationApi, ReservationIntent } from './consolidation-api';

describe('Consolidation', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
  });

  it('compares positive decimal quantities exactly at the storage limit', () => {
    const maximum = '999999999999999.999';
    expect(reservationQuantity('999999999999999,998', maximum, maximum)).toBe(
      '999999999999999.998',
    );
    expect(reservationQuantity(maximum, '999999999999999.998', maximum)).toBeNull();
    expect(reservationQuantity('0', maximum, maximum)).toBeNull();
    expect(reservationQuantity('1.0001', maximum, maximum)).toBeNull();
    expect(reservationQuantity('1,250', '2.000', '1.249')).toBeNull();
  });

  it('verifies central warehouse scope before accepting a missing balance as zero', () => {
    const api = TestBed.inject(ConsolidationApi);
    const http = TestBed.inject(HttpTestingController);
    const warehouse = {
      id: 'central',
      code: 'CTR',
      name: 'Central',
      departmentId: null,
      isActive: true,
    };
    let available: string | undefined;
    api.centralStock('product').subscribe((stock) => (available = stock?.available));
    http
      .expectOne(
        (request) =>
          request.url === '/api/v1/warehouses' && request.params.get('warehouseKind') === 'central',
      )
      .flush({ items: [warehouse], totalCount: 1 });
    http
      .expectOne(
        (request) =>
          request.url === '/api/v1/stock-balances/options' &&
          request.params.get('warehouseId') === 'central',
      )
      .flush({ items: [warehouse], totalCount: 1 });
    http
      .expectOne(
        (request) =>
          request.url === '/api/v1/stock-balances' && request.params.get('productId') === 'product',
      )
      .flush({ items: [], totalCount: 0 });
    expect(available).toBe('0.000');
    http.verify();
  });

  it('uses the same headers and reason when retrying a release intent', () => {
    const api = TestBed.inject(ConsolidationApi);
    const http = TestBed.inject(HttpTestingController);
    const intent: ReservationIntent = {
      action: 'release',
      key: 'intent-key',
      reservation: { id: 'record', version: 'version' },
      body: { reason: 'Reason' },
    };
    for (const status of [503, 200]) {
      api.mutate(intent).subscribe({ error: () => undefined });
      http.expectOne('/api/v1/auth/csrf').flush(null, { status: 204, statusText: 'No Content' });
      const request = http.expectOne('/api/v1/consolidations/reservations/record/release');
      expect(request.request.headers.get('Idempotency-Key')).toBe('intent-key');
      expect(request.request.headers.get('If-Match')).toBe('"version"');
      expect(request.request.body).toEqual({ reason: 'Reason' });
      request.flush({}, { status, statusText: String(status) });
    }
    http.verify();
  });

  it('does not interpret a warehouse outside the inventory scope as zero stock', () => {
    const api = TestBed.inject(ConsolidationApi);
    const http = TestBed.inject(HttpTestingController);
    const warehouse = {
      id: 'central',
      code: 'CTR',
      name: 'Central',
      departmentId: null,
      isActive: true,
    };
    let status: number | undefined;
    api
      .centralStock('product')
      .subscribe({ error: (error: { status: number }) => (status = error.status) });
    http
      .expectOne((request) => request.url === '/api/v1/warehouses')
      .flush({ items: [warehouse], totalCount: 1 });
    http
      .expectOne((request) => request.url === '/api/v1/stock-balances/options')
      .flush({ items: [], totalCount: 0 });
    expect(status).toBe(403);
    http.expectNone((request) => request.url === '/api/v1/stock-balances');
    http.verify();
  });
});
