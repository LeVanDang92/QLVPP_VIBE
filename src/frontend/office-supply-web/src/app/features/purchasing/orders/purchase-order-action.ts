import { Component, computed, DestroyRef, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { finalize } from 'rxjs';
import { AuthSession } from '../../../core/auth/auth-session';
import { displayDecimal, httpStatus, PostIntent } from '../quotations/purchasing-values';
import { OrderAction, PurchaseOrder, PurchaseOrderApi } from './purchase-order-api';
import {
  canDraftOrders,
  canManageOrders,
  orderError,
  uncertain,
  visibleOrder,
} from './purchase-order-values';

export interface OrderActionData {
  readonly order: PurchaseOrder;
  readonly action: OrderAction['kind'];
}
export type OrderActionResult = 'saved' | 'refresh' | 'denied';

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
    <mat-dialog-content>
      <p>
        <strong>{{ order().number }}</strong>
      </p>
      @if (data.action === 'confirm') {
        <p i18n>
          Xác nhận sẽ tính các phân bổ vào lượng đang mua. Máy chủ sẽ kiểm lại nhu cầu và giá hiện
          hành.
        </p>
        <ul>
          @for (item of order().items; track item.id) {
            <li>
              <span i18n
                >{{ display(item.quantity) }} · {{ item.allocations?.length ?? 0 }} phân bổ</span
              >
              @if (item.lineAmount; as amount) {
                · {{ display(amount) }} VND
              }
            </li>
          }
        </ul>
        @if (order().totalAmount; as total) {
          <p i18n>Tổng tiền đã lưu {{ display(total) }} VND</p>
        }
      } @else {
        @if (order().status === 'Confirmed') {
          <p i18n>
            Hủy sẽ giải phóng lượng đang mua của đơn, giữ lịch sử đã xác nhận và lượng tồn đang giữ.
          </p>
        } @else {
          <p i18n>Nháp sẽ chuyển sang đã hủy. Phần nhu cầu còn thiếu giữ nguyên.</p>
        }
        <mat-form-field appearance="outline">
          <mat-label i18n>Lý do hủy</mat-label>
          <textarea
            matInput
            rows="3"
            [formControl]="reason"
            [readonly]="busy() || retryPending()"
            required
          ></textarea>
        </mat-form-field>
        @if (reason.touched && !validReason()) {
          <p role="alert" i18n>Nhập lý do từ 1 đến 1.000 ký tự sau khi bỏ khoảng trắng hai đầu.</p>
        }
      }
      @if (error()) {
        <p role="alert">{{ error() }}</p>
      }
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      @if (retryPending()) {
        <button mat-button type="button" [disabled]="busy()" (click)="checkState()" i18n>
          Kiểm tra trạng thái
        </button>
      }
      <button mat-button mat-dialog-close type="button" [disabled]="busy() || retryPending()" i18n>
        Đóng
      </button>
      <button mat-flat-button type="button" [disabled]="busy() || blocked()" (click)="submit()">
        {{ retryPending() ? retryLabel : title }}
      </button>
    </mat-dialog-actions>
  `,
})
export class PurchaseOrderAction {
  readonly data = inject<OrderActionData>(MAT_DIALOG_DATA);
  private readonly ref = inject<MatDialogRef<PurchaseOrderAction, OrderActionResult>>(MatDialogRef);
  private readonly api = inject(PurchaseOrderApi);
  private readonly auth = inject(AuthSession);
  private readonly intent = new PostIntent<OrderAction>();
  readonly order = computed(() => visibleOrder(this.data.order, this.auth.user()));
  readonly reason = new FormControl('', { nonNullable: true });
  readonly busy = signal(false);
  readonly retryPending = signal(false);
  readonly blocked = signal(false);
  readonly error = signal('');
  readonly display = displayDecimal;
  readonly title =
    this.data.action === 'confirm' ? $localize`Xác nhận đơn mua` : $localize`Hủy đơn mua`;
  readonly retryLabel = $localize`Thử lại cùng thao tác`;
  private readonly destroy = inject(DestroyRef);

  constructor() {
    effect(() => {
      const user = this.auth.user();
      if (!canManageOrders(user) || (this.data.action === 'confirm' && !canDraftOrders(user)))
        this.ref.close('denied');
    });
  }

  validReason() {
    const length = this.reason.value.trim().length;
    return length > 0 && length <= 1000;
  }

  checkState() {
    this.ref.close('refresh');
  }

  submit() {
    if (this.busy() || this.blocked()) return;
    this.reason.markAsTouched();
    if (this.data.action === 'cancel' && !this.validReason()) return;
    const intent = this.intent.prepare(
      this.data.action === 'confirm'
        ? { kind: 'confirm' }
        : { kind: 'cancel', reason: this.reason.value.trim() },
    );
    this.busy.set(true);
    this.ref.disableClose = true;
    this.error.set('');
    this.api
      .action(this.data.order, intent.body, intent.key)
      .pipe(
        takeUntilDestroyed(this.destroy),
        finalize(() => {
          this.busy.set(false);
          this.ref.disableClose = this.retryPending();
        }),
      )
      .subscribe({
        next: () => this.ref.close('saved'),
        error: (error: unknown) => {
          const status = httpStatus(error);
          if ([401, 403, 404].includes(status)) {
            this.ref.close('denied');
            return;
          }
          if ([412, 428].includes(status)) {
            this.ref.close('refresh');
            return;
          }
          this.retryPending.set(uncertain(error));
          this.blocked.set(status === 409);
          this.error.set(orderError(error, true));
        },
      });
  }
}
