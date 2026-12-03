import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { switchMap } from 'rxjs';
import { Page } from '../quotations/purchasing-api';

export type OrderStatus =
  'Draft' | 'Confirmed' | 'PartiallyReceived' | 'Received' | 'Closed' | 'Cancelled';

export interface OrderQuery {
  readonly page: number;
  readonly supplierId?: string;
  readonly warehouseId?: string;
  readonly productId?: string;
  readonly status?: OrderStatus | '';
  readonly search?: string;
  readonly from?: string;
  readonly to?: string;
}

export interface OrderSummary {
  readonly id: string;
  readonly number: string;
  readonly status: OrderStatus;
  readonly supplierId: string;
  readonly warehouseId: string;
  readonly currency: string;
  readonly expectedDate: string | null;
  readonly orderedAt: string | null;
  readonly createdAt: string;
  readonly version: string;
}

export interface OrderAllocation {
  readonly id: string;
  readonly requisitionItemId: string;
  readonly quantity: string;
  readonly receivedQuantity: string;
  readonly cancelledQuantity: string;
}

export interface OrderItem {
  readonly id: string;
  readonly productId: string;
  readonly quantity: string;
  readonly unitPrice?: string;
  readonly lineAmount?: string;
  readonly priceId?: string;
  readonly quotationItemId?: string;
  readonly allocations?: readonly OrderAllocation[];
}

export interface PurchaseOrder extends OrderSummary {
  readonly notes?: string;
  readonly totalAmount?: string;
  readonly items: readonly OrderItem[];
}

export interface OrderInput {
  readonly supplierId: string;
  readonly warehouseId: string;
  readonly currency: 'VND';
  readonly expectedDate: string | null;
  readonly notes: string | null;
  readonly items: readonly {
    readonly productId: string;
    readonly quantity: string;
    readonly priceId: string | null;
    readonly quotationItemId: string | null;
    readonly allocations: readonly { requisitionItemId: string; quantity: string }[];
  }[];
}

export type OrderAction =
  { readonly kind: 'confirm' } | { readonly kind: 'cancel'; readonly reason: string };

@Injectable({ providedIn: 'root' })
export class PurchaseOrderApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/v1/purchase-orders';

  list(query: OrderQuery) {
    const params: Record<string, string | number> = {};
    for (const [name, value] of Object.entries(query)) {
      if (value !== undefined && value !== '') params[name] = value;
    }
    return this.http.get<Page<OrderSummary>>(this.base, { params });
  }

  get(id: string) {
    return this.http.get<PurchaseOrder>(this.url(id));
  }

  vendorList(id: string) {
    return this.http.get(`${this.url(id)}/vendor-list`, {
      observe: 'response',
      responseType: 'blob',
    });
  }

  create(body: OrderInput, key: string) {
    return this.write('POST', this.base, body, { 'Idempotency-Key': key });
  }

  update(order: OrderSummary, body: OrderInput) {
    return this.write('PUT', this.url(order.id), body, { 'If-Match': `"${order.version}"` });
  }

  action(order: OrderSummary, action: OrderAction, key: string) {
    return this.write(
      'POST',
      `${this.url(order.id)}/${action.kind}`,
      action.kind === 'confirm' ? null : { reason: action.reason },
      { 'Idempotency-Key': key, 'If-Match': `"${order.version}"` },
    );
  }

  private url(id: string) {
    return `${this.base}/${encodeURIComponent(id)}`;
  }

  private write(
    method: 'POST' | 'PUT',
    url: string,
    body: OrderInput | { reason: string } | null,
    headers: Record<string, string>,
  ) {
    return this.http
      .get<void>('/api/v1/auth/csrf')
      .pipe(switchMap(() => this.http.request<PurchaseOrder>(method, url, { body, headers })));
  }
}
