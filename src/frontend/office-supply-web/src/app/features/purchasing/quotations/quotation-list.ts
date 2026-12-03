import { refreshWhenDialogCloses } from '../../../shared/workspace-dialog/workspace-dialog-route';
import { Component, computed, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { RouterLink, RouterOutlet } from '@angular/router';
import { AuthSession } from '../../../core/auth/auth-session';
import { canReadQuotes, canWriteQuotes, hasAll } from './purchasing-access';
import { PurchasingApi, QuotationStatus, QuotationSummary, QuoteQuery } from './purchasing-api';
import { usePurchasingGrid } from './purchasing-grid';
import { PurchasingPicker } from './purchasing-picker';
import { displayDate } from './purchasing-values';

export const QUOTES_ROUTE = '/purchasing/quotations';
export const quoteStatusLabels: Record<QuotationStatus, string> = {
  Draft: $localize`Bản nháp`,
  Submitted: $localize`Đã gửi duyệt`,
  Accepted: $localize`Đã chấp nhận`,
  Rejected: $localize`Đã từ chối`,
  Cancelled: $localize`Đã hủy`,
};

@Component({
  imports: [
    RouterOutlet,
    RouterLink,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    PurchasingPicker,
  ],
  templateUrl: './quotation-list.html',
  styleUrl: './purchasing.scss',
})
export class QuotationList {
  private readonly auth = inject(AuthSession);
  private readonly api = inject(PurchasingApi);
  readonly canRead = computed(() => canReadQuotes(this.auth.user()));
  readonly canWrite = computed(() => canWriteQuotes(this.auth.user()));
  readonly supplierLookup = computed(() => hasAll(this.auth.user(), 'suppliers.view'));
  readonly productLookup = computed(() => hasAll(this.auth.user(), 'catalog.view'));
  readonly grid = usePurchasingGrid<QuotationSummary, QuoteQuery>(
    { page: 1 },
    this.canRead,
    (query) => this.api.quoteList(query),
  );
  readonly labels = quoteStatusLabels;
  readonly statuses = Object.keys(this.labels) as QuotationStatus[];
  readonly route = QUOTES_ROUTE;
  readonly date = displayDate;
  readonly supplierLabel = $localize`Nhà cung cấp`;
  readonly productLabel = $localize`Vật phẩm`;
  constructor() {
    refreshWhenDialogCloses(() => this.grid.refresh());
  }
  setStatus(value: string) {
    this.grid.filter({ status: this.statuses.find((status) => status === value) });
  }
}
