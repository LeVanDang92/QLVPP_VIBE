import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { switchMap } from 'rxjs';

export interface Category {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly isActive: boolean;
  readonly createdAt: string;
  readonly updatedAt: string | null;
  readonly version: string;
}

export interface CategoryPage {
  readonly items: readonly Category[];
  readonly page: number;
  readonly pageSize: number;
  readonly totalCount: number;
}

export interface CategorySearch {
  readonly page: number;
  readonly sort: 'code' | '-code' | 'name' | '-name';
  readonly search: string;
  readonly status: 'all' | 'active' | 'inactive';
}

@Injectable({ providedIn: 'root' })
export class CategoryApi {
  private readonly http = inject(HttpClient);
  private readonly url = '/api/v1/categories';

  list(query: CategorySearch) {
    const params: Record<string, string | number | boolean> = {
      page: query.page,
      pageSize: 25,
      sort: query.sort,
      search: query.search,
    };
    if (query.status !== 'all') params['isActive'] = query.status === 'active';
    return this.http.get<CategoryPage>(this.url, { params });
  }

  get(id: string) {
    return this.http.get<Category>(`${this.url}/${encodeURIComponent(id)}`);
  }

  create(body: { code: string; name: string }, key: string) {
    return this.mutate('POST', this.url, body, { 'Idempotency-Key': key });
  }

  update(item: Category, body: { code: string; name: string }) {
    return this.mutate('PUT', `${this.url}/${encodeURIComponent(item.id)}`, body, {
      'If-Match': `"${item.version}"`,
    });
  }

  deactivate(item: Category, key: string) {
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
      .pipe(switchMap(() => this.http.request<Category>(method, url, { body, headers })));
  }
}
