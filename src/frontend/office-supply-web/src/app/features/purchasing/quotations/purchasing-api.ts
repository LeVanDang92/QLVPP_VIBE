import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { switchMap } from 'rxjs';

export type QuotationStatus = 'Draft' | 'Submitted' | 'Accepted' | 'Rejected' | 'Cancelled';
export type QuotationAction = 'submit' | 'accept' | 'reject' | 'cancel';
export interface Page<T> {
  readonly items: readonly T[];
  readonly page: number;
  readonly pageSize: number;
  readonly totalCount: number;
}

interface PageQuery {
  readonly page: number;
  readonly pageSize?: number;
}
export interface PriceQuery extends PageQuery {
  readonly supplierId?: string;
  readonly productId?: string;
  readonly currency?: string;
  readonly asOf?: string;
}
export interface QuoteQuery extends Omit<PriceQuery, 'currency' | 'asOf'> {
  readonly search?: string;
  readonly status?: QuotationStatus;
  readonly from?: string;
  readonly to?: string;
}
export interface QuotationSummary {
  readonly id: string;
  readonly number: string;
  readonly supplierId: string;
  readonly supplierCode: string;
  readonly supplierName: string;
  readonly status: QuotationStatus;
  readonly validUntil: string;
  readonly currency: string;
  readonly lineCount: number;
  readonly createdAt: string;
  readonly updatedAt: string | null;
  readonly version: string;
}
export interface QuotationItem {
  readonly id: string;
  readonly productId: string;
  readonly productCode: string;
  readonly productName: string;
  readonly unitOfMeasureId: string;
  readonly unitCode: string;
  readonly quantity: string;
  readonly unitPrice?: string;
}
export interface Quotation extends QuotationSummary {
  readonly notes: string | null;
  readonly items: readonly QuotationItem[];
}
export interface QuoteInput {
  readonly supplierId: string;
  readonly currency: string;
  readonly validUntil: string;
  readonly notes: string | null;
  readonly items: readonly {
    readonly productId: string;
    readonly quantity: string;
    readonly unitPrice: string;
  }[];
}
export interface PriceInput {
  readonly supplierId: string;
  readonly productId: string;
  readonly currency: string;
  readonly unitPrice: string;
  readonly effectiveFrom: string;
  readonly quotationItemId: string | null;
  readonly reason: string;
}
export interface SupplierPrice extends Omit<
  PriceInput,
  'reason' | 'quotationItemId' | 'unitPrice'
> {
  readonly id: string;
  readonly quotationItemId?: string;
  readonly unitPrice?: string;
  readonly effectiveTo: string | null;
  readonly createdAt: string;
  readonly updatedAt: string | null;
  readonly version: string;
}

@Injectable({ providedIn: 'root' })
export class PurchasingApi {
  private readonly http = inject(HttpClient);
  private readonly quotes = '/api/v1/quotations';
  private readonly prices = '/api/v1/supplier-prices';

  quoteList(query: QuoteQuery) {
    return this.http.get<Page<QuotationSummary>>(this.quotes, { params: params(query) });
  }
  quote(id: string) {
    return this.http.get<Quotation>(this.quoteUrl(id));
  }
  priceList(query: PriceQuery) {
    return this.http.get<Page<SupplierPrice>>(this.prices, { params: params(query) });
  }

  createQuote(body: QuoteInput, key: string) {
    return this.write<Quotation>('POST', this.quotes, body, { 'Idempotency-Key': key });
  }
  editQuote(id: string, version: string, body: QuoteInput) {
    return this.write<Quotation>('PUT', this.quoteUrl(id), body, { 'If-Match': `"${version}"` });
  }
  action(id: string, version: string, action: QuotationAction, reason: string | null, key: string) {
    return this.write<Quotation>(
      'POST',
      `${this.quoteUrl(id)}/${action}`,
      { reason },
      {
        'If-Match': `"${version}"`,
        'Idempotency-Key': key,
      },
    );
  }
  createPrice(body: PriceInput, key: string) {
    return this.write<SupplierPrice>('POST', this.prices, body, { 'Idempotency-Key': key });
  }
  private quoteUrl(id: string) {
    return `${this.quotes}/${encodeURIComponent(id)}`;
  }
  private write<T>(
    method: 'POST' | 'PUT',
    url: string,
    body: object,
    headers: Record<string, string>,
  ) {
    return this.http
      .get<void>('/api/v1/auth/csrf')
      .pipe(switchMap(() => this.http.request<T>(method, url, { body, headers })));
  }
}
function params(query: object): Record<string, string | number> {
  return Object.fromEntries(
    Object.entries(query).filter(([, value]) => value !== '' && value !== undefined),
  );
}
