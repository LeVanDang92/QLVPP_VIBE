import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { CycleMutationKey, OrderCycle, cycleLabels } from '../cycles/cycle-api';
import { formatVietnamDeadline } from '../cycles/cycle-deadline';
import {
  ApprovalDecision,
  Requisition,
  RequisitionAction,
  RequisitionApi,
  requisitionError,
} from './requisition-api';

export interface RequisitionActionDialogData {
  readonly draft: Requisition;
  readonly cycle: OrderCycle | null;
  readonly key: CycleMutationKey;
  readonly action: RequisitionAction;
  readonly resubmission: boolean;
}

export const approvalDecisionLabels: Record<ApprovalDecision, string> = {
  approve: $localize`Phê duyệt`,
  reject: $localize`Từ chối`,
  return: $localize`Trả về chỉnh sửa`,
};

const consequences = {
  submit: $localize`Sau khi gửi, yêu cầu chuyển sang Chờ phê duyệt. Vật phẩm và số lượng sẽ bị khóa trong thời gian chờ.`,
  approve: $localize`Sau khi phê duyệt, danh sách vật phẩm và số lượng tiếp tục được giữ nguyên.`,
  reject: $localize`Yêu cầu sẽ kết thúc ở trạng thái Từ chối. Phòng ban có thể lập yêu cầu mới nếu kỳ còn mở và còn hạn.`,
  return: $localize`Yêu cầu được trả về cho người tạo chỉnh sửa. Vật phẩm và số lượng được giữ nguyên khi trả về.`,
  'edit-returned': $localize`Yêu cầu trở về Bản nháp. Bạn có thể sửa nội dung và gửi duyệt lại khi kỳ còn mở và còn hạn.`,
  cancel: $localize`Sau khi hủy, yêu cầu chỉ còn để tra cứu. Bạn không thể khôi phục yêu cầu này.`,
};

@Component({
  imports: [
    MatDialogModule,
    MatButtonModule,
    ReactiveFormsModule,
    MatFormFieldModule,
    MatInputModule,
  ],
  templateUrl: './requisition-action-dialog.html',
  styles: ['mat-form-field { width: 100%; }'],
})
export class RequisitionActionDialog {
  private readonly api = inject(RequisitionApi);
  private readonly destroy = inject(DestroyRef);
  private readonly dialog =
    inject<MatDialogRef<RequisitionActionDialog, Requisition | 'reload' | 'login'>>(MatDialogRef);
  readonly data = inject<RequisitionActionDialogData>(MAT_DIALOG_DATA);
  readonly reasonRequired =
    this.data.action === 'reject' || this.data.action === 'return' || this.data.action === 'cancel';
  readonly title =
    this.data.action === 'submit'
      ? this.data.resubmission
        ? $localize`Gửi yêu cầu phê duyệt lại`
        : $localize`Gửi yêu cầu phê duyệt`
      : this.data.action === 'edit-returned'
        ? $localize`Chỉnh sửa yêu cầu`
        : this.data.action === 'cancel'
          ? $localize`Hủy yêu cầu`
          : approvalDecisionLabels[this.data.action];
  readonly consequence = consequences[this.data.action];
  readonly confirm =
    this.data.action === 'submit'
      ? this.data.resubmission
        ? $localize`Xác nhận gửi duyệt lại`
        : $localize`Xác nhận gửi duyệt`
      : this.data.action === 'edit-returned'
        ? $localize`Mở bản nháp`
        : this.data.action === 'cancel'
          ? $localize`Xác nhận hủy`
          : $localize`Xác nhận quyết định`;
  readonly reasonLabel =
    this.data.action === 'submit'
      ? $localize`Ghi chú gửi duyệt (không bắt buộc)`
      : this.data.action === 'cancel'
        ? $localize`Lý do hủy`
        : this.reasonRequired
          ? $localize`Lý do (bắt buộc)`
          : $localize`Lý do (không bắt buộc)`;
  readonly reason = new FormControl('', { nonNullable: true });
  readonly busy = signal(false);
  readonly error = signal('');
  readonly format = formatVietnamDeadline;
  readonly cycleLabels = cycleLabels;

  submit() {
    if (this.busy()) return;
    const reason = this.reason.value.trim() || null;
    if ((reason && reason.length > 1000) || (this.reasonRequired && !reason)) {
      this.error.set(
        this.reasonRequired && !reason
          ? $localize`Vui lòng nhập lý do.`
          : $localize`Lý do tối đa 1.000 ký tự.`,
      );
      return;
    }

    const { draft, key, action } = this.data;
    this.busy.set(true);
    this.dialog.disableClose = true;
    this.error.set('');
    const mutationKey = key.for({ id: draft.id, version: draft.version, reason, action });
    const request = this.api.workflow(draft, action, reason, mutationKey);
    request.pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: (item) => this.dialog.close(item),
      error: (error: unknown) => {
        this.busy.set(false);
        this.dialog.disableClose = false;
        if (error instanceof HttpErrorResponse && error.status === 412) {
          this.dialog.close('reload');
        } else if (error instanceof HttpErrorResponse && error.status === 401) {
          this.dialog.close('login');
        } else {
          this.error.set(requisitionError(error));
        }
      },
    });
  }
}
