import { Component, inject, input, model, signal } from '@angular/core';
import { toObservable, takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { BehaviorSubject, catchError, combineLatest, of, switchMap, timer } from 'rxjs';
import { ProductApi } from '../../catalog/products/product-api';
import { WarehouseApi } from '../../inventory/warehouses/warehouse-api';
import { SupplierApi } from '../../suppliers/supplier-api';
import { Page } from './purchasing-api';
import { purchasingError } from './purchasing-values';

export interface Reference {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly isActive?: boolean;
  readonly unitOfMeasureIsActive?: boolean;
}

@Component({
  selector: 'app-purchasing-picker',
  imports: [ReactiveFormsModule, MatButtonModule, MatFormFieldModule, MatInputModule],
  template: `
    <div class="picker">
      <span>{{ label() }}:</span>
      <strong [attr.title]="selected()?.name">{{ selected()?.name || emptyText }}</strong>
      @if (allowed()) {
        <button
          mat-button
          type="button"
          (click)="open.set(!open())"
          [attr.aria-expanded]="open()"
          i18n
        >
          Chọn {{ label() }}
        </button>
      }
      @if (selected() && clearable()) {
        <button mat-button type="button" (click)="selected.set(null); open.set(false)" i18n>
          Bỏ chọn
        </button>
      }
    </div>
    @if (open() && allowed()) {
      <fieldset>
        <legend>{{ label() }}</legend>
        <mat-form-field appearance="outline" subscriptSizing="dynamic">
          <mat-label i18n>Tìm {{ label() }}</mat-label>
          <input matInput type="search" maxlength="100" [formControl]="search" />
        </mat-form-field>
        @if (loading()) {
          <p role="status" i18n>Đang tải tùy chọn…</p>
        } @else if (error()) {
          <p role="alert">{{ error() }}</p>
          <button mat-button type="button" (click)="move(0)" i18n>Thử lại</button>
        } @else if (result(); as data) {
          @for (option of data.items; track option.id) {
            <button mat-button type="button" (click)="selected.set(option); open.set(false)">
              {{ option.code }} · {{ option.name }}
            </button>
          } @empty {
            <p role="status" i18n>Không tìm thấy tùy chọn.</p>
          }
          @if (data.totalCount > data.pageSize) {
            <div>
              <button mat-button type="button" [disabled]="data.page <= 1" (click)="move(-1)" i18n>
                Tùy chọn trước
              </button>
              <button
                mat-button
                type="button"
                [disabled]="data.page * data.pageSize >= data.totalCount"
                (click)="move(1)"
                i18n
              >
                Tùy chọn sau
              </button>
            </div>
          }
        }
      </fieldset>
    }
  `,
  styles: [
    `
      .picker {
        display: flex;
        align-items: center;
        gap: 6px;
        flex-wrap: wrap;
      }

      fieldset {
        min-width: 0;
        margin: 6px 0;
        border: 1px solid var(--ui-line);
        border-radius: 8px;
      }

      :host-context(.lookups) {
        min-width: 0;

        .picker {
          display: grid;
          min-height: 56px;
          grid-template-columns: minmax(0, 1fr) auto;
          gap: 2px 4px;
          padding: 4px 8px 4px 12px;
          border: 1px solid var(--ui-line);
          border-radius: 8px;
        }

        .picker > span,
        .picker > strong {
          grid-column: 1;
        }

        .picker > span {
          align-self: end;
          color: var(--ui-muted);
          font-size: 12px;
        }

        .picker > strong {
          align-self: start;
          overflow: hidden;
          text-overflow: ellipsis;
          white-space: nowrap;
        }

        .picker > button:first-of-type {
          grid-column: 2;
          grid-row: 1 / span 2;
        }

        .picker > button:nth-of-type(2) {
          grid-column: 2;
        }

        mat-form-field {
          width: 100%;
        }
      }
    `,
  ],
})
export class PurchasingPicker {
  private readonly products = inject(ProductApi);
  private readonly suppliers = inject(SupplierApi);
  private readonly warehouses = inject(WarehouseApi);
  readonly kind = input.required<'supplier' | 'product' | 'warehouse'>();
  readonly label = input.required<string>();
  readonly allowed = input(true);
  readonly activeOnly = input(false);
  readonly clearable = input(true);
  readonly selected = model<Reference | null>(null);
  readonly emptyText = $localize`Chưa chọn`;
  readonly open = signal(false);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly result = signal<Page<Reference> | null>(null);
  readonly search = new FormControl('', { nonNullable: true });
  private readonly query = new BehaviorSubject({ page: 1, search: '', delay: 0 });

  constructor() {
    this.search.valueChanges
      .pipe(takeUntilDestroyed())
      .subscribe((search) => this.query.next({ page: 1, search: search.trim(), delay: 280 }));
    combineLatest([toObservable(this.open), toObservable(this.allowed), this.query])
      .pipe(
        switchMap(([open, allowed, query]) => {
          this.result.set(null);
          this.error.set('');
          this.loading.set(open && allowed);
          if (!open || !allowed) return of(null);
          return timer(query.delay).pipe(
            switchMap(() => {
              const args = {
                page: query.page,
                search: query.search,
                sort: 'code',
                status: this.activeOnly() ? 'active' : 'all',
              } as const;
              switch (this.kind()) {
                case 'supplier':
                  return this.suppliers.list(args);
                case 'warehouse':
                  return this.warehouses.list({ ...args, kind: 'all' });
                case 'product':
                  return this.products.list({ ...args, categoryId: null, unitOfMeasureId: null });
              }
            }),
            catchError((error: unknown) => {
              this.error.set(purchasingError(error));
              return of(null);
            }),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((page) => {
        this.result.set(page);
        this.loading.set(false);
      });
  }

  move(offset: number) {
    this.query.next({ ...this.query.value, page: this.query.value.page + offset, delay: 0 });
  }
}
