import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { switchMap } from 'rxjs';

export interface WarehouseInput {
  readonly code: string;
  readonly name: string;
}

export interface Warehouse extends WarehouseInput {
  readonly id: string;
  readonly departmentId: string | null;
  readonly departmentName: string | null;
  readonly isActive: boolean;
  readonly createdAt: string;
  readonly updatedAt: string | null;
  readonly version: string;
}

export interface WarehousePage {
  readonly items: readonly Warehouse[];
  readonly page: number;
  readonly pageSize: number;
  readonly totalCount: number;
}

export interface WarehouseSearch {
  readonly page: number;
  readonly sort: 'code' | '-code' | 'name' | '-name';
  readonly search: string;
  readonly status: 'all' | 'active' | 'inactive';
  readonly kind: 'all' | 'central' | 'departmental';
  readonly departmentId?: string;
}

@Injectable({ providedIn: 'root' })
export class WarehouseApi {
  private readonly http = inject(HttpClient);
  private readonly url = '/api/v1/warehouses';

  list(query: WarehouseSearch) {
    const params: Record<string, string | number | boolean> = {
      page: query.page,
      pageSize: 25,
      sort: query.sort,
      search: query.search,
    };
    if (query.status !== 'all') params['isActive'] = query.status === 'active';
    if (query.kind !== 'all') params['warehouseKind'] = query.kind;
    if (query.departmentId) params['departmentId'] = query.departmentId;
    return this.http.get<WarehousePage>(this.url, { params });
  }

  get(id: string) {
    return this.http.get<Warehouse>(`${this.url}/${encodeURIComponent(id)}`);
  }

  create(body: WarehouseInput & { departmentId: string | null }, key: string) {
    return this.mutate('POST', this.url, body, { 'Idempotency-Key': key });
  }

  update(item: Warehouse, body: WarehouseInput) {
    return this.mutate('PUT', `${this.url}/${encodeURIComponent(item.id)}`, body, {
      'If-Match': `"${item.version}"`,
    });
  }

  deactivate(item: Warehouse, key: string) {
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
      .pipe(switchMap(() => this.http.request<Warehouse>(method, url, { body, headers })));
  }
}
