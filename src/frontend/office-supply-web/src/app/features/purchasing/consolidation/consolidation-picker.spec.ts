import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { expect, it } from 'vitest';
import { ConsolidationPicker } from './consolidation-picker';

it('cancels an in-flight option request as soon as the user types a newer search', async () => {
  TestBed.configureTestingModule({
    imports: [ConsolidationPicker],
    providers: [provideHttpClient(), provideHttpClientTesting()],
  });
  const fixture = TestBed.createComponent(ConsolidationPicker);
  fixture.componentRef.setInput('kind', 'product');
  fixture.componentRef.setInput('label', 'Vật phẩm');
  fixture.detectChanges();
  const http = TestBed.inject(HttpTestingController);
  const path = '/api/v1/consolidations/shortages/options';
  await new Promise<void>((resolve) => setTimeout(resolve, 10));
  const initial = http.expectOne(
    (request) => request.url === path && request.params.get('search') === '',
  );

  fixture.componentInstance.search.setValue('bút');
  expect(initial.cancelled).toBe(true);
  await new Promise<void>((resolve) => setTimeout(resolve, 300));
  const current = http.expectOne(
    (request) => request.url === path && request.params.get('search') === 'bút',
  );
  current.flush({
    items: [{ id: 'pen', code: 'PEN', name: 'Bút' }],
    page: 1,
    pageSize: 25,
    totalCount: 1,
  });
  expect(fixture.componentInstance.result()?.items[0].id).toBe('pen');
  http.verify();
});
