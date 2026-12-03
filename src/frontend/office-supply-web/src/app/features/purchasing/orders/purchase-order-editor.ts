import {
  Component,
  computed,
  DestroyRef,
  effect,
  HostListener,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { FormArray, FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import {
  catchError,
  concatMap,
  finalize,
  from,
  Observable,
  of,
  Subject,
  switchMap,
  tap,
} from 'rxjs';
import { AuthSession } from '../../../core/auth/auth-session';
import { Warehouse, WarehouseApi, WarehousePage } from '../../inventory/warehouses/warehouse-api';
import { canViewWarehouses } from '../../inventory/warehouses/warehouse-access';
import { supplierAccess } from '../../suppliers/supplier-access';
import { DemandLine } from '../consolidation/consolidation-api';
import { canReadQuotes, hasAll } from '../quotations/purchasing-access';
import { PurchasingPicker, Reference } from '../quotations/purchasing-picker';
import {
  decimalValidator,
  displayDecimal,
  httpStatus,
  PostIntent,
  refreshAccess,
} from '../quotations/purchasing-values';
import { PurchaseDemandPicker } from './purchase-demand-picker';
import { PurchaseDemandSelection } from './purchase-demand-selection';
import { purchaseOrderDialogPath } from './purchase-order.routes';
import { OrderInput, PurchaseOrder, PurchaseOrderApi } from './purchase-order-api';
import { PurchaseOrderDirectory } from './purchase-order-directory';
import { PriceSource, PurchaseOrderSource } from './purchase-order-source';
import {
  canDraftOrders,
  canReadOrders,
  canSelectDemand,
  maximumQuantity,
  orderError,
  purchasable,
  quantity,
  uncertain,
  units,
  visibleOrder,
} from './purchase-order-values';

interface DraftGroup {
  readonly id: number;
  readonly supplier: Reference | null;
  readonly expectedDate: FormControl<string>;
  readonly notes: FormControl<string>;
  readonly outcome?:
    | { readonly kind: 'saved'; readonly id: string; readonly number: string }
    | { readonly kind: 'failed' | 'uncertain'; readonly message: string };
}
type DemandForm = FormGroup<{ amount: FormControl<string>; group: FormControl<number> }>;
interface DraftRow {
  readonly id: string;
  readonly productId: string;
  readonly demand?: DemandLine;
  readonly available: boolean;
  readonly form: DemandForm;
}
interface DraftLine {
  readonly productId: string;
  readonly label: string;
  readonly unitId?: string;
  readonly incompatible: boolean;
  readonly amount: bigint;
  readonly rows: readonly DraftRow[];
}

@Component({
  imports: [
    RouterLink,
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    PurchasingPicker,
    PurchaseDemandPicker,
    PurchaseOrderSource,
  ],
  templateUrl: './purchase-order-editor.html',
  styleUrls: ['../quotations/purchasing.scss', './purchase-order-editor.scss'],
})
export class PurchaseOrderEditor {
  private readonly api = inject(PurchaseOrderApi);
  private readonly directory = inject(PurchaseOrderDirectory);
  private readonly warehouses = inject(WarehouseApi);
  private readonly auth = inject(AuthSession);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  private readonly selected = inject(PurchaseDemandSelection);
  private readonly route = inject(ActivatedRoute);
  readonly id = this.route.snapshot.paramMap.get('id');
  readonly orderDialogPath = purchaseOrderDialogPath(this.route);
  private readonly groupsIntents = new Map<number, PostIntent<OrderInput>>();
  private readonly reload = new Subject<void>();
  private readonly checkDemand = new Subject<void>();
  private readonly rowForms = new FormArray<DemandForm>([]);
  private readonly revision = signal(0);
  private groupSequence = 0;
  private editAttempt?: { readonly order: PurchaseOrder; readonly body: OrderInput };
  readonly groups = signal<readonly DraftGroup[]>([this.newGroup()]);
  readonly rows = signal<readonly DraftRow[]>([]);
  private readonly sources = signal<ReadonlyMap<string, PriceSource>>(new Map());
  readonly saved = signal<PurchaseOrder | null>(null);
  readonly labels = signal<ReadonlyMap<string, string>>(new Map());
  readonly comparison = signal<PurchaseOrder | null>(null);
  readonly warehouse = signal<Warehouse | null>(null);
  readonly busy = signal(false);
  readonly loading = signal(true);
  readonly verifying = signal(false);
  readonly demandCheckFailed = signal(false);
  readonly denied = signal(false);
  readonly stale = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  readonly dirty = signal(false);
  readonly comparisonLoading = signal(false);
  readonly editUncertain = signal(false);
  readonly display = displayDecimal;
  readonly supplierAllowed = computed(() => supplierAccess(this.auth.user(), 'suppliers.view'));
  readonly canPickDemand = computed(() => canSelectDemand(this.auth.user()));
  readonly permitted = computed(
    () =>
      !this.denied() &&
      (this.id
        ? canDraftOrders(this.auth.user()) && hasAll(this.auth.user(), 'purchase-orders.view')
        : this.canPickDemand()),
  );
  readonly locked = computed(
    () =>
      this.busy() ||
      this.editUncertain() ||
      this.groups().some((group) => group.outcome?.kind === 'uncertain'),
  );
  readonly editing = computed(
    () =>
      this.permitted() &&
      !this.loading() &&
      !this.stale() &&
      (!this.id || this.saved()?.status === 'Draft'),
  );
  readonly savedCount = computed(
    () => this.groups().filter((group) => group.outcome?.kind === 'saved').length,
  );
  readonly plans = computed(() => {
    this.revision();
    return new Map(this.groups().map((group) => [group.id, this.linesFor(group.id)]));
  });

  constructor() {
    toObservable(this.saved)
      .pipe(
        switchMap((order) => {
          this.labels.set(new Map());
          return order
            ? this.directory.labels(
                [order],
                order.items.map((item) => item.productId),
              )
            : of(new Map<string, string>());
        }),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe((labels) => {
        if (this.permitted()) this.labels.set(labels);
      });
    this.rowForms.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => {
      this.revision.update((value) => value + 1);
      this.dirty.set(true);
    });
    this.reload
      .pipe(
        switchMap(() => {
          this.loading.set(true);
          this.error.set('');
          this.warehouse.set(null);
          if (!this.permitted()) return of(null);
          const fetch: Observable<PurchaseOrder | WarehousePage | null> = this.id
            ? this.api.get(this.id)
            : canViewWarehouses(this.auth.user())
              ? this.warehouses.list({
                  page: 1,
                  sort: 'code',
                  kind: 'central',
                  status: 'active',
                  search: '',
                })
              : of(null);
          return fetch.pipe(
            catchError((error: unknown) => {
              this.handleError(error);
              return of(null);
            }),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((value) => {
        this.loading.set(false);
        if (!this.permitted()) return;
        if (value && 'version' in value) this.loadSaved(visibleOrder(value, this.auth.user()));
        else if (value) {
          const central = value.items.find((row) => row.isActive && row.departmentId === null);
          if (value.totalCount === 1 && central) this.warehouse.set(central);
          else
            this.error.set(
              $localize`Chưa xác định được một kho trung tâm đang hoạt động trong phạm vi đọc.`,
            );
        } else if (!this.id && !this.error()) {
          this.error.set($localize`Cần quyền đọc kho trung tâm để lập đơn mua.`);
        }
      });

    this.checkDemand
      .pipe(
        switchMap(() => {
          this.verifying.set(true);
          const rows = this.rows().flatMap((row) => (row.demand ? [row.demand] : []));
          return this.canPickDemand()
            ? this.selected.verify(rows).pipe(
                catchError((error: unknown) => {
                  this.demandCheckFailed.set(true);
                  this.handleError(error);
                  return of(null);
                }),
              )
            : of(null);
        }),
        takeUntilDestroyed(),
      )
      .subscribe((results) => {
        this.verifying.set(false);
        if (!results || !this.canPickDemand()) return;
        this.demandCheckFailed.set(false);
        const latest = new Map(results.map((entry) => [entry.row.requisitionItemId, entry]));
        this.rows.update((rows) =>
          rows.map((row) => {
            const entry = latest.get(row.id);
            if (!entry) return row;
            if (row.demand?.unitOfMeasure.id !== entry.row.unitOfMeasure.id)
              this.clearProductSources(row.productId);
            return { ...row, demand: entry.row, available: entry.available };
          }),
        );
        this.selected.apply(results);
      });

    effect(() => {
      const allowed = this.permitted();
      const verify = this.canPickDemand();
      const quotes = canReadQuotes(this.auth.user());
      untracked(() => {
        if (!allowed) this.clearPrivateState();
        else if (!verify)
          this.rows.update((rows) => rows.map((row) => ({ ...row, demand: undefined })));
        if (!quotes)
          this.sources.update(
            (old) => new Map([...old].filter(([, source]) => !source.quotationItemId)),
          );
        if (allowed) {
          const user = this.auth.user();
          this.saved.update((order) => (order ? visibleOrder(order, user) : null));
          this.comparison.update((order) => (order ? visibleOrder(order, user) : null));
        }
      });
    });
    if (!this.id && this.canPickDemand()) {
      for (const { row } of this.selected.rows()) this.addDemand(row, true);
      this.dirty.set(false);
      this.refreshDemand();
    }
    this.reload.next();
  }

  retryLoad() {
    this.reload.next();
  }

  refreshDemand() {
    if (!this.locked() && this.canPickDemand()) this.checkDemand.next();
  }

  addGroup() {
    if (!this.id && !this.locked()) {
      this.groups.update((groups) => [...groups, this.newGroup()]);
      this.dirty.set(true);
    }
  }

  selectSupplier(group: DraftGroup, supplier: Reference | null) {
    if (this.locked() || group.outcome?.kind === 'saved' || this.id) return;
    this.error.set('');
    if (
      supplier &&
      this.groups().some((other) => other.id !== group.id && other.supplier?.id === supplier.id)
    ) {
      this.error.set($localize`Nhà cung cấp đã có nhóm VND. Chuyển dòng vào nhóm đó.`);
      return;
    }
    this.groups.update((groups) =>
      groups.map((item) => (item.id === group.id ? { ...item, supplier } : item)),
    );
    this.sources.update(
      (old) => new Map([...old].filter(([key]) => !key.startsWith(group.id + ':'))),
    );
    this.dirty.set(true);
  }

  addDemand(demand: DemandLine, preselected = false) {
    if (!this.canPickDemand() || this.locked() || (!preselected && !purchasable(demand))) return;
    const existing = this.rows().find((row) => row.id === demand.requisitionItemId);
    if (existing) {
      this.rows.update((rows) =>
        rows.map((row) =>
          row === existing ? { ...row, demand, available: purchasable(demand) } : row,
        ),
      );
      return;
    }
    const group = this.groups().find((candidate) => candidate.outcome?.kind !== 'saved');
    if (!group) return;
    this.appendRow(demand.requisitionItemId, demand.product.id, demand.shortage, group.id, demand);
  }

  remove(row: DraftRow) {
    if (this.locked()) return;
    this.rowForms.removeAt(this.rowForms.controls.indexOf(row.form));
    this.rows.update((rows) => rows.filter((current) => current !== row));
  }

  source(group: number, productId: string) {
    return this.sources().get(`${group}:${productId}`);
  }

  setSource(group: number, productId: string, source: PriceSource) {
    if (this.locked() || !this.permitted()) return;
    this.sources.update((old) => new Map(old).set(`${group}:${productId}`, source));
    this.dirty.set(true);
  }

  formattedQuantity(value: bigint) {
    return displayDecimal(quantity(value));
  }

  groupName(id: number) {
    return $localize`Nhóm ${this.groups().findIndex((group) => group.id === id) + 1}`;
  }

  productName(productId: string, demand?: DemandLine) {
    return demand
      ? `${demand.product.code} · ${demand.product.name}`
      : (this.labels().get(productId) ?? productId);
  }

  isSavedGroup(id: number) {
    return this.groups().some((group) => group.id === id && group.outcome?.kind === 'saved');
  }

  submit() {
    if (this.busy() || this.verifying() || this.demandCheckFailed() || !this.editing()) return;
    this.error.set('');
    this.notice.set('');
    if (this.id) {
      const order = this.saved();
      const body = this.body(this.groups()[0]);
      const attempt = this.editAttempt ?? (order && body ? { order, body } : undefined);
      if (!attempt) {
        this.invalidForm();
        return;
      }
      this.busy.set(true);
      this.editAttempt = attempt;
      this.api
        .update(attempt.order, attempt.body)
        .pipe(
          takeUntilDestroyed(this.destroy),
          finalize(() => this.busy.set(false)),
        )
        .subscribe({
          next: () => {
            this.editAttempt = undefined;
            this.editUncertain.set(false);
            this.busy.set(false);
            this.dirty.set(false);
            void this.router.navigate([this.orderDialogPath, attempt.order.id]);
          },
          error: (error: unknown) => {
            if (!uncertain(error)) this.editAttempt = undefined;
            this.editUncertain.set(uncertain(error));
            this.handleError(error);
            if ([412, 428].includes(httpStatus(error))) {
              this.stale.set(true);
              this.loadComparison();
            }
          },
        });
      return;
    }

    const uncertainGroups = this.groups().filter((group) => group.outcome?.kind === 'uncertain');
    const pending = uncertainGroups.length
      ? uncertainGroups
      : this.groups().filter(
          (group) =>
            group.outcome?.kind !== 'saved' && (this.plans().get(group.id)?.length ?? 0) > 0,
        );
    const intents = pending.map((group) => ({ group, body: this.body(group) }));
    if (!pending.length || intents.some(({ body }) => !body)) {
      this.invalidForm();
      return;
    }
    this.busy.set(true);
    from(intents)
      .pipe(
        concatMap(({ group, body }) => {
          if (!this.permitted() || !body) return of(null);
          const tracking = this.groupsIntents.get(group.id) ?? new PostIntent<OrderInput>();
          this.groupsIntents.set(group.id, tracking);
          const frozen = tracking.prepare(body);
          return this.api.create(frozen.body, frozen.key).pipe(
            tap((order) => {
              this.outcome(group.id, { kind: 'saved', id: order.id, number: order.number });
              const ids = body.items.flatMap((item) =>
                item.allocations.map((row) => row.requisitionItemId),
              );
              this.selected.remove(ids);
              tracking.clear();
            }),
            catchError((error: unknown) => {
              this.outcome(group.id, {
                kind: uncertain(error) ? 'uncertain' : 'failed',
                message: orderError(error, true),
              });
              const status = httpStatus(error);
              if (status === 401 || status === 403) this.handleError(error);
              return of(null);
            }),
          );
        }),
        takeUntilDestroyed(this.destroy),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        complete: () => {
          if (this.permitted() && this.savedCount()) {
            this.notice.set(
              $localize`Đã tạo ${this.savedCount()} đơn nháp. Các nhóm đã lưu sẽ không được gửi lại.`,
            );
            if (
              this.groups().every(
                (group) => group.outcome?.kind === 'saved' || !this.plans().get(group.id)?.length,
              )
            )
              this.dirty.set(false);
          }
        },
      });
  }

  loadComparison() {
    if (!this.id || this.comparisonLoading()) return;
    this.comparisonLoading.set(true);
    this.api
      .get(this.id)
      .pipe(
        takeUntilDestroyed(this.destroy),
        finalize(() => this.comparisonLoading.set(false)),
      )
      .subscribe({
        next: (order) => {
          if (this.permitted()) this.comparison.set(visibleOrder(order, this.auth.user()));
        },
        error: (error: unknown) => this.handleError(error),
      });
  }

  useLatest() {
    const order = this.comparison();
    if (order) this.loadSaved(order);
  }

  canLeave() {
    return (
      !this.busy() &&
      (!this.dirty() || window.confirm($localize`Rời trang và bỏ thay đổi chưa lưu?`))
    );
  }
  @HostListener('window:beforeunload', ['$event'])
  warnBeforeLeave(event: BeforeUnloadEvent) {
    if (this.dirty() || this.busy()) {
      event.preventDefault();
      event.returnValue = '';
    }
  }

  mayViewSaved() {
    return canReadOrders(this.auth.user());
  }

  private loadSaved(order: PurchaseOrder) {
    this.saved.set(order);
    this.stale.set(false);
    this.comparison.set(null);
    this.error.set('');
    const group = this.newGroup(
      { id: order.supplierId, code: '', name: order.supplierId },
      order.expectedDate ?? '',
      order.notes ?? '',
    );
    this.groups.set([group]);
    this.rows.set([]);
    this.rowForms.clear({ emitEvent: false });
    const sources = new Map<string, PriceSource>();
    for (const item of order.items) {
      if (item.priceId || item.quotationItemId)
        sources.set(`${group.id}:${item.productId}`, {
          priceId: item.priceId,
          quotationItemId: item.quotationItemId,
          unitPrice: item.unitPrice,
        });
      for (const row of item.allocations ?? [])
        this.appendRow(row.requisitionItemId, item.productId, row.quantity, group.id);
    }
    this.sources.set(sources);
    this.dirty.set(false);
  }

  private newGroup(supplier: Reference | null = null, date = '', notes = ''): DraftGroup {
    return {
      id: ++this.groupSequence,
      supplier,
      expectedDate: new FormControl(date, { nonNullable: true }),
      notes: new FormControl(notes, {
        nonNullable: true,
        validators: [Validators.maxLength(1000)],
      }),
    };
  }

  private appendRow(
    id: string,
    productId: string,
    amount: string,
    group: number,
    demand?: DemandLine,
  ) {
    const form = new FormGroup({
      amount: new FormControl(amount, { nonNullable: true, validators: [decimalValidator(3)] }),
      group: new FormControl(group, { nonNullable: true }),
    });
    this.rowForms.push(form);
    this.rows.update((rows) => [
      ...rows,
      { id, productId, demand, available: !demand || purchasable(demand), form },
    ]);
  }

  private linesFor(group: number): DraftLine[] {
    const grouped = new Map<string, DraftRow[]>();
    for (const row of this.rows().filter(
      (candidate) => candidate.form.controls.group.value === group,
    )) {
      const line = grouped.get(row.productId) ?? [];
      line.push(row);
      grouped.set(row.productId, line);
    }
    return [...grouped].map(([productId, rows]) => {
      const demand = rows.find((row) => row.demand)?.demand;
      const unitId = demand?.unitOfMeasure.id;
      return {
        productId,
        rows,
        unitId,
        label: this.productName(productId, demand),
        incompatible: rows.some((row) => !!row.demand && row.demand.unitOfMeasure.id !== unitId),
        amount: rows.reduce((sum, row) => sum + (units(row.form.controls.amount.value) ?? 0n), 0n),
      };
    });
  }

  private body(group: DraftGroup): OrderInput | null {
    const supplierId = group.supplier?.id;
    const warehouseId = this.saved()?.warehouseId ?? this.warehouse()?.id;
    const lines = this.plans().get(group.id) ?? [];
    if (
      !supplierId ||
      !warehouseId ||
      group.notes.invalid ||
      !lines.length ||
      lines.length > 200 ||
      lines.reduce((sum, line) => sum + line.rows.length, 0) > 1000
    )
      return null;
    const items: OrderInput['items'][number][] = [];
    for (const line of lines) {
      const source = this.source(group.id, line.productId);
      if (
        line.incompatible ||
        line.amount > maximumQuantity ||
        !source ||
        line.rows.some((row) => !this.validRow(row))
      )
        return null;
      items.push({
        productId: line.productId,
        quantity: quantity(line.amount),
        priceId: source.priceId ?? null,
        quotationItemId: source.quotationItemId ?? null,
        allocations: line.rows.map((row) => ({
          requisitionItemId: row.id,
          quantity: quantity(units(row.form.controls.amount.value) ?? 0n),
        })),
      });
    }
    return {
      supplierId,
      warehouseId,
      currency: 'VND',
      expectedDate: group.expectedDate.value || null,
      notes: group.notes.value.trim() || null,
      items,
    };
  }

  validRow(row: DraftRow) {
    const amount = units(row.form.controls.amount.value);
    const cap = row.demand && units(row.demand.shortage);
    return row.available && amount !== null && amount > 0n && (cap == null || amount <= cap);
  }

  private clearProductSources(productId: string) {
    this.sources.update(
      (old) => new Map([...old].filter(([key]) => !key.endsWith(':' + productId))),
    );
  }

  private outcome(id: number, outcome: DraftGroup['outcome']) {
    this.groups.update((groups) =>
      groups.map((group) => (group.id === id ? { ...group, outcome } : group)),
    );
  }

  private invalidForm() {
    this.rowForms.markAllAsTouched();
    this.error.set(
      $localize`Kiểm tra nhà cung cấp, kho, nguồn giá và lượng phân bổ của từng nhóm trước khi lưu.`,
    );
  }

  private handleError(error: unknown) {
    const status = httpStatus(error);
    if (status === 401 || status === 403) this.accessError(status);
    this.error.set(orderError(error, true));
  }

  accessError(status: number) {
    this.denied.set(true);
    this.clearPrivateState();
    refreshAccess(this.auth);
    if (status === 401) void this.router.navigateByUrl('/login');
    else this.error.set($localize`Bạn không còn quyền thực hiện thao tác này.`);
  }

  private clearPrivateState() {
    this.groups.set([]);
    this.rows.set([]);
    this.saved.set(null);
    this.comparison.set(null);
    this.warehouse.set(null);
    this.sources.set(new Map());
    this.groupsIntents.clear();
    this.editAttempt = undefined;
    this.rowForms.clear({ emitEvent: false });
    this.dirty.set(false);
  }
}
