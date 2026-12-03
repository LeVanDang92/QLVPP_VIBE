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
import { AuthSession } from '../../../core/auth/auth-session';
import { categoryAccess } from '../categories/category-access';
import { ProductApi, ProductPage, ProductSearch } from './product-api';
import { ProductReference, ProductReferencePicker } from './product-reference-picker';
import { displayStockQuantity } from './stock-quantity';

@Component({
  imports: [
    RouterOutlet,
    ProductReferencePicker,
    RouterLink,
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
  ],
  templateUrl: './product-list.html',
  styles: [
    `
      .pagination {
        display: flex;
        flex-wrap: wrap;
        gap: 1rem;
        align-items: baseline;
      }
      .references {
        display: grid;
        grid-template-columns: repeat(auto-fit, minmax(min(100%, 26rem), 1fr));
        gap: 1rem;
      }
    `,
  ],
})
export class ProductList {
  private readonly api = inject(ProductApi);
  private readonly destroy = inject(DestroyRef);
  private readonly router = inject(Router);
  private readonly auth = inject(AuthSession);
  private readonly queries = new BehaviorSubject<ProductSearch>({
    page: 1,
    sort: 'code',
    search: '',
    status: 'all',
    categoryId: null,
    unitOfMeasureId: null,
  });
  readonly category = signal<ProductReference | null>(null);
  readonly unit = signal<ProductReference | null>(null);
  readonly displayQuantity = displayStockQuantity;
  readonly canManage = computed(() => categoryAccess(this.auth.user(), 'catalog.manage'));
  readonly search = new FormControl('', { nonNullable: true });
  readonly loading = signal(true);
  readonly result = signal<ProductPage | null>(null);
  readonly error = signal('');
  readonly notice = signal(
    this.router.currentNavigation()?.extras.state?.['productSaved'] === true,
  );
  readonly pageCount = computed(() => {
    const result = this.result();
    return result ? Math.max(1, Math.ceil(result.totalCount / result.pageSize)) : 1;
  });

  constructor() {
    refreshWhenDialogCloses((state) => {
      this.notice.set(state['productSaved'] === true);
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
                  ? $localize`Bạn không có quyền xem vật phẩm.`
                  : $localize`Không tải được vật phẩm.`,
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

  filter(status: ProductSearch['status']) {
    this.change({ status, page: 1 });
  }
  filterCategory(value: ProductReference | null) {
    this.category.set(value);
    this.change({ categoryId: value?.id ?? null, page: 1 });
  }
  filterUnit(value: ProductReference | null) {
    this.unit.set(value);
    this.change({ unitOfMeasureId: value?.id ?? null, page: 1 });
  }
  sort(sort: ProductSearch['sort']) {
    this.change({ sort, page: 1 });
  }
  page(offset: number) {
    this.change({ page: this.queries.value.page + offset });
  }
  retry() {
    this.change({});
  }
  private change(patch: Partial<ProductSearch>) {
    this.queries.next({ ...this.queries.value, ...patch });
  }
}
