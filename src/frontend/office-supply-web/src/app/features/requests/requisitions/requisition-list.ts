import { refreshWhenDialogCloses } from '../../../shared/workspace-dialog/workspace-dialog-route';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { ActivatedRoute, Router, RouterLink, RouterOutlet } from '@angular/router';
import {
  BehaviorSubject,
  catchError,
  debounceTime,
  distinctUntilChanged,
  of,
  switchMap,
} from 'rxjs';
import { AuthSession } from '../../../core/auth/auth-session';
import { canViewCycles } from '../cycles/cycle-access';
import { formatVietnamDeadline } from '../cycles/cycle-deadline';
import {
  canEditRequisition,
  canOpenApprovalQueue,
  canWriteRequisition,
} from './requisition-access';
import {
  RequisitionApi,
  RequisitionPage,
  RequisitionQuery,
  RequisitionSummary,
  requisitionError,
  requisitionLabels,
} from './requisition-api';
import { RequisitionOption, RequisitionPicker } from './requisition-picker';

@Component({
  imports: [
    RouterOutlet,
    ReactiveFormsModule,
    RouterLink,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    RequisitionPicker,
  ],
  templateUrl: './requisition-list.html',
  styles: [
    `
      .table-scroll {
        overflow-x: auto;
        margin-block: 1rem;
      }
      th,
      td {
        white-space: nowrap;
      }
    `,
  ],
})
export class RequisitionList {
  private readonly api = inject(RequisitionApi);
  private readonly auth = inject(AuthSession);
  private readonly destroy = inject(DestroyRef);
  private readonly router = inject(Router);
  readonly approvalQueue = inject(ActivatedRoute).snapshot.data['approvalQueue'] === true;
  readonly canCreate = computed(
    () => !this.approvalQueue && canWriteRequisition(this.auth.user(), 'create'),
  );
  readonly canOpenApprovalQueue = computed(() => canOpenApprovalQueue(this.auth.user()));
  readonly canFilterCycle = computed(() => canViewCycles(this.auth.user()));
  readonly initialMine =
    !this.auth
      .user()
      ?.permissions.some(
        ({ permission, scope }) =>
          permission === 'requisitions.view' && (scope === 'All' || scope === 'Department'),
      ) || this.canCreate();
  private readonly query = new BehaviorSubject<RequisitionQuery>({
    page: 1,
    search: '',
    cycleId: '',
    status: '',
    mine: !this.approvalQueue && this.initialMine,
    assignedToMe: this.approvalQueue,
    sort: '-createdAt',
  });
  readonly search = new FormControl('', { nonNullable: true });
  readonly labels = requisitionLabels;
  readonly statuses = Object.entries(requisitionLabels);
  readonly date = (instant: string) => formatVietnamDeadline(instant).slice(0, 10);
  readonly loading = signal(true);
  readonly error = signal('');
  readonly result = signal<RequisitionPage | null>(null);
  readonly selectingCycle = signal(false);
  readonly cycle = signal<RequisitionOption | null>(null);
  readonly cycleSearchLabel = $localize`Tìm kỳ đặt hàng`;

  constructor() {
    refreshWhenDialogCloses(() => this.change({}));
    this.search.valueChanges
      .pipe(debounceTime(300), distinctUntilChanged(), takeUntilDestroyed(this.destroy))
      .subscribe((search) => this.change({ search: search.trim(), page: 1 }));
    this.query
      .pipe(
        switchMap((query) => {
          this.loading.set(true);
          this.error.set('');
          return this.api.list(query).pipe(
            catchError((error: unknown) => {
              if (error instanceof HttpErrorResponse && error.status === 401)
                void this.router.navigateByUrl('/login');
              this.error.set(requisitionError(error));
              return of(null);
            }),
          );
        }),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe((result) => {
        this.result.set(result);
        this.loading.set(false);
      });
  }

  canEdit(draft: RequisitionSummary) {
    return canEditRequisition(this.auth.user(), draft);
  }
  change(patch: Partial<RequisitionQuery>) {
    this.query.next({ ...this.query.value, ...patch });
  }
  chooseCycle(cycle: RequisitionOption | null) {
    this.cycle.set(cycle);
    this.selectingCycle.set(false);
    this.change({ cycleId: cycle?.id ?? '', page: 1 });
  }
}
