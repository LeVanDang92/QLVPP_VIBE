import { Component, inject, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { BehaviorSubject, catchError, of, switchMap } from 'rxjs';
import {
  ConsolidationApi,
  ConsolidationPage,
  DemandLine,
} from '../consolidation/consolidation-api';
import { PurchasingPicker, Reference } from '../quotations/purchasing-picker';
import { displayDecimal, httpStatus } from '../quotations/purchasing-values';
import { orderError, purchasable } from './purchase-order-values';

@Component({
  selector: 'app-purchase-demand-picker',
  imports: [MatButtonModule, PurchasingPicker],
  template: `
    <button mat-stroked-button type="button" [attr.aria-expanded]="open()" (click)="toggle()" i18n>
      Thêm dòng nhu cầu
    </button>
    @if (open()) {
      <fieldset>
        <legend i18n>Nhu cầu đã duyệt còn thiếu</legend>
        <app-purchasing-picker
          kind="product"
          label="Lọc vật phẩm"
          i18n-label
          [activeOnly]="true"
          [selected]="product()"
          (selectedChange)="product.set($event); load(1)"
        />
        @if (loading()) {
          <p role="status" i18n>Đang tải nhu cầu…</p>
        } @else if (error()) {
          <p role="alert">{{ error() }}</p>
          <button mat-button type="button" (click)="load(1)" i18n>Thử lại</button>
        } @else if (result(); as page) {
          @for (row of page.items; track row.requisitionItemId) {
            <div>
              <button
                mat-button
                type="button"
                [disabled]="!eligible(row)"
                (click)="picked.emit(row)"
                i18n
              >
                {{ row.requisitionNumber }} · {{ row.department.name }} · {{ row.product.code }} ·
                Thiếu {{ display(row.shortage) }}
              </button>
            </div>
          } @empty {
            <p i18n>Không có nhu cầu phù hợp.</p>
          }
          @if (page.totalCount > page.pageSize) {
            <button
              mat-button
              type="button"
              [disabled]="page.page <= 1"
              (click)="load(page.page - 1)"
              i18n
            >
              Trang nhu cầu trước
            </button>
            <button
              mat-button
              type="button"
              [disabled]="page.page * page.pageSize >= page.totalCount"
              (click)="load(page.page + 1)"
              i18n
            >
              Trang nhu cầu sau
            </button>
          }
        }
      </fieldset>
    }
  `,
})
export class PurchaseDemandPicker {
  private readonly api = inject(ConsolidationApi);
  private readonly query = new BehaviorSubject<number | null>(null);
  readonly picked = output<DemandLine>();
  readonly denied = output<number>();
  readonly open = signal(false);
  readonly result = signal<ConsolidationPage<DemandLine> | null>(null);
  readonly product = signal<Reference | null>(null);
  readonly error = signal('');
  readonly loading = signal(false);
  readonly eligible = purchasable;
  readonly display = displayDecimal;

  constructor() {
    this.query
      .pipe(
        switchMap((page) => {
          this.result.set(null);
          this.error.set('');
          this.loading.set(page !== null);
          return page === null
            ? of(null)
            : this.api
                .demand({
                  page,
                  productId: this.product()?.id,
                  shortageStatus: 'shortage',
                  sort: 'requisitionNumber',
                })
                .pipe(
                  catchError((error: unknown) => {
                    this.error.set(orderError(error));
                    const status = httpStatus(error);
                    if (status === 401 || status === 403) this.denied.emit(status);
                    return of(null);
                  }),
                );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        this.result.set(result);
        this.loading.set(false);
      });
  }

  toggle() {
    this.open.update((open) => !open);
    this.query.next(this.open() ? 1 : null);
  }

  load(page: number) {
    this.query.next(page);
  }
}
