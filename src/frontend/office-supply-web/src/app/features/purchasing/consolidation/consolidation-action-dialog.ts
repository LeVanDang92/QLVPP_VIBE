import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import {
  canonicalStockQuantity,
  displayStockQuantity,
} from '../../catalog/products/stock-quantity';
import { CycleMutationKey } from '../../requests/cycles/cycle-api';
import {
  CentralStock,
  ConsolidationApi,
  DemandLine,
  Reservation,
  ReservationIntent,
} from './consolidation-api';

export type ConsolidationAction =
  | { kind: 'reserve'; demand: DemandLine; stock: CentralStock }
  | { kind: 'release'; demand: DemandLine; reservation: Reservation };

export type ConsolidationActionResult =
  | { kind: 'saved'; reservationId: string; etag: string }
  | { kind: 'reload' }
  | { kind: 'access'; status: number };

export function reservationQuantity(
  input: string,
  shortage: string,
  available: string,
): string | null {
  const canonical = canonicalStockQuantity(input);
  const configuredShortage = canonicalStockQuantity(shortage);
  const configuredAvailable = canonicalStockQuantity(available);
  if (!canonical || !configuredShortage || !configuredAvailable) return null;
  const scaled = BigInt(canonical.replace('.', ''));
  return scaled > 0n &&
    scaled <= BigInt(configuredShortage.replace('.', '')) &&
    scaled <= BigInt(configuredAvailable.replace('.', ''))
    ? canonical
    : null;
}

@Component({
  imports: [
    MatDialogModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    ReactiveFormsModule,
  ],
  templateUrl: './consolidation-action-dialog.html',
  styles: ['mat-form-field { width: 100%; }'],
})
export class ConsolidationActionDialog {
  private readonly api = inject(ConsolidationApi);
  private readonly destroy = inject(DestroyRef);
  private readonly dialog =
    inject<MatDialogRef<ConsolidationActionDialog, ConsolidationActionResult>>(MatDialogRef);
  private readonly keys = new CycleMutationKey();
  readonly data = inject<ConsolidationAction>(MAT_DIALOG_DATA);
  readonly title = this.data.kind === 'reserve' ? $localize`Giữ hàng` : $localize`Nhả giữ hàng`;
  readonly input = new FormControl('', { nonNullable: true });
  readonly display = displayStockQuantity;
  readonly busy = signal(false);
  readonly error = signal('');
  readonly reload = signal(false);
  readonly retry = signal<ReservationIntent | null>(null);

  submit() {
    if (this.busy() || this.reload()) return;
    const retry = this.retry();
    if (retry) {
      this.send(retry);
      return;
    }
    const data = this.data;
    if (data.kind === 'reserve') {
      const quantity = reservationQuantity(
        this.input.value,
        data.demand.shortage,
        data.stock.available,
      );
      if (!quantity) {
        this.error.set(
          $localize`Nhập số lượng dương, tối đa ba chữ số thập phân và trong giới hạn còn thiếu, khả dụng.`,
        );
        return;
      }
      const body = {
        requisitionItemId: data.demand.requisitionItemId,
        warehouseId: data.stock.warehouse.id,
        quantity,
      };
      this.send({ action: 'reserve', body, key: this.keys.for(body) });
    } else {
      const reason = this.input.value.trim();
      if (!reason || reason.length > 1000) {
        this.error.set($localize`Nhập lý do nhả hàng từ 1 đến 1.000 ký tự.`);
        return;
      }
      const { id, version } = data.reservation;
      this.send({
        action: 'release',
        body: { reason },
        reservation: { id, version },
        key: this.keys.for({ id, version, reason }),
      });
    }
  }

  reloadData() {
    this.dialog.close({ kind: 'reload' });
  }

  private send(intent: ReservationIntent) {
    this.busy.set(true);
    this.dialog.disableClose = true;
    this.error.set('');
    this.api
      .mutate(intent)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: (response) => {
          this.dialog.close({
            kind: 'saved',
            reservationId: response.body?.id ?? '',
            etag: response.headers.get('ETag') ?? '',
          });
        },
        error: (error: unknown) => {
          this.busy.set(false);
          this.dialog.disableClose = false;
          const status = error instanceof HttpErrorResponse ? error.status : 0;
          if (status === 401 || status === 403 || status === 404) {
            this.dialog.close({ kind: 'access', status });
            return;
          }
          if (status === 0 || status === 429 || status >= 500) {
            this.retry.set(intent);
            this.error.set(
              $localize`Chưa xác nhận được kết quả. Hãy thử lại cùng yêu cầu để tránh ghi hai lần.`,
            );
            return;
          }
          this.retry.set(null);
          this.reload.set(true);
          this.error.set(mutationError(error, status));
        },
      });
  }
}

function mutationError(error: unknown, status: number): string {
  if (status === 412)
    return $localize`Phiên bản đã đổi. Tải lại và kiểm tra số lượng hiện tại trước khi xác nhận lại.`;
  if (status === 428) return $localize`Thiếu phiên bản bản ghi. Tải lại trước khi thực hiện.`;
  const payload: unknown = error instanceof HttpErrorResponse ? error.error : null;
  const code = payload && typeof payload === 'object' && 'code' in payload ? payload.code : null;
  switch (code) {
    case 'INSUFFICIENT_STOCK':
      return $localize`Tồn khả dụng không đủ. Tải lại và chọn số lượng mới.`;
    case 'ALLOCATION_EXCEEDED':
      return $localize`Số lượng vượt nhu cầu còn thiếu. Tải lại để xem nhu cầu mới.`;
    case 'IDEMPOTENCY_CONFLICT':
      return $localize`Yêu cầu trùng khóa với nội dung khác. Tải lại trước khi xác nhận lệnh mới.`;
    case 'RESERVATION_EXHAUSTED':
      return $localize`Bản ghi đã hết lượng đang giữ. Tải lại lịch sử.`;
    case 'STOCK_RESERVATION_INCONSISTENT':
    case 'DEMAND_COVERAGE_INCONSISTENT':
      return $localize`Số liệu giữ hàng không khớp. Tải lại hoặc liên hệ quản trị.`;
    default:
      return $localize`Không thực hiện được thao tác. Tải lại dữ liệu trước khi thử lệnh mới.`;
  }
}
