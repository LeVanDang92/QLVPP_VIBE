import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { switchMap } from 'rxjs';

export interface ProductInput {
  readonly code: string;
  readonly name: string;
  readonly categoryId: string;
  readonly unitOfMeasureId: string;
  readonly description: string | null;
  readonly minimumStockLevel: string;
}

export interface Product extends ProductInput {
  readonly id: string;
  readonly categoryName: string;
  readonly categoryIsActive: boolean;
  readonly unitOfMeasureName: string;
  readonly unitOfMeasureIsActive: boolean;
  readonly isActive: boolean;
  readonly createdAt: string;
  readonly updatedAt: string | null;
  readonly version: string;
}

export interface ProductPage {
  readonly items: readonly Product[];
  readonly page: number;
  readonly pageSize: number;
  readonly totalCount: number;
}

export interface ProductSearch {
  readonly page: number;
  readonly sort: 'code' | '-code' | 'name' | '-name';
  readonly search: string;
  readonly status: 'all' | 'active' | 'inactive';
  readonly categoryId: string | null;
  readonly unitOfMeasureId: string | null;
}

@Injectable({ providedIn: 'root' })
export class ProductApi {
  private readonly http = inject(HttpClient);
  private readonly url = '/api/v1/products';

  list(query: ProductSearch) {
    const params: Record<string, string | number | boolean> = {
      page: query.page,
      pageSize: 25,
      sort: query.sort,
      search: query.search,
    };
    if (query.status !== 'all') params['isActive'] = query.status === 'active';
    if (query.categoryId) params['categoryId'] = query.categoryId;
    if (query.unitOfMeasureId) params['unitOfMeasureId'] = query.unitOfMeasureId;
    return this.http.get<ProductPage>(this.url, { params });
  }

  get(id: string) {
    return this.http.get<Product>(`${this.url}/${encodeURIComponent(id)}`);
  }

  create(body: ProductInput, key: string) {
    return this.mutate('POST', this.url, body, { 'Idempotency-Key': key });
  }

  update(item: Product, body: ProductInput) {
    return this.mutate('PUT', `${this.url}/${encodeURIComponent(item.id)}`, body, {
      'If-Match': `"${item.version}"`,
    });
  }

  deactivate(item: Product, key: string) {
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
      .pipe(switchMap(() => this.http.request<Product>(method, url, { body, headers })));
  }
}
