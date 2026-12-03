import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { BehaviorSubject, catchError, combineLatest, map, of, switchMap } from 'rxjs';
import { AuthSession } from '../../../core/auth/auth-session';
import { hasAll } from './purchasing-access';
import {
  Page,
  PriceInput,
  PurchasingApi,
  QuotationItem,
  QuotationSummary,
  SupplierPrice,
} from './purchasing-api';
import { PurchasingPicker, Reference } from './purchasing-picker';
import {
  businessDay,
  decimalValidator,
  displayDate,
  displayDecimal,
  exactDecimal,
  httpStatus,
  PostIntent,
  purchasingError,
} from './purchasing-values';

export type PriceDialogResult =
  { kind: 'saved'; supplier: Reference; product: Reference } | { kind: 'denied' | 'session' };
export interface PriceDialogData {
  supplier: Reference | null;
  product: Reference | null;
}

@Component({
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
    PurchasingPicker,
  ],
  templateUrl: './supplier-price-dialog.html',
  styleUrl: './purchasing.scss',
})
export class SupplierPriceDialog {
  readonly dialog = inject<MatDialogRef<SupplierPriceDialog, PriceDialogResult>>(MatDialogRef);
  private readonly data = inject<PriceDialogData>(MAT_DIALOG_DATA);
  private readonly api = inject(PurchasingApi);
  private readonly auth = inject(AuthSession);
  private readonly destroy = inject(DestroyRef);
  private readonly key = new PostIntent<PriceInput>();
  readonly form = inject(FormBuilder).nonNullable.group({
    effectiveFrom: [businessDay(), Validators.required],
    unitPrice: ['', decimalValidator(4)],
    reason: ['', Validators.required],
  });
  readonly canManage = computed(() => hasAll(this.auth.user(), 'prices.manage'));
  readonly canRead = computed(() => hasAll(this.auth.user(), 'prices.view'));
  readonly withSource = computed(
    () => this.canRead() && hasAll(this.auth.user(), 'quotations.manage'),
  );
  readonly supplierLookup = computed(() => hasAll(this.auth.user(), 'suppliers.view'));
  readonly productLookup = computed(() => hasAll(this.auth.user(), 'catalog.view'));
  readonly supplier = signal<Reference | null>(this.data.supplier);
  readonly product = signal<Reference | null>(this.data.product);
  readonly today = businessDay();
  readonly date = displayDate;
  readonly decimal = displayDecimal;
  readonly supplierLabel = $localize`Nhà cung cấp`;
  readonly productLabel = $localize`Vật phẩm`;
  readonly busy = signal(false);
  readonly uncertain = signal(false);
  readonly error = signal('');
  readonly preview = signal<SupplierPrice | null>(null);
  readonly previewError = signal('');
  readonly previewLoading = signal(false);
  readonly sourcesOpen = signal(false);
  readonly sources = signal<Page<QuotationSummary> | null>(null);
  readonly sourceError = signal('');
  readonly sourceLoading = signal(false);
  readonly source = signal<{ quote: QuotationSummary; item: QuotationItem } | null>(null);
  private readonly sourcePage = new BehaviorSubject(1);
  private readonly sourcePick = new BehaviorSubject<QuotationSummary | null>(null);
  private readonly dateFilter = toSignal(this.form.controls.effectiveFrom.valueChanges, {
    initialValue: this.today,
  });

