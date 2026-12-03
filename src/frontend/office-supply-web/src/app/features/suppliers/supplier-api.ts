import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { switchMap } from 'rxjs';

export interface SupplierInput {
  readonly code: string;
  readonly name: string;
  readonly email: string | null;
  readonly phone: string | null;
  readonly address: string | null;
}

export interface Supplier extends SupplierInput {
  readonly id: string;
  readonly isActive: boolean;
  readonly createdAt: string;
  readonly updatedAt: string | null;
  readonly version: string;
}

export interface SupplierPage {
  readonly items: readonly Supplier[];
  readonly page: number;
  readonly pageSize: number;
  readonly totalCount: number;
}

export interface SupplierSearch {
  readonly page: number;
  readonly sort: 'code' | '-code' | 'name' | '-name';
  readonly search: string;
  readonly status: 'all' | 'active' | 'inactive';
}

@Injectable({ providedIn: 'root' })
export class SupplierApi {
  private readonly http = inject(HttpClient);
  private readonly url = '/api/v1/suppliers';

  list(query: SupplierSearch) {
    const params: Record<string, string | number | boolean> = {
      page: query.page,
      pageSize: 25,
      sort: query.sort,
      search: query.search,
    };
    if (query.status !== 'all') params['isActive'] = query.status === 'active';
    return this.http.get<SupplierPage>(this.url, { params });
  }

  get(id: string) {
    return this.http.get<Supplier>(`${this.url}/${encodeURIComponent(id)}`);
  }

  create(body: SupplierInput, key: string) {
    return this.mutate('POST', this.url, body, { 'Idempotency-Key': key });
  }

  update(item: Supplier, body: SupplierInput) {
    return this.mutate('PUT', `${this.url}/${encodeURIComponent(item.id)}`, body, {
      'If-Match': `"${item.version}"`,
    });
  }

  deactivate(item: Supplier, key: string) {
    return this.mutate(
      'POST',
      `${this.url}/${encodeURIComponent(item.id)}/deactivate`,
      {},
      {
        'If-Match': `"${item.version}"`,
        'Idempotency-Key': key,
      },
    );
  }

  private mutate(
    method: 'POST' | 'PUT',
    url: string,
    body: object,
    headers: Record<string, string>,
  ) {
    return this.http
      .get<void>('/api/v1/auth/csrf')
      .pipe(switchMap(() => this.http.request<Supplier>(method, url, { body, headers })));
  }
}
