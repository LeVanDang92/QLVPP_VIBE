import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { AuthSession } from '../../../core/auth/auth-session';
import { canWriteQuotes } from './purchasing-access';
import { PurchasingApi, Quotation, QuotationAction } from './purchasing-api';
import { httpStatus, PostIntent, purchasingError } from './purchasing-values';

export const actionLabels: Record<QuotationAction, string> = {
  submit: $localize`Gửi duyệt`,
  accept: $localize`Chấp nhận`,
  reject: $localize`Từ chối`,
  cancel: $localize`Hủy báo giá`,
};
const descriptions: Record<QuotationAction, string> = {
  submit: $localize`Báo giá sẽ chuyển sang chờ quyết định và không còn chỉnh sửa được.`,
  accept: $localize`Báo giá đã chấp nhận có thể dùng làm nguồn khi tạo giá riêng.`,
  reject: $localize`Báo giá sẽ chuyển sang trạng thái đã từ chối và chỉ còn xem được.`,
  cancel: $localize`Bản nháp sẽ chuyển sang trạng thái đã hủy và chỉ còn xem được.`,
};
export type ActionResult = 'saved' | 'reload' | 'denied' | 'session';

@Component({
  imports: [
    MatDialogModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    ReactiveFormsModule,
  ],
  template: `
    <h2 mat-dialog-title>{{ title }}</h2>
    <form (submit)="$event.preventDefault(); save()">
      <mat-dialog-content>
        <p>
          <strong>{{ data.quote.number }}</strong>
        </p>
        <p>{{ description }}</p>
        @if (error()) {
          <p role="alert">{{ error() }}</p>
        }
        <mat-form-field appearance="outline">
          <mat-label i18n>Lý do</mat-label>
          <textarea
            matInput
            [formControl]="reason"
            rows="3"
            [required]="required"
            maxlength="1000"
            [readonly]="busy() || stale() || uncertain()"
          ></textarea>
          @if (!required) {
            <mat-hint i18n>Không bắt buộc</mat-hint>
          }
        </mat-form-field>
      </mat-dialog-content>
      <mat-dialog-actions align="end">
        <button mat-button type="button" [disabled]="busy()" mat-dialog-close i18n>Đóng</button>
        @if (stale()) {
          <button mat-flat-button type="button" (click)="dialog.close('reload')" i18n>
            Tải và so sánh
          </button>
        } @else {
          <button
            mat-flat-button
            type="submit"
            [disabled]="busy() || (required && !reason.value.trim())"
          >
            @if (uncertain()) {
              <ng-container i18n>Thử lại thao tác</ng-container>
            } @else {
              {{ title }}
            }
          </button>
        }
      </mat-dialog-actions>
    </form>
  `,
  styles: ['mat-form-field { width:100%; }'],
})
export class QuotationActionDialog {
  readonly dialog = inject<MatDialogRef<QuotationActionDialog, ActionResult>>(MatDialogRef);
  readonly data = inject<{
    quote: Pick<Quotation, 'id' | 'number' | 'version'>;
    action: QuotationAction;
  }>(MAT_DIALOG_DATA);
  private readonly destroy = inject(DestroyRef);
  private readonly api = inject(PurchasingApi);
  private readonly auth = inject(AuthSession);
  private readonly intent = new PostIntent<{ reason: string | null }>();
  readonly title = actionLabels[this.data.action];
  readonly description = descriptions[this.data.action];
  readonly required = ['reject', 'cancel'].includes(this.data.action);
  readonly reason = new FormControl('', { nonNullable: true });
  readonly error = signal('');
  readonly busy = signal(false);
  readonly stale = signal(false);
  readonly uncertain = signal(false);

  constructor() {
    this.dialog.disableClose = true;
  }

  save() {
    const reason = this.reason.value.trim() || null;
    if (this.busy() || this.stale() || (this.required && !reason) || (reason?.length ?? 0) > 1000)
      return;
    if (!canWriteQuotes(this.auth.user())) {
      this.dialog.close('denied');
      return;
    }
    const { key, body } = this.intent.prepare({ reason });
    this.busy.set(true);
    this.error.set('');
    const { id, version } = this.data.quote;
    this.api
      .action(id, version, this.data.action, body.reason, key)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: () => this.dialog.close('saved'),
        error: (failure: unknown) => {
          this.busy.set(false);
          const status = httpStatus(failure);
          if (status === 401) {
            this.dialog.close('session');
            return;
          }
          if (status === 403 || status === 404) {
            this.dialog.close('denied');
            return;
          }
          this.stale.set(status === 412 || status === 428);
          this.uncertain.set(status === 0 || status >= 500);
          this.error.set(purchasingError(failure, true));
        },
      });
  }
}
