import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { AuthSession } from '../../../core/auth/auth-session';
import { canManageCycles } from './cycle-access';
import { CycleActionDialog, actionLabels } from './cycle-action-dialog';
import { CycleAction, CycleApi, OrderCycle, cycleError, cycleLabels } from './cycle-api';
import { formatVietnamDeadline } from './cycle-deadline';

@Component({
  imports: [MatButtonModule, RouterLink],
  templateUrl: './cycle-detail.html',
})
export class CycleDetail {
  private readonly api = inject(CycleApi);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  private readonly auth = inject(AuthSession);
  private readonly dialog = inject(MatDialog);
  readonly item = signal<OrderCycle | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly labels = cycleLabels;
  readonly format = formatVietnamDeadline;
  readonly canManage = computed(() => canManageCycles(this.auth.user()));
  readonly actions = computed<readonly CycleAction[]>(() => {
    if (!this.canManage()) return [];
    switch (this.item()?.status) {
      case 'Draft':
        return ['open'];
      case 'Open':
        return ['close', 'extend-deadline'];
      case 'Closed':
        return ['reopen'];
      default:
        return [];
    }
  });
  readonly actionLabels = actionLabels;

  constructor() {
    this.load();
  }

  load() {
    const id = this.route.snapshot.paramMap.get('id');
    if (!id || this.loading()) return;
    this.loading.set(true);
    this.error.set('');
    this.api
      .find(id)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: (item) => {
          this.item.set(item);
          this.loading.set(false);
        },
        error: (error: unknown) => {
          this.loading.set(false);
          this.error.set(cycleError(error));
          if (error instanceof HttpErrorResponse && error.status === 401)
            void this.router.navigateByUrl('/login');
        },
      });
  }

  act(action: CycleAction) {
    const cycle = this.item();
    if (!cycle || !this.actions().includes(action)) return;
    this.dialog
      .open<CycleActionDialog, { cycle: OrderCycle; action: CycleAction }, OrderCycle>(
        CycleActionDialog,
        {
          data: { cycle, action },
          width: '32rem',
          maxWidth: '96vw',
        },
      )
      .afterClosed()
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe((updated) => {
        // A replay can return an earlier committed version of the cycle.
        if (updated) this.load();
      });
  }
}
