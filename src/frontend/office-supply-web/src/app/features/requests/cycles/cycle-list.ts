import { refreshWhenDialogCloses } from '../../../shared/workspace-dialog/workspace-dialog-route';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { Router, RouterLink, RouterOutlet } from '@angular/router';
import {
  BehaviorSubject,
  catchError,
  debounceTime,
  distinctUntilChanged,
  of,
  switchMap,
} from 'rxjs';
import { CycleApi, CyclePage, CycleQuery, cycleError, cycleLabels } from './cycle-api';
import { AuthSession } from '../../../core/auth/auth-session';
import { canManageCycles } from './cycle-access';
import { formatVietnamDeadline } from './cycle-deadline';

@Component({
  imports: [
    RouterOutlet,
    RouterLink,
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
  ],
  templateUrl: './cycle-list.html',
  styles: [
    `
      .table-scroll {
        overflow-x: auto;
      }
      th,
      td {
        white-space: nowrap;
      }
    `,
  ],
})
export class CycleList {
  private readonly api = inject(CycleApi);
  private readonly auth = inject(AuthSession);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  private readonly query = new BehaviorSubject<CycleQuery>({
    page: 1,
    sort: '-code',
    search: '',
    status: '',
  });

  readonly search = new FormControl('', { nonNullable: true });
  readonly canManage = computed(() => canManageCycles(this.auth.user()));
  readonly result = signal<CyclePage | null>(null);
  readonly loading = signal(true);
  readonly error = signal('');
  readonly labels = cycleLabels;
  readonly format = formatVietnamDeadline;
  readonly pageCount = computed(() =>
    Math.max(1, Math.ceil((this.result()?.totalCount ?? 0) / (this.result()?.pageSize ?? 25))),
  );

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
              this.error.set(cycleError(error));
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

  change(patch: Partial<CycleQuery>) {
    this.query.next({ ...this.query.value, ...patch });
  }
  inTime(deadline: string) {
    return Date.now() < Date.parse(deadline);
  }
}
