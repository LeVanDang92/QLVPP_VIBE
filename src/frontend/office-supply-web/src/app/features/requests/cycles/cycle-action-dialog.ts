import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { Router } from '@angular/router';
import {
  CycleAction,
  CycleApi,
  CycleMutationKey,
  OrderCycle,
  cycleError,
  cycleLabels,
} from './cycle-api';
import { formatVietnamDeadline, fromVietnamFields } from './cycle-deadline';

export const actionLabels: Record<CycleAction, string> = {
  open: $localize`Mở kỳ`,
  close: $localize`Đóng kỳ`,
  reopen: $localize`Mở lại kỳ`,
  'extend-deadline': $localize`Gia hạn`,
};

@Component({
  imports: [
    MatDialogModule,
    MatButtonModule,
    ReactiveFormsModule,
    MatFormFieldModule,
    MatInputModule,
  ],
  templateUrl: './cycle-action-dialog.html',
  styles: [
    `
      mat-form-field {
        display: block;
        width: 100%;
      }
    `,
  ],
})
export class CycleActionDialog {
  private readonly api = inject(CycleApi);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  private readonly dialog = inject<MatDialogRef<CycleActionDialog, OrderCycle>>(MatDialogRef);
  private readonly data = inject<{ cycle: OrderCycle; action: CycleAction }>(MAT_DIALOG_DATA);
  private readonly key = new CycleMutationKey();
  readonly cycle = signal(this.data.cycle);
  readonly latest = signal<OrderCycle | null>(null);
  readonly action = this.data.action;
  readonly title = actionLabels[this.action];
  readonly format = formatVietnamDeadline;
  readonly labels = cycleLabels;
  readonly needsDeadline = this.action === 'reopen' || this.action === 'extend-deadline';
  readonly date = new FormControl('', { nonNullable: true });
  readonly time = new FormControl('', { nonNullable: true });
  readonly reason = new FormControl('', { nonNullable: true });
  readonly busy = signal(false);
  readonly stale = signal(false);
  readonly error = signal('');

  save() {
    if (this.busy() || this.stale()) return;
    const reason = this.reason.value.trim();
    const deadlineAt = this.needsDeadline
      ? fromVietnamFields(this.date.value, this.time.value)
      : undefined;
    if ((this.needsDeadline && (!deadlineAt || !reason)) || reason.length > 1000) {
      this.error.set($localize`Nhập hạn gửi mới hợp lệ và lý do tối đa 1.000 ký tự.`);
      return;
    }
    const body = { ...(reason ? { reason } : {}), ...(deadlineAt ? { deadlineAt } : {}) };
    this.error.set('');
    this.busy.set(true);
    this.dialog.disableClose = true;
    const cycle = this.cycle();
    this.api
      .act(cycle, this.action, body, this.key.for({ version: cycle.version, body }))
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: (updated) => this.dialog.close(updated),
        error: (error: unknown) => {
          this.busy.set(false);
          this.dialog.disableClose = false;
          this.stale.set(error instanceof HttpErrorResponse && error.status === 412);
          this.fail(error);
        },
      });
  }

  compare() {
    if (this.busy()) return;
    this.busy.set(true);
    this.api
      .find(this.cycle().id)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: (latest) => {
          this.latest.set(latest);
          this.busy.set(false);
        },
        error: (error: unknown) => {
          this.busy.set(false);
          this.fail(error);
        },
      });
  }

  useLatest() {
    const latest = this.latest();
    if (!latest || latest.status !== this.cycle().status) return;
    this.cycle.set(latest);
    this.latest.set(null);
    this.stale.set(false);
    this.error.set('');
  }

  private fail(error: unknown) {
    this.error.set(cycleError(error));
    if (error instanceof HttpErrorResponse && error.status === 401) {
      this.dialog.close();
      void this.router.navigateByUrl('/login');
    }
  }
}
