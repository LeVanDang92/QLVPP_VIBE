import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';
import { Router, RouterLink, RouterOutlet } from '@angular/router';
import { refreshWhenDialogCloses } from '../../../shared/workspace-dialog/workspace-dialog-route';
import { BehaviorSubject, catchError, forkJoin, map, of, switchMap } from 'rxjs';
import { AuthSession } from '../../../core/auth/auth-session';
import { displayStockQuantity } from '../../catalog/products/stock-quantity';
import { canViewInventory } from '../../inventory/stock/inventory-access';
import { formatVietnamDeadline } from '../../requests/cycles/cycle-deadline';
import { PurchaseDemandSelection } from '../orders/purchase-demand-selection';
import { canSelectDemand, purchasable } from '../orders/purchase-order-values';
import { canConsolidate } from './consolidation-access';
import {
  ConsolidationAction,
  ConsolidationActionDialog,
  ConsolidationActionResult,
  reservationQuantity,
} from './consolidation-action-dialog';
import {
  CentralStock,
  ConsolidationApi,
  ConsolidationPage,
  DemandFilters,
  DemandLine,
  FilterKind,
  Reference,
  Reservation,
} from './consolidation-api';
import { ConsolidationPicker } from './consolidation-picker';

interface Selection {
  readonly itemId: string;
  readonly requisitionId: string;
  readonly productId: string;
  readonly historyPage: number;
}

interface DemandDetail {
  readonly demand: DemandLine;
  readonly history: ConsolidationPage<Reservation>;
  readonly stock: CentralStock | null;
}

const initialFilters: DemandFilters = {
  page: 1,
  shortageStatus: 'shortage',
  sort: 'requisitionNumber',
};
const filters = [
  { kind: 'cycle', key: 'cycleId', label: $localize`Kỳ đặt hàng` },
  { kind: 'department', key: 'departmentId', label: $localize`Phòng ban` },
  { kind: 'product', key: 'productId', label: $localize`Vật phẩm` },
] as const;

@Component({
  imports: [
    RouterLink,
    RouterOutlet,
    MatButtonModule,
    MatCheckboxModule,
    MatFormFieldModule,
    MatSelectModule,
    ConsolidationPicker,
  ],
  templateUrl: './consolidation-workspace.html',
  styleUrl: './consolidation-workspace.scss',
})
export class ConsolidationWorkspace {
  private readonly api = inject(ConsolidationApi);
  private readonly dialog = inject(MatDialog);
  private readonly auth = inject(AuthSession);
  private readonly destroy = inject(DestroyRef);
  private readonly router = inject(Router);
  private readonly gridQuery = new BehaviorSubject<DemandFilters>(initialFilters);
  private readonly detailQuery = new BehaviorSubject<Selection | null>(null);
  readonly purchaseSelection = inject(PurchaseDemandSelection);
  readonly maySelect = computed(() => canSelectDemand(this.auth.user()));
  readonly selectedDemandIds = computed(
    () => new Set(this.purchaseSelection.rows().map((entry) => entry.row.requisitionItemId)),
  );
  readonly unavailableSelections = computed(() =>
    this.purchaseSelection.rows().filter((entry) => !entry.available),
  );
  readonly purchasable = purchasable;
  readonly checkingPurchaseSelection = signal(false);
  readonly purchaseSelectionError = signal('');
  private readonly selectionRefresh = new BehaviorSubject(0);
  readonly filters = filters;
  readonly chosen = signal<Partial<Record<FilterKind, Reference>>>({});
  readonly choosing = signal<FilterKind | null>(null);
  readonly grid = signal<ConsolidationPage<DemandLine> | null>(null);
  readonly detail = signal<DemandDetail | null>(null);
  readonly gridLoading = signal(true);
  readonly detailLoading = signal(false);
  readonly gridError = signal('');
  readonly detailError = signal('');
  readonly stockError = signal('');
  readonly notice = signal('');
  readonly accessLost = signal(false);
  readonly actionOpen = signal(false);
  readonly display = displayStockQuantity;
  readonly formatTime = formatVietnamDeadline;
  readonly eligibility: Readonly<Record<string, string>> = {
    DEPARTMENT_INACTIVE: $localize`Phòng ban đã ngừng`,
    PRODUCT_INACTIVE: $localize`Vật phẩm đã ngừng`,
    UNIT_INACTIVE: $localize`Đơn vị đã ngừng`,
    BASE_UNIT_CHANGED: $localize`Đơn vị cơ sở đã thay đổi`,
  };

