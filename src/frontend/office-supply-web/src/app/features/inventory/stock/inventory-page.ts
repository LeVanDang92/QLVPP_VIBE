import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { ActivatedRoute, Router, RouterLink, RouterLinkActive } from '@angular/router';
import {
  BehaviorSubject,
  catchError,
  debounceTime,
  distinctUntilChanged,
  of,
  switchMap,
} from 'rxjs';
import { displayStockQuantity } from '../../catalog/products/stock-quantity';
import { formatVietnamDeadline } from '../../requests/cycles/cycle-deadline';
import {
  BalanceRow,
  InventoryApi,
  InventoryFilters,
  InventoryOption,
  InventoryPage as InventoryPageResult,
  InventoryView,
  MovementRow,
  MovementType,
  OptionKind,
  SourceType,
} from './inventory-api';
import { InventoryPicker } from './inventory-picker';

@Component({
  imports: [
    RouterLink,
    RouterLinkActive,
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    InventoryPicker,
  ],
  templateUrl: './inventory-page.html',
  styleUrl: './inventory-page.scss',
})
export class InventoryPage {
  private readonly api = inject(InventoryApi);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  readonly view: InventoryView =
    inject(ActivatedRoute).snapshot.data['inventoryView'] === 'movement' ? 'movement' : 'balance';
  private readonly queries = new BehaviorSubject<InventoryFilters>({
    page: 1,
    sort: this.view === 'balance' ? 'code' : '-occurredAt',
  });
  readonly search = new FormControl('', { nonNullable: true });
  readonly loading = signal(true);
  readonly error = signal('');
  readonly result = signal<InventoryPageResult<BalanceRow | MovementRow> | null>(null);
  readonly selectedWarehouse = signal<InventoryOption | null>(null);
  readonly selectedProduct = signal<InventoryOption | null>(null);
  readonly choosing = signal<OptionKind | null>(null);
  readonly warehouseSearchLabel = $localize`Tìm kho`;
  readonly productSearchLabel = $localize`Tìm vật phẩm`;
  readonly quantity = displayStockQuantity;
  readonly date = formatVietnamDeadline;
  readonly movementLabels: Record<MovementType, string> = {
    Receipt: $localize`Nhập kho`,
    TransferOut: $localize`Chuyển đi`,
    TransferIn: $localize`Chuyển đến`,
    Issue: $localize`Xuất kho`,
    StocktakeAdjustment: $localize`Điều chỉnh kiểm kê`,
    Reversal: $localize`Đảo biến động`,
  };
  readonly movementTypes = Object.keys(this.movementLabels) as MovementType[];
  readonly sourceLabels: Record<SourceType, string> = {
    GoodsReceipt: $localize`Phiếu nhập kho`,
    StockTransfer: $localize`Phiếu chuyển kho`,
    StockIssue: $localize`Phiếu xuất kho`,
    Stocktake: $localize`Phiếu kiểm kê`,
  };
  readonly pageCount = computed(() => {
    const result = this.result();
    return result ? Math.max(1, Math.ceil(result.totalCount / result.pageSize)) : 1;
  });

  constructor() {
    this.search.valueChanges
      .pipe(debounceTime(300), distinctUntilChanged(), takeUntilDestroyed(this.destroy))
      .subscribe((search) => this.filter({ search: search.trim() }));

    this.queries
      .pipe(
        switchMap((query) => {
          this.loading.set(true);
          this.result.set(null);
          this.error.set('');
          return this.api.list(this.view, query).pipe(
            catchError((error: unknown) => {
              if (error instanceof HttpErrorResponse && error.status === 401)
                void this.router.navigateByUrl('/login');
              this.error.set(this.errorText(error));
              return of(null);
            }),
          );
        }),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe((result) => {
        this.result.set(result);
        this.loading.set(false);
      });
  }

  pickWarehouse(option: InventoryOption | null) {
    this.selectedWarehouse.set(option);
    this.selectedProduct.set(null);
    this.choosing.set(null);
    this.filter({ warehouseId: option?.id, productId: undefined });
  }

  pickProduct(option: InventoryOption | null) {
    this.selectedProduct.set(option);
    this.choosing.set(null);
    this.filter({ productId: option?.id });
  }

  filter(patch: Partial<InventoryFilters>) {
    this.queries.next({ ...this.queries.value, ...patch, page: 1 });
  }

  page(offset: number) {
    this.queries.next({ ...this.queries.value, page: this.queries.value.page + offset });
  }

  isBalance(row: BalanceRow | MovementRow): row is BalanceRow {
    return 'onHand' in row;
  }

  rowKey(row: BalanceRow | MovementRow): string {
    return this.isBalance(row) ? `${row.item.warehouseId}/${row.item.productId}` : row.id;
  }

  private errorText(error: unknown) {
    if (error instanceof HttpErrorResponse && error.status === 403)
      return $localize`Bạn không có quyền tra cứu tồn kho.`;
    if (error instanceof HttpErrorResponse && error.status === 400)
      return $localize`Bộ lọc không hợp lệ. Ngày kết thúc phải sau ngày bắt đầu.`;
    return $localize`Không tải được dữ liệu tồn kho.`;
  }
}
