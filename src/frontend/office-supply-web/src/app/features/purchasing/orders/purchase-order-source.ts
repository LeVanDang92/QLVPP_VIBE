import { Component, computed, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { BehaviorSubject, catchError, combineLatest, forkJoin, map, of, switchMap } from 'rxjs';
import { AuthSession } from '../../../core/auth/auth-session';
import { categoryAccess } from '../../catalog/categories/category-access';
import { ProductApi } from '../../catalog/products/product-api';
import { canReadQuotes, hasAll } from '../quotations/purchasing-access';
import {
  Page,
  PurchasingApi,
  Quotation,
  QuotationItem,
  QuotationSummary,
  SupplierPrice,
} from '../quotations/purchasing-api';
import {
  businessDay,
  displayDate,
  displayDecimal,
  httpStatus,
  refreshAccess,
} from '../quotations/purchasing-values';
import { orderError } from './purchase-order-values';

export interface PriceSource {
  readonly priceId?: string;
  readonly quotationItemId?: string;
  readonly unitPrice?: string;
  readonly label?: string;
}

@Component({
  selector: 'app-purchase-order-source',
  imports: [MatButtonModule],
  template: `
    @if (selected(); as source) {
      <p i18n>
        Nguồn đã chọn
        <strong>{{ source.label ?? source.quotationItemId ?? source.priceId }}</strong>
        @if (source.unitPrice) {
          · {{ display(source.unitPrice) }} VND
        }
      </p>
    }
    @if (allowed()) {
      <button
        mat-button
        type="button"
        [attr.aria-expanded]="open()"
        (click)="open.set(!open())"
        i18n
      >
        Chọn nguồn giá
      </button>
    }
    @if (open() && allowed()) {
      <fieldset>
        <legend i18n>Nguồn giá · {{ date(day()) }}</legend>
        @if (loading()) {
          <p role="status" i18n>Đang tải nguồn giá…</p>
        }
        @if (error()) {
          <p role="alert">{{ error() }}</p>
        }
        @if (!loading()) {
          @for (price of prices(); track price.id) {
            <button mat-stroked-button type="button" (click)="usePrice(price)" i18n>
              Dùng giá hiệu lực {{ display(price.unitPrice) }} VND
            </button>
          } @empty {
            <p i18n>Chưa thấy kỳ giá hiệu lực cho vật phẩm này.</p>
          }
          @if (quotesAllowed()) {
            <h4 i18n>Báo giá đã chấp nhận</h4>
            @if (quotes(); as page) {
              @for (quote of page.items; track quote.id) {
                <button mat-button type="button" (click)="quoteId.next(quote.id)">
                  {{ quote.number }} · {{ date(quote.validUntil) }}
                </button>
              } @empty {
                <p i18n>Chưa có báo giá phù hợp.</p>
              }
              @if (page.totalCount > page.pageSize) {
                <button
                  mat-button
                  type="button"
                  [disabled]="page.page <= 1"
                  (click)="pageNumber.next(page.page - 1)"
                  i18n
                >
                  Báo giá trước
                </button>
                <button
                  mat-button
                  type="button"
                  [disabled]="page.page * page.pageSize >= page.totalCount"
                  (click)="pageNumber.next(page.page + 1)"
                  i18n
                >
                  Báo giá sau
                </button>
              }
            }
            @if (quoteLoading()) {
              <p role="status" i18n>Đang kiểm tra dòng báo giá…</p>
            }
            @if (quote(); as detail) {
              @for (line of quoteItems(); track line.id) {
                <button mat-stroked-button type="button" (click)="useQuote(detail, line)" i18n>
                  Dùng {{ detail.number }} · {{ line.productCode }} ·
                  {{ display(line.unitPrice) }} VND
                </button>
              } @empty {
                <p role="alert" i18n>Báo giá không còn dòng hợp lệ cho vật phẩm và đơn vị này.</p>
              }
            }
          }
          <button mat-button type="button" (click)="refresh()" i18n>Tải lại nguồn giá</button>
        }
      </fieldset>
    }
  `,
})
export class PurchaseOrderSource {
  private readonly api = inject(PurchasingApi);
  private readonly auth = inject(AuthSession);
  private readonly products = inject(ProductApi);
  readonly supplierId = input.required<string>();
  readonly productId = input.required<string>();
  readonly unitId = input<string>();
  readonly selected = input<PriceSource>();
  readonly disabled = input(false);
  readonly picked = output<PriceSource>();
  readonly accessLost = output<number>();
  readonly open = signal(false);
  readonly prices = signal<readonly SupplierPrice[]>([]);
  readonly quotes = signal<Page<QuotationSummary> | null>(null);
  readonly quote = signal<Quotation | null>(null);
  readonly error = signal('');
  readonly loading = signal(false);
  readonly quoteLoading = signal(false);
  readonly day = signal(businessDay());
  private readonly currentUnit = signal<string | undefined>(undefined);
  readonly display = displayDecimal;
  readonly date = displayDate;
  readonly pageNumber = new BehaviorSubject(1);
  readonly quoteId = new BehaviorSubject<string | null>(null);
  readonly allowed = computed(
    () => !!this.supplierId() && !this.disabled() && hasAll(this.auth.user(), 'prices.view'),
  );
  readonly quotesAllowed = computed(() => this.allowed() && canReadQuotes(this.auth.user()));
  readonly quoteItems = computed(() => {
    const quote = this.quote();
    const unit = this.unitId() ?? this.currentUnit();
    return quote?.status === 'Accepted' &&
      quote.supplierId === this.supplierId() &&
      quote.currency === 'VND' &&
      quote.validUntil >= this.day() &&
      unit
      ? quote.items.filter(
          (line) =>
            line.productId === this.productId() &&
            line.unitOfMeasureId === unit &&
            line.unitPrice !== undefined,
        )
      : [];
  });

  constructor() {
    const context = combineLatest([
      toObservable(this.open),
      toObservable(this.allowed),
      toObservable(this.quotesAllowed),
      toObservable(this.supplierId),
      toObservable(this.productId),
      toObservable(this.unitId),
    ]);
    combineLatest([context, this.pageNumber])
      .pipe(
        switchMap(([[open, allowed, quotes, supplierId, productId, unit], page]) => {
          this.error.set('');
          this.prices.set([]);
          this.quotes.set(null);
          this.currentUnit.set(undefined);
          this.quoteId.next(null);
          this.loading.set(open && allowed);
          if (!open || !allowed) return of(null);
          const day = businessDay();
          this.day.set(day);
          return forkJoin({
            prices: this.api.priceList({
              page: 1,
              supplierId,
              productId,
              currency: 'VND',
              asOf: day,
            }),
            quotes: quotes
              ? this.api.quoteList({ page, supplierId, productId, status: 'Accepted', from: day })
              : of(null),
            unit:
              !unit && quotes && categoryAccess(this.auth.user(), 'catalog.view')
                ? this.products.get(productId).pipe(
                    map((product) => (product.isActive ? product.unitOfMeasureId : undefined)),
                    catchError(() => of(undefined)),
                  )
                : of(unit),
          }).pipe(
            catchError((error: unknown) => {
              this.report(error);
              return of(null);
            }),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        this.loading.set(false);
        if (!result || !this.allowed()) return;
        this.prices.set(
          result.prices.items.filter(
            (price) =>
              price.supplierId === this.supplierId() &&
              price.productId === this.productId() &&
              price.currency === 'VND' &&
              price.unitPrice !== undefined,
          ),
        );
        this.quotes.set(result.quotes);
        this.currentUnit.set(result.unit);
      });
    combineLatest([context, this.quoteId])
      .pipe(
        switchMap(([[open, , allowed], id]) => {
          this.quote.set(null);
          this.quoteLoading.set(open && allowed && !!id);
          return open && allowed && id
            ? this.api.quote(id).pipe(
                catchError((error: unknown) => {
                  this.report(error);
                  return of(null);
                }),
              )
            : of(null);
        }),
        takeUntilDestroyed(),
      )
      .subscribe((quote) => {
        this.quote.set(quote);
        this.quoteLoading.set(false);
      });
  }

  refresh() {
    this.pageNumber.next(this.pageNumber.value);
  }

  usePrice(price: SupplierPrice) {
    if (!this.allowed() || !this.prices().some((current) => current.id === price.id)) return;
    this.picked.emit({
      priceId: price.id,
      unitPrice: price.unitPrice,
      label: $localize`Kỳ giá hiệu lực`,
    });
    this.open.set(false);
  }

  useQuote(quote: Quotation, line: QuotationItem) {
    if (!this.quotesAllowed() || quote !== this.quote() || !this.quoteItems().includes(line))
      return;
    this.picked.emit({ quotationItemId: line.id, unitPrice: line.unitPrice, label: quote.number });
    this.open.set(false);
  }

  private report(error: unknown) {
    this.error.set(orderError(error));
    const status = httpStatus(error);
    if (status === 401 || status === 403) {
      refreshAccess(this.auth);
      this.accessLost.emit(status);
    }
  }
}
