import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { BehaviorSubject, catchError, combineLatest, map, of, switchMap } from 'rxjs';
import { AuthSession } from '../../../core/auth/auth-session';
import { canReadQuotes, canWriteQuotes, hasAll } from './purchasing-access';
import { PurchasingApi, Quotation, QuotationAction } from './purchasing-api';
import {
  displayDate,
  displayDecimal,
  httpStatus,
  purchasingError,
  refreshAccess,
} from './purchasing-values';
import { actionLabels, ActionResult, QuotationActionDialog } from './quotation-action-dialog';
import { QUOTES_ROUTE, quoteStatusLabels } from './quotation-list';

@Component({
  imports: [MatButtonModule, RouterLink],
  templateUrl: './quotation-detail.html',
  styleUrl: './purchasing.scss',
})
export class QuotationDetail {
  private readonly api = inject(PurchasingApi);
  private readonly auth = inject(AuthSession);
  private readonly router = inject(Router);
  private readonly dialog = inject(MatDialog);
  private readonly destroy = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute);
  private readonly reload = new BehaviorSubject(0);
  readonly quote = signal<Quotation | null>(null);
  readonly previous = signal<{ version: string; status: Quotation['status'] } | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  readonly dialogOpen = signal(false);
  readonly canRead = computed(() => canReadQuotes(this.auth.user()));
  readonly canWrite = computed(() => canWriteQuotes(this.auth.user()));
  readonly canSeePrices = computed(() => hasAll(this.auth.user(), 'prices.view'));
  readonly labels = quoteStatusLabels;
  readonly actions = actionLabels;
  readonly listRoute = QUOTES_ROUTE;
  readonly date = displayDate;
  readonly decimal = displayDecimal;
  readonly time = (value: string) =>
    new Intl.DateTimeFormat('vi-VN', {
      dateStyle: 'short',
      timeStyle: 'short',
      timeZone: 'Asia/Ho_Chi_Minh',
    }).format(new Date(value));

  constructor() {
    combineLatest([
      this.route.paramMap.pipe(map((params) => params.get('id'))),
      toObservable(this.canRead),
      toObservable(this.canSeePrices),
      this.reload,
    ])
      .pipe(
        switchMap(([id, allowed, priceAccess]) => {
          this.quote.set(null);
          this.error.set('');
          this.loading.set(allowed && !!id);
          if (!id || !allowed) {
            this.previous.set(null);
            return of(null);
          }
          return this.api.quote(id).pipe(
            map((item) =>
              priceAccess
                ? item
                : {
                    ...item,
                    items: item.items.map((line) => ({ ...line, unitPrice: undefined })),
                  },
            ),
            catchError((error: unknown) => {
              this.error.set(purchasingError(error));
              this.handleAccess(httpStatus(error));
              return of(null);
            }),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((item) => {
        this.quote.set(item);
        this.loading.set(false);
      });
  }

  refresh() {
    this.reload.next(this.reload.value + 1);
  }

  openAction(quote: Quotation, action: QuotationAction) {
    if (this.dialogOpen() || !this.canWrite()) return;
    this.dialogOpen.set(true);
    const { id, number, version } = quote;
    this.dialog
      .open<
        QuotationActionDialog,
        { quote: Pick<Quotation, 'id' | 'number' | 'version'>; action: QuotationAction },
        ActionResult
      >(QuotationActionDialog, { data: { quote: { id, number, version }, action }, width: '480px' })
      .afterClosed()
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe((result) => {
        this.dialogOpen.set(false);
        if (!result) return;
        this.previous.set(result === 'reload' ? { version, status: quote.status } : null);
        if (result === 'saved') this.notice.set($localize`Đã lưu thay đổi. Đang tải lại báo giá.`);
        if (result === 'denied' || result === 'session') {
          this.quote.set(null);
          this.error.set($localize`Quyền truy cập đã thay đổi. Hãy tải lại báo giá.`);
          this.handleAccess(result === 'denied' ? 403 : 401);
          return;
        }
        this.refresh();
      });
  }
  private handleAccess(status: number) {
    if (status === 401) {
      refreshAccess(this.auth);
      void this.router.navigate(['/login']);
    }
    if (status === 403 || status === 404) refreshAccess(this.auth);
  }
}
