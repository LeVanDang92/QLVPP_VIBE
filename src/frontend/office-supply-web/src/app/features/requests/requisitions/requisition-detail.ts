import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { catchError, map, of, switchMap } from 'rxjs';
import { AuthSession } from '../../../core/auth/auth-session';
import { displayStockQuantity } from '../../catalog/products/stock-quantity';
import { formatVietnamDeadline } from '../cycles/cycle-deadline';
import { canViewCycles } from '../cycles/cycle-access';
import { CycleApi, CycleMutationKey, OrderCycle } from '../cycles/cycle-api';
import {
  canCancelRequisition,
  canDecideRequisition,
  canEditRequisition,
  canEditReturnedRequisition,
  canOpenApprovalQueue,
  canSubmitRequisition,
} from './requisition-access';
import {
  ApprovalDecision,
  Requisition,
  RequisitionAction,
  RequisitionApi,
  requisitionError,
  requisitionLabels,
} from './requisition-api';
import {
  RequisitionActionDialog,
  RequisitionActionDialogData,
  approvalDecisionLabels,
} from './requisition-action-dialog';

@Component({
  imports: [RouterLink, MatButtonModule],
  templateUrl: './requisition-detail.html',
  styles: [
    `
      .table-scroll {
        overflow-x: auto;
      }
      .reason {
        white-space: pre-wrap;
        overflow-wrap: anywhere;
      }
    `,
  ],
})
export class RequisitionDetailPage {
  private readonly api = inject(RequisitionApi);
  private readonly router = inject(Router);
  private readonly id = inject(ActivatedRoute).snapshot.paramMap.get('id') ?? '';
  private readonly destroy = inject(DestroyRef);
  private readonly auth = inject(AuthSession);
  private readonly cycles = inject(CycleApi);
  private readonly dialog = inject(MatDialog);
  private readonly key = new CycleMutationKey();
  private readonly actionOpen = signal(false);
  readonly cycle = signal<OrderCycle | null>(null);
  readonly item = signal<Requisition | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly success = signal('');
  readonly actionError = signal('');
  readonly labels = requisitionLabels;
  readonly quantity = displayStockQuantity;
  readonly date = formatVietnamDeadline;
  readonly latestReturnReason = computed(() => {
    const item = this.item();
    if (!item || (item.status !== 'Returned' && item.status !== 'Draft')) return null;
    return (
      item.approvalHistory.filter((entry) => entry.toStatus === 'Returned').at(-1)?.reason ?? null
    );
  });
  readonly cancellationReason = computed(() => {
    const item = this.item();
    return item?.status === 'Cancelled'
      ? (item.approvalHistory.find((entry) => entry.toStatus === 'Cancelled')?.reason ?? null)
      : null;
  });
  readonly canCancel = computed(() => {
    const item = this.item();
    return !!item && canCancelRequisition(this.auth.user(), item);
  });
  readonly decisions: readonly ApprovalDecision[] = ['approve', 'reject', 'return'];
  readonly decisionLabels = approvalDecisionLabels;
  readonly canOpenApprovalQueue = computed(() => canOpenApprovalQueue(this.auth.user()));
  readonly canDecide = computed(() => {
    const item = this.item();
    return !!item && canDecideRequisition(this.auth.user(), item);
  });
  readonly canEdit = computed(() => {
    const item = this.item();
    return !!item && canEditRequisition(this.auth.user(), item);
  });
  readonly canCorrect = computed(() => {
    const item = this.item();
    return !!item && canEditReturnedRequisition(this.auth.user(), item);
  });
  readonly resubmission = computed(
    () =>
      this.item()?.approvalHistory.some(
        (entry) => entry.fromStatus === 'Returned' && entry.toStatus === 'Draft',
      ) ?? false,
  );
  readonly windowError = computed(() => {
    const cycle = this.cycle();
    if (!cycle) return '';
    if (cycle.status !== 'Open')
      return $localize`Kỳ đặt hàng chưa mở. Bạn có thể tiếp tục khi kỳ được mở lại và còn hạn.`;
    return Date.now() < Date.parse(cycle.deadlineAt)
      ? ''
      : $localize`Kỳ đặt hàng đã hết hạn gửi yêu cầu.`;
  });
  readonly waitingForWindow = computed(() => {
    const item = this.item();
    return (
      !!item &&
      (this.canCorrect() ||
        (this.resubmission() && canSubmitRequisition(this.auth.user(), item))) &&
      !!this.windowError()
    );
  });
  readonly canSubmit = computed(() => {
    const item = this.item();
    const cycle = this.cycle();
    return (
      !!item &&
      canSubmitRequisition(this.auth.user(), item) &&
      (!cycle || (cycle.status === 'Open' && Date.now() < Date.parse(cycle.deadlineAt)))
    );
  });

  constructor() {
    this.load();
  }

  load(openEditor = false) {
    if (this.loading() || !this.id) return;
    this.loading.set(true);
    this.error.set('');
    this.api
      .find(this.id)
      .pipe(
        switchMap((item) =>
          (item.status === 'Returned' || canSubmitRequisition(this.auth.user(), item)) &&
          canViewCycles(this.auth.user())
            ? this.cycles.find(item.cycleId).pipe(
                map((cycle) => ({ item, cycle })),
                catchError(() => of({ item, cycle: null })),
              )
            : of({ item, cycle: null }),
        ),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe({
        next: ({ item, cycle }) => {
          this.item.set(item);
          this.cycle.set(cycle);
          this.loading.set(false);
          if (openEditor && canEditRequisition(this.auth.user(), item))
            void this.router.navigate(['/requests/requisitions', item.id, 'edit']);
        },
        error: (error: unknown) => {
          this.loading.set(false);
          this.error.set(requisitionError(error));
          if (error instanceof HttpErrorResponse && error.status === 401)
            void this.router.navigateByUrl('/login');
        },
      });
  }

  confirmAction(action: RequisitionAction) {
    const draft = this.item();
    const allowed =
      action === 'submit'
        ? this.canSubmit()
        : action === 'edit-returned'
          ? this.canCorrect() && !this.windowError()
          : action === 'cancel'
            ? this.canCancel()
            : this.canDecide();
    if (!draft || this.actionOpen() || !allowed) return;
    this.actionOpen.set(true);
    this.actionError.set('');
    this.dialog
      .open<RequisitionActionDialog, RequisitionActionDialogData, Requisition | 'reload' | 'login'>(
        RequisitionActionDialog,
        {
          data: {
            draft,
            cycle: this.cycle(),
            key: this.key,
            action,
            resubmission: this.resubmission(),
          },
        },
      )
      .afterClosed()
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe((result) => {
        this.actionOpen.set(false);
        if (result === 'login') {
          void this.router.navigateByUrl('/login');
        } else if (result === 'reload') {
          this.actionError.set(
            action === 'submit'
              ? $localize`Yêu cầu đã thay đổi. Hãy kiểm tra nội dung mới trước khi gửi duyệt.`
              : $localize`Yêu cầu đã thay đổi. Hãy kiểm tra nội dung mới trước khi tiếp tục.`,
          );
          this.load();
        } else if (result && action === 'edit-returned') {
          // A replay can contain an old Draft response. Navigate only from the current server state.
          this.load(true);
        } else if (result) {
          this.item.set(result);
          this.success.set(
            action === 'submit'
              ? $localize`Đã gửi yêu cầu phê duyệt thành công.`
              : action === 'cancel'
                ? $localize`Đã hủy yêu cầu.`
                : $localize`Đã lưu quyết định phê duyệt.`,
          );
          this.load();
        }
      });
  }
}
