import { Component, computed, DestroyRef, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import {
  BehaviorSubject,
  catchError,
  combineLatest,
  finalize,
  map,
  of,
  Subject,
  switchMap,
  takeUntil,
  tap,
} from 'rxjs';
import { AuthSession } from '../../../core/auth/auth-session';
import { formatVietnamDeadline } from '../../requests/cycles/cycle-deadline';
import { canReadQuotes, hasAll } from '../quotations/purchasing-access';
import {
  displayDate,
  displayDecimal,
  httpStatus,
  refreshAccess,
} from '../quotations/purchasing-values';
import { OrderActionData, OrderActionResult, PurchaseOrderAction } from './purchase-order-action';
import { OrderAllocation, PurchaseOrder, PurchaseOrderApi } from './purchase-order-api';
import { PurchaseOrderDirectory } from './purchase-order-directory';
import {
  canExportVendorList,
  saveVendorFile,
  vendorDownloadError,
  vendorFile,
} from './vendor-order-download';
import {
  canDraftOrders,
  canManageOrders,
  canReadOrders,
  orderError,
  orderStates,
  quantity,
  units,
  visibleOrder,
} from './purchase-order-values';

@Component({
  imports: [RouterLink, MatButtonModule],
  templateUrl: './purchase-order-detail.html',
  styleUrl: '../quotations/purchasing.scss',
})
export class PurchaseOrderDetail {
  private readonly api = inject(PurchaseOrderApi);
  private readonly directory = inject(PurchaseOrderDirectory);
  private readonly auth = inject(AuthSession);
  private readonly router = inject(Router);
  private readonly dialog = inject(MatDialog);
  private readonly reload = new BehaviorSubject(0);
  private readonly stopVendorDownload = new Subject<void>();
  readonly order = signal<PurchaseOrder | null>(null);
  readonly labels = signal<ReadonlyMap<string, string>>(new Map());
  readonly loading = signal(true);
  readonly error = signal('');
  readonly notice = signal('');
  readonly activeDialog = signal(false);
  readonly vendorDownloading = signal(false);
  readonly vendorError = signal('');
  readonly vendorAllowed = computed(() => canExportVendorList(this.auth.user(), this.order()));
  readonly states = orderStates;
  readonly date = displayDate;
  readonly display = displayDecimal;
  readonly time = formatVietnamDeadline;
  readonly editAllowed = computed(
    () =>
      canDraftOrders(this.auth.user()) &&
      hasAll(this.auth.user(), 'purchase-orders.view') &&
      this.order()?.status === 'Draft',
  );
  readonly confirmAllowed = computed(() => {
    const order = this.order();
    const user = this.auth.user();
    return (
      order?.status === 'Draft' &&
      canDraftOrders(user) &&
      (canReadQuotes(user) || order.items.every((item) => item.priceId && !item.quotationItemId))
    );
  });
  readonly cancelAllowed = computed(() => {
    const order = this.order();
    return (
      !!order &&
      canManageOrders(this.auth.user()) &&
      (order.status === 'Draft' ||
        (order.status === 'Confirmed' &&
          !order.items.some((item) =>
            item.allocations?.some((row) => (units(row.receivedQuantity) ?? 0n) > 0n),
          )))
    );
  });

  constructor() {
    combineLatest([inject(ActivatedRoute).paramMap, this.reload])
      .pipe(
        switchMap(([route]) => {
          this.cancelVendorDownload();
          this.vendorError.set('');
          this.order.set(null);
          this.labels.set(new Map());
          this.loading.set(false);
          this.error.set('');
          const id = route.get('id');
          if (!id || !canReadOrders(this.auth.user())) return of(null);
          this.loading.set(true);
          return this.api.get(id).pipe(
            switchMap((order) =>
              this.directory
                .labels(
                  [order],
                  order.items.map((item) => item.productId),
                )
                .pipe(map((labels) => ({ order, labels }))),
            ),
            catchError((error: unknown) => {
              if (httpStatus(error) === 401) void this.router.navigateByUrl('/login');
              if (httpStatus(error) === 403) refreshAccess(this.auth);
              this.error.set(orderError(error));
              return of(null);
            }),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        this.loading.set(false);
        if (!result || !canReadOrders(this.auth.user())) return;
        this.labels.set(result.labels);
        this.order.set(visibleOrder(result.order, this.auth.user()));
      });
    effect(() => {
      const user = this.auth.user();
      untracked(() => {
        if (!canExportVendorList(user, this.order())) this.cancelVendorDownload();
        if (!canReadOrders(user)) {
          this.reload.next(0);
          this.notice.set('');
          this.error.set($localize`Bạn không còn quyền xem đơn mua hàng.`);
        } else {
          const order = this.order();
          if (order) this.order.set(visibleOrder(order, user));
        }
      });
    });
  }

  refresh() {
    this.reload.next(0);
  }

  downloadVendorList() {
    const order = this.order();
    if (!order || !this.vendorAllowed() || this.vendorDownloading()) return;
    this.vendorError.set('');
    this.vendorDownloading.set(true);
    this.api
      .vendorList(order.id)
      .pipe(
        catchError((error: unknown) => {
          const status = httpStatus(error);
          if (status === 401) void this.router.navigateByUrl('/login');
          if (status === 403) refreshAccess(this.auth);
          return vendorDownloadError(error).pipe(
            tap((message) => this.vendorError.set(message)),
            map(() => null),
          );
        }),
        takeUntil(this.stopVendorDownload),
        takeUntilDestroyed(this.destroy),
        finalize(() => this.vendorDownloading.set(false)),
      )
      .subscribe((response) => {
        if (!response || !this.vendorAllowed() || this.order()?.id !== order.id) return;
        const file = vendorFile(response);
        if (file) saveVendorFile(file.content, file.filename);
        else this.vendorError.set($localize`Máy chủ không trả tệp CSV hợp lệ. Hãy thử lại.`);
      });
  }

  cancelVendorDownload() {
    this.stopVendorDownload.next();
  }

  outstanding(row: OrderAllocation): string {
    const total = units(row.quantity);
    const received = units(row.receivedQuantity);
    const cancelled = units(row.cancelledQuantity);
    return total === null || received === null || cancelled === null || total < received + cancelled
      ? '—'
      : displayDecimal(quantity(total - received - cancelled));
  }

  act(action: OrderActionData['action']) {
    const order = this.order();
    if (
      !order ||
      this.activeDialog() ||
      !(action === 'confirm' ? this.confirmAllowed() : this.cancelAllowed())
    )
      return;
    this.activeDialog.set(true);
    this.notice.set('');
    this.dialog
      .open<PurchaseOrderAction, OrderActionData, OrderActionResult>(PurchaseOrderAction, {
        data: { order, action },
        width: '560px',
        maxWidth: '96vw',
      })
      .afterClosed()
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe((result) => {
        this.activeDialog.set(false);
        if (!result) return;
        if (result === 'saved')
          this.notice.set(
            action === 'confirm' ? $localize`Đã xác nhận đơn mua.` : $localize`Đã hủy đơn mua.`,
          );
        if (result === 'refresh')
          this.notice.set($localize`Đang tải trạng thái mới. Hãy so sánh trước khi thao tác lại.`);
        if (result === 'denied') refreshAccess(this.auth);
        this.refresh();
      });
  }

  private readonly destroy = inject(DestroyRef);
}
