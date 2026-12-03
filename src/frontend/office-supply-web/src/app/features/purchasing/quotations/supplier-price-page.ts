import { Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { Router } from '@angular/router';
import { Observable, catchError, from, map, mergeMap, of, reduce, switchMap } from 'rxjs';
import { AuthSession } from '../../../core/auth/auth-session';
import { ProductApi } from '../../catalog/products/product-api';
import { SupplierApi } from '../../suppliers/supplier-api';
import { hasAll } from './purchasing-access';
import { PriceQuery, PurchasingApi, SupplierPrice } from './purchasing-api';
import { usePurchasingGrid } from './purchasing-grid';
import { PurchasingPicker, Reference } from './purchasing-picker';
import { businessDay, displayDate, displayDecimal, refreshAccess } from './purchasing-values';
import { PriceDialogData, PriceDialogResult, SupplierPriceDialog } from './supplier-price-dialog';

interface PriceRow extends SupplierPrice {
  readonly supplierLabel: string;
  readonly productLabel: string;
}
type PriceState = 'effective' | 'future' | 'history';
export function priceState(
  row: Pick<SupplierPrice, 'effectiveFrom' | 'effectiveTo'>,
  asOf: string,
): PriceState {
  if (row.effectiveFrom > asOf) return 'future';
  return row.effectiveTo !== null && row.effectiveTo <= asOf ? 'history' : 'effective';
}

@Component({
  imports: [MatButtonModule, MatFormFieldModule, MatInputModule, PurchasingPicker],
  templateUrl: './supplier-price-page.html',
  styleUrl: './purchasing.scss',
})
export class SupplierPricePage {
  private readonly auth = inject(AuthSession);
  private readonly api = inject(PurchasingApi);
  private readonly suppliers = inject(SupplierApi);
  private readonly products = inject(ProductApi);
  private readonly dialog = inject(MatDialog);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  readonly canRead = computed(() => hasAll(this.auth.user(), 'prices.view'));
  readonly canCreate = computed(() => hasAll(this.auth.user(), 'prices.manage'));
  readonly canReadSource = computed(
    () => this.canRead() && hasAll(this.auth.user(), 'quotations.manage'),
  );
  readonly canLookupSupplier = computed(() => hasAll(this.auth.user(), 'suppliers.view'));
  readonly canLookupProduct = computed(() => hasAll(this.auth.user(), 'catalog.view'));
  readonly supplier = signal<Reference | null>(null);
  readonly product = signal<Reference | null>(null);
  readonly grid = usePurchasingGrid<PriceRow, PriceQuery>({ page: 1 }, this.canRead, (query) =>
    this.list(query),
  );
  readonly open = signal(false);
  readonly status = signal('');
  readonly accessError = signal('');
  readonly supplierLabel = $localize`Nhà cung cấp`;
  readonly productLabel = $localize`Vật phẩm`;
  readonly date = displayDate;
  readonly decimal = displayDecimal;
  readonly labels: Record<PriceState, string> = {
    effective: $localize`Đang hiệu lực`,
    future: $localize`Chưa đến hiệu lực`,
    history: $localize`Đã hết hiệu lực`,
  };

  constructor() {
    effect(() => {
      if (!this.canReadSource()) {
        untracked(() =>
          this.grid.page.update((page) =>
            page
              ? {
                  ...page,
                  items: page.items.map((row) => ({ ...row, quotationItemId: undefined })),
                }
              : null,
          ),
        );
      }
    });
  }

  state(row: SupplierPrice) {
    return priceState(row, businessDay());
  }

  pick(kind: 'supplier' | 'product', reference: Reference | null) {
    if (kind === 'supplier') {
      this.supplier.set(reference);
      this.grid.filter({ supplierId: reference?.id });
    } else {
      this.product.set(reference);
      this.grid.filter({ productId: reference?.id });
    }
  }

  create() {
    if (this.open() || !this.canCreate()) return;
    this.open.set(true);
    this.accessError.set('');
    this.status.set('');
    this.dialog
      .open<SupplierPriceDialog, PriceDialogData, PriceDialogResult>(SupplierPriceDialog, {
        width: '760px',
        data: {
          supplier: this.canLookupSupplier() ? this.supplier() : null,
          product: this.canLookupProduct() ? this.product() : null,
        },
      })
      .afterClosed()
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe((result) => {
        this.open.set(false);
        if (result?.kind === 'saved') {
          this.status.set($localize`Đã ghi kỳ giá mới.`);
          this.grid.refresh();
        } else if (result) {
          this.grid.page.set(null);
          this.status.set('');
          this.accessError.set(
            $localize`Quyền truy cập đã thay đổi hoặc dữ liệu không còn khả dụng.`,
          );
          refreshAccess(this.auth);
          if (result.kind === 'session') void this.router.navigate(['/login']);
        }
      });
  }

  private list(query: PriceQuery) {
    return this.api.priceList(query).pipe(
      switchMap((page) => {
        const references = [
          ...(this.canLookupSupplier()
            ? [...new Set(page.items.map((row) => row.supplierId))].map((id) => ({
                id,
                kind: 'supplier' as const,
              }))
            : []),
          ...(this.canLookupProduct()
            ? [...new Set(page.items.map((row) => row.productId))].map((id) => ({
                id,
                kind: 'product' as const,
              }))
            : []),
        ];
        return from(references).pipe(
          mergeMap(({ id, kind }) => {
            const reference: Observable<Reference> =
              kind === 'supplier' ? this.suppliers.get(id) : this.products.get(id);
            return reference.pipe(
              map((item) => ({ key: kind + id, label: item.code + ' · ' + item.name })),
              catchError(() => of({ key: kind + id, label: id })),
            );
          }, 5),
          reduce((labels, item) => labels.set(item.key, item.label), new Map<string, string>()),
          map((labels) => ({
            ...page,
            items: page.items.map((row) => ({
              ...row,
              quotationItemId: this.canReadSource() ? row.quotationItemId : undefined,
              supplierLabel: labels.get('supplier' + row.supplierId) ?? row.supplierId,
              productLabel: labels.get('product' + row.productId) ?? row.productId,
            })),
          })),
        );
      }),
    );
  }
}
