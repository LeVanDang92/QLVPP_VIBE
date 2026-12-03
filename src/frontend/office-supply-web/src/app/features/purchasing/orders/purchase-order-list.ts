import { refreshWhenDialogCloses } from '../../../shared/workspace-dialog/workspace-dialog-route';
import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { Router, RouterLink, RouterOutlet } from '@angular/router';
import { BehaviorSubject, catchError, debounceTime, map, of, switchMap } from 'rxjs';
import { AuthSession } from '../../../core/auth/auth-session';
import { categoryAccess } from '../../catalog/categories/category-access';
import { canViewWarehouses } from '../../inventory/warehouses/warehouse-access';
import { formatVietnamDeadline } from '../../requests/cycles/cycle-deadline';
import { supplierAccess } from '../../suppliers/supplier-access';
import { Page } from '../quotations/purchasing-api';
import { PurchasingPicker, Reference } from '../quotations/purchasing-picker';
import { displayDate, httpStatus, refreshAccess } from '../quotations/purchasing-values';
import { OrderQuery, OrderStatus, OrderSummary, PurchaseOrderApi } from './purchase-order-api';
import { PurchaseOrderDirectory } from './purchase-order-directory';
import { canReadOrders, canSelectDemand, orderError, orderStates } from './purchase-order-values';

@Component({
  imports: [
    RouterOutlet,
    RouterLink,
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    PurchasingPicker,
  ],
  templateUrl: './purchase-order-list.html',
  styleUrl: '../quotations/purchasing.scss',
})
export class PurchaseOrderList {
  private readonly api = inject(PurchaseOrderApi);
  private readonly directory = inject(PurchaseOrderDirectory);
  private readonly auth = inject(AuthSession);
  private readonly router = inject(Router);
  private readonly query = new BehaviorSubject<OrderQuery>({ page: 1 });
  readonly rows = signal<Page<OrderSummary> | null>(null);
  readonly labels = signal<ReadonlyMap<string, string>>(new Map());
  readonly loading = signal(true);
  readonly error = signal('');
  readonly createAllowed = computed(() => canSelectDemand(this.auth.user()));
  readonly supplierAllowed = computed(() => supplierAccess(this.auth.user(), 'suppliers.view'));
  readonly productAllowed = computed(() => categoryAccess(this.auth.user(), 'catalog.view'));
  readonly warehouseAllowed = computed(() => canViewWarehouses(this.auth.user()));
  readonly states = orderStates;
  readonly stateKeys = Object.keys(orderStates) as OrderStatus[];
  readonly date = displayDate;
  readonly time = formatVietnamDeadline;
  readonly form = new FormGroup({
    search: new FormControl('', { nonNullable: true }),
    status: new FormControl<OrderStatus | ''>('', { nonNullable: true }),
    from: new FormControl('', { nonNullable: true }),
    to: new FormControl('', { nonNullable: true }),
  });
  readonly supplier = signal<Reference | null>(null);
  readonly warehouse = signal<Reference | null>(null);
  readonly product = signal<Reference | null>(null);

  constructor() {
    refreshWhenDialogCloses(() => this.load(this.query.value.page));
    this.form.valueChanges
      .pipe(debounceTime(280), takeUntilDestroyed())
      .subscribe(() => this.load());
    this.query
      .pipe(
        switchMap((query) => {
          this.rows.set(null);
          this.labels.set(new Map());
          this.error.set('');
          this.loading.set(false);
          if (!canReadOrders(this.auth.user())) return of(null);
          if (query.from && query.to && query.from >= query.to) {
            this.error.set($localize`Ngày kết thúc phải sau ngày bắt đầu.`);
            return of(null);
          }
          this.loading.set(true);
          return this.api.list(query).pipe(
            switchMap((page) =>
              this.directory.labels(page.items).pipe(map((labels) => ({ page, labels }))),
            ),
            catchError((error: unknown) => {
              if (httpStatus(error) === 401) void this.router.navigateByUrl('/login');
              if (httpStatus(error) === 403) refreshAccess(this.auth);
              this.error.set(orderError(error));
              return of(null);
            }),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        this.loading.set(false);
        if (!result || !canReadOrders(this.auth.user())) return;
        this.rows.set(result.page);
        this.labels.set(result.labels);
      });
    effect(() => {
      const user = this.auth.user();
      if (!canReadOrders(user))
        untracked(() => {
          this.supplier.set(null);
          this.product.set(null);
          this.warehouse.set(null);
          this.query.next({ page: 1 });
          this.error.set($localize`Bạn không còn quyền xem đơn mua hàng.`);
        });
    });
  }

  select(kind: 'supplier' | 'warehouse' | 'product', value: Reference | null) {
    this[kind].set(value);
    this.load();
  }

  load(page = 1) {
    const { search, ...fields } = this.form.getRawValue();
    this.query.next({
      ...fields,
      page,
      search: search.trim(),
      supplierId: this.supplier()?.id,
      warehouseId: this.warehouse()?.id,
      productId: this.product()?.id,
    });
  }
}
