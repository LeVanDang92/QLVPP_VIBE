import { refreshWhenDialogCloses } from '../../../shared/workspace-dialog/workspace-dialog-route';
import { DatePipe } from '@angular/common';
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
import { AuthSession } from '../../../core/auth/auth-session';
import { categoryAccess } from './category-access';
import { CategoryApi, CategoryPage, CategorySearch } from './category-api';

@Component({
  imports: [
    RouterOutlet,
    DatePipe,
    RouterLink,
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
  ],
  templateUrl: './category-list.html',
  styles: [
    `
      .pagination {
        display: flex;
        flex-wrap: wrap;
        gap: 1rem;
        align-items: baseline;
      }
    `,
  ],
})
export class CategoryList {
  private readonly api = inject(CategoryApi);
  private readonly destroy = inject(DestroyRef);
  private readonly router = inject(Router);
  private readonly auth = inject(AuthSession);
  private readonly queries = new BehaviorSubject<CategorySearch>({
    page: 1,
    sort: 'code',
    search: '',
    status: 'all',
  });
  readonly canManage = computed(() => categoryAccess(this.auth.user(), 'catalog.manage'));
  readonly search = new FormControl('', { nonNullable: true });
  readonly loading = signal(true);
  readonly result = signal<CategoryPage | null>(null);
  readonly error = signal('');
  readonly notice = signal(
    this.router.currentNavigation()?.extras.state?.['categorySaved'] === true,
  );
  readonly pageCount = computed(() => {
    const result = this.result();
    return result ? Math.max(1, Math.ceil(result.totalCount / result.pageSize)) : 1;
  });

  constructor() {
    refreshWhenDialogCloses((state) => {
      this.notice.set(state['categorySaved'] === true);
      this.retry();
    });
    this.search.valueChanges
      .pipe(debounceTime(300), distinctUntilChanged(), takeUntilDestroyed(this.destroy))
      .subscribe((search) => this.change({ search: search.trim(), page: 1 }));
    this.queries
      .pipe(
        switchMap((query) => {
          this.loading.set(true);
          this.error.set('');
          return this.api.list(query).pipe(
            catchError((error: unknown) => {
              if (error instanceof HttpErrorResponse && error.status === 401)
                void this.router.navigateByUrl('/login');
              this.error.set(
                error instanceof HttpErrorResponse && error.status === 403
                  ? $localize`Bạn không có quyền xem danh mục.`
                  : $localize`Không tải được danh mục.`,
              );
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

  filter(status: CategorySearch['status']) {
    this.change({ status, page: 1 });
  }
  sort(sort: CategorySearch['sort']) {
    this.change({ sort, page: 1 });
  }
  page(offset: number) {
    this.change({ page: this.queries.value.page + offset });
  }
  retry() {
    this.change({});
  }
  private change(patch: Partial<CategorySearch>) {
    this.queries.next({ ...this.queries.value, ...patch });
  }
}