  constructor() {
    this.dialog.disableClose = true;
    const priceKey = combineLatest([toObservable(this.supplier), toObservable(this.product)]);
    combineLatest([priceKey, toObservable(this.canRead), toObservable(this.dateFilter)])
      .pipe(
        switchMap(([[supplier, product], canRead, asOf]) => {
          this.preview.set(null);
          this.previewError.set('');
          const allowed = canRead && !!supplier && !!product && !!asOf;
          this.previewLoading.set(allowed);
          if (!allowed) return of(null);
          return this.api
            .priceList({
              page: 1,
              supplierId: supplier.id,
              productId: product.id,
              currency: 'VND',
              asOf,
            })
            .pipe(
              map((data) => data.items[0] ?? null),
              catchError((error: unknown) => {
                this.previewError.set(purchasingError(error));
                if ([401, 403].includes(httpStatus(error))) this.deny(httpStatus(error));
                return of(null);
              }),
            );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((row) => {
        this.preview.set(row);
        this.previewLoading.set(false);
      });

    combineLatest([
      priceKey,
      toObservable(this.withSource),
      toObservable(this.sourcesOpen),
      this.sourcePage,
    ])
      .pipe(
        switchMap(([[supplier, product], allowed, open, page]) => {
          this.sources.set(null);
          this.sourceError.set('');
          this.sourceLoading.set(allowed && open && !!supplier && !!product);
          if (!allowed || !open || !supplier || !product) return of(null);
          return this.api
            .quoteList({
              page,
              supplierId: supplier.id,
              productId: product.id,
              status: 'Accepted',
              from: businessDay(),
            })
            .pipe(
              catchError((error: unknown) => {
                this.sourceError.set(purchasingError(error));
                return of(null);
              }),
            );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((data) => {
        this.sources.set(data);
        this.sourceLoading.set(false);
      });

    combineLatest([this.sourcePick, toObservable(this.withSource), priceKey])
      .pipe(
        switchMap(([quote, allowed, [supplier, product]]) => {
          if (!allowed && quote) {
            this.form.controls.unitPrice.setValue('');
            this.key.clear();
            this.deny(403);
            return of(null);
          }
          this.source.set(null);
          if (!quote || !allowed || !supplier || !product) return of(null);
          this.sourceLoading.set(true);
          return this.api.quote(quote.id).pipe(
            map((detail) => {
              const item = detail.items.find((row) => row.productId === product.id);
              if (
                !item?.unitPrice ||
                detail.status !== 'Accepted' ||
                detail.supplierId !== supplier.id ||
                detail.validUntil < businessDay()
              ) {
                this.sourceError.set($localize`Dòng báo giá không còn khả dụng.`);
                return null;
              }
              return { quote, item };
            }),
            catchError((error: unknown) => {
              this.sourceError.set(purchasingError(error));
              return of(null);
            }),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((selected) => {
        this.source.set(selected);
        this.sourceLoading.set(false);
        if (selected?.item.unitPrice) {
          this.form.controls.unitPrice.setValue(selected.item.unitPrice);
          this.sourcesOpen.set(false);
        }
      });
  }

  pick(kind: 'supplier' | 'product', reference: Reference | null) {
    this.clearSource();
    (kind === 'supplier' ? this.supplier : this.product).set(reference);
  }
  clearSource() {
    if (this.source()) this.form.controls.unitPrice.setValue('');
    this.sourcePick.next(null);
    this.sourcesOpen.set(false);
    this.sourcePage.next(1);
  }
  selectSource(quote: QuotationSummary) {
    this.sourcePick.next(quote);
  }
  move(offset: number) {
    this.sourcePage.next(this.sourcePage.value + offset);
  }

  save() {
    if (this.busy()) return;
    if (!this.canManage()) {
      this.deny(403);
      return;
    }
    const supplier = this.supplier(),
      product = this.product();
    const data = this.form.getRawValue();
    const reason = data.reason.trim(),
      unitPrice = exactDecimal(data.unitPrice, 4);
    const source = this.source();
    if (source && !this.withSource()) {
      this.deny(403);
      return;
    }
    if (
      !supplier ||
      !product ||
      !unitPrice ||
      !data.effectiveFrom ||
      !reason ||
      reason.length > 1000
    ) {
      this.error.set($localize`Chọn nhà cung cấp, vật phẩm và nhập ngày, đơn giá và lý do hợp lệ.`);
      return;
    }
    if (data.effectiveFrom < businessDay()) {
      this.error.set($localize`Ngày hiệu lực phải từ hôm nay theo giờ Việt Nam.`);
      return;
    }
    if (
      supplier.isActive === false ||
      product.isActive === false ||
      product.unitOfMeasureIsActive === false
    ) {
      this.error.set($localize`Chọn nhà cung cấp, vật phẩm và đơn vị cơ sở đang hoạt động.`);
      return;
    }
    const { key, body } = this.key.prepare({
      supplierId: supplier.id,
      productId: product.id,
      currency: 'VND',
      unitPrice,
      effectiveFrom: data.effectiveFrom,
      quotationItemId: source?.item.id ?? null,
      reason,
    });
    this.busy.set(true);
    this.error.set('');
    this.api
      .createPrice(body, key)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: () => this.dialog.close({ kind: 'saved', supplier, product }),
        error: (failure: unknown) => {
          this.busy.set(false);
          const status = httpStatus(failure);
          if ([401, 403, 404].includes(status)) {
            this.deny(status);
            return;
          }
          this.uncertain.set(status === 0 || status >= 500);
          this.error.set(purchasingError(failure, true));
        },
      });
  }

  private deny(status: number) {
    this.dialog.close({ kind: status === 401 ? 'session' : 'denied' });
  }
}