  constructor() {
    refreshWhenDialogCloses(() => this.refresh());
    this.selectionRefresh
      .pipe(
        switchMap(() => {
          const rows = this.purchaseSelection.rows().map((entry) => entry.row);
          this.checkingPurchaseSelection.set(this.maySelect() && rows.length > 0);
          this.purchaseSelectionError.set('');
          return this.checkingPurchaseSelection()
            ? this.purchaseSelection.verify(rows).pipe(
                catchError((error: unknown) => {
                  if (!this.readAccessError(error))
                    this.purchaseSelectionError.set(
                      $localize`Chưa kiểm tra được dòng đã chọn. Hãy tải lại dữ liệu.`,
                    );
                  return of([]);
                }),
              )
            : of([]);
        }),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe((results) => {
        this.purchaseSelection.apply(results);
        this.checkingPurchaseSelection.set(false);
      });
    this.gridQuery
      .pipe(
        switchMap((query) => {
          this.gridLoading.set(!this.accessLost());
          this.grid.set(null);
          if (this.accessLost()) return of(null);
          this.gridError.set('');
          return this.api.demand(query).pipe(
            catchError((error: unknown) => {
              if (!this.readAccessError(error))
                this.gridError.set($localize`Không tải được nhu cầu. Hãy tải lại dữ liệu.`);
              return of(null);
            }),
          );
        }),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe((page) => {
        if (page && !page.items.length && page.page > 1) {
          const last = Math.max(1, Math.ceil(page.totalCount / page.pageSize));
          if (last < page.page) {
            this.gridPage(last);
            return;
          }
        }
        this.grid.set(this.accessLost() ? null : page);
        this.gridLoading.set(false);
      });

    this.detailQuery
      .pipe(
        switchMap((selected) => {
          this.detail.set(null);
          this.detailError.set('');
          this.stockError.set('');
          this.detailLoading.set(!!selected);
          if (!selected || this.accessLost()) return of(null);
          return forkJoin({
            demand: this.api.demand({
              ...initialFilters,
              shortageStatus: 'all',
              productId: selected.productId,
              requisitionId: selected.requisitionId,
            }),
            history: this.api.history(selected.itemId, selected.historyPage),
            stock: this.readStock(selected.productId),
          }).pipe(
            map(({ demand, history, stock }): DemandDetail | null => {
              const line = demand.items.find((item) => item.requisitionItemId === selected.itemId);
              if (!line) {
                this.detailError.set($localize`Dòng nhu cầu không còn khả dụng.`);
                return null;
              }
              return { demand: line, history, stock };
            }),
            catchError((error: unknown) => {
              if (!this.readAccessError(error))
                this.detailError.set(
                  error instanceof HttpErrorResponse && error.status === 404
                    ? $localize`Dòng nhu cầu không còn khả dụng.`
                    : $localize`Không tải được chi tiết hoặc lịch sử. Hãy tải lại dữ liệu.`,
                );
              return of(null);
            }),
          );
        }),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe((result) => {
        this.detail.set(this.accessLost() ? null : result);
        this.detailLoading.set(false);
      });
  }

  pick(kind: FilterKind, option: Reference | undefined) {
    const filter = filters.find((item) => item.kind === kind);
    if (!filter) return;
    this.chosen.update((current) => ({ ...current, [kind]: option }));
    this.choosing.set(null);
    this.setFilters({ [filter.key]: option?.id });
  }

  setFilters(patch: Partial<DemandFilters>) {
    this.detailQuery.next(null);
    this.gridQuery.next({ ...this.gridQuery.value, ...patch, page: 1 });
  }

  gridPage(page: number) {
    this.gridQuery.next({ ...this.gridQuery.value, page });
  }

  openLine(row: DemandLine) {
    this.detailQuery.next({
      itemId: row.requisitionItemId,
      requisitionId: row.requisitionId,
      productId: row.product.id,
      historyPage: 1,
    });
  }

  historyPage(page: number) {
    const current = this.detailQuery.value;
    if (current) this.detailQuery.next({ ...current, historyPage: page });
  }

  refresh() {
    if (this.accessLost()) return;
    this.gridQuery.next(this.gridQuery.value);
    this.detailQuery.next(this.detailQuery.value);
    this.selectionRefresh.next(0);
  }

  mayReserve(detail: DemandDetail): boolean {
    return (
      canConsolidate(this.auth.user()) &&
      canViewInventory(this.auth.user()) &&
      !detail.demand.reservationEligibilityIssues.length &&
      !!detail.stock &&
      !!reservationQuantity('0.001', detail.demand.shortage, detail.stock.available)
    );
  }

  reserve(detail: DemandDetail) {
    if (detail.stock && this.mayReserve(detail))
      this.openAction({ kind: 'reserve', demand: detail.demand, stock: detail.stock });
  }

  release(detail: DemandDetail, row: Reservation) {
    if (
      row.activeHeld !== '0.000' &&
      row.version &&
      row.requisitionItemId === detail.demand.requisitionItemId
    )
      this.openAction({ kind: 'release', demand: detail.demand, reservation: row });
  }

  deny(status: number) {
    if (status === 401) {
      this.purchaseSelection.clear();
      void this.router.navigateByUrl('/login');
      return;
    }
    if (status === 403) {
      this.purchaseSelection.clear();
      this.accessLost.set(true);
      this.notice.set('');
      this.grid.set(null);
      this.choosing.set(null);
      this.chosen.set({});
      this.detailQuery.next(null);
      this.gridError.set($localize`Bạn không còn quyền điều phối nhu cầu.`);
    } else {
      this.detailQuery.next(null);
      this.notice.set($localize`Bản ghi không còn khả dụng.`);
      this.refresh();
    }
  }

  private readStock(productId: string) {
    if (!canViewInventory(this.auth.user())) {
      this.stockError.set($localize`Bạn không có quyền đọc tồn kho trung tâm.`);
      return of(null);
    }
    return this.api.centralStock(productId).pipe(
      catchError((error: unknown) => {
        if (error instanceof HttpErrorResponse && error.status === 401) this.deny(401);
        this.stockError.set(
          error instanceof HttpErrorResponse && error.status === 403
            ? $localize`Bạn không có quyền đọc tồn kho trung tâm.`
            : $localize`Không tải được tồn kho trung tâm. Hãy tải lại dữ liệu.`,
        );
        return of(null);
      }),
    );
  }

  private readAccessError(error: unknown): boolean {
    if (error instanceof HttpErrorResponse && (error.status === 401 || error.status === 403)) {
      this.deny(error.status);
      return true;
    }
    return false;
  }

  private openAction(data: ConsolidationAction) {
    if (this.actionOpen() || this.accessLost() || !canConsolidate(this.auth.user())) return;
    this.actionOpen.set(true);
    this.notice.set('');
    this.dialog
      .open<ConsolidationActionDialog, ConsolidationAction, ConsolidationActionResult>(
        ConsolidationActionDialog,
        { data, width: '540px', maxWidth: '96vw' },
      )
      .afterClosed()
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe((result) => {
        this.actionOpen.set(false);
        if (!result) return;
        if (result.kind === 'access') {
          this.deny(result.status);
          return;
        }
        if (result.kind === 'saved') {
          this.notice.set(
            data.kind === 'reserve' ? $localize`Đã giữ hàng.` : $localize`Đã nhả giữ hàng.`,
          );
          const current = this.detailQuery.value;
          if (current) this.detailQuery.next({ ...current, historyPage: 1 });
          this.gridQuery.next(this.gridQuery.value);
          this.selectionRefresh.next(0);
          return;
        }
        this.refresh();
      });
  }
}
