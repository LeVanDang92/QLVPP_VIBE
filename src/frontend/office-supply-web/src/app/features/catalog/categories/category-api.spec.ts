import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { CategoryApi } from './category-api';

describe('CategoryApi', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
  });

  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('requests a fresh CSRF token before submitting the idempotency header', () => {
    const api = TestBed.inject(CategoryApi);
    const http = TestBed.inject(HttpTestingController);
    api.create({ code: 'PAPER', name: 'Giấy' }, 'test-key').subscribe();
    http.expectOne('/api/v1/auth/csrf').flush(null, { status: 204, statusText: 'No Content' });
    const write = http.expectOne('/api/v1/categories');
    expect(write.request.method).toBe('POST');
    expect(write.request.headers.get('Idempotency-Key')).toBe('test-key');
    write.flush({ id: 'test-id' });
  });

  it('only includes an active filter when the user selects a state', () => {
    const api = TestBed.inject(CategoryApi);
    api.list({ page: 2, search: 'paper', status: 'inactive', sort: '-code' }).subscribe();
    const request = TestBed.inject(HttpTestingController).expectOne(
      (item) => item.url === '/api/v1/categories',
    );
    expect(request.request.params.get('isActive')).toBe('false');
    expect(request.request.params.get('sort')).toBe('-code');
    expect(request.request.params.get('page')).toBe('2');
    request.flush({ items: [], totalCount: 0 });
  });
});
