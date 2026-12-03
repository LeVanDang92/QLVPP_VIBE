import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormArray, FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { map, switchMap } from 'rxjs';
import { AuthSession } from '../../../core/auth/auth-session';
import { displayStockQuantity } from '../../catalog/products/stock-quantity';
import { CycleApi, CycleMutationKey, OrderCycle } from '../cycles/cycle-api';
import { formatVietnamDeadline } from '../cycles/cycle-deadline';
import { canEditRequisition, canViewRequisitions } from './requisition-access';
import {
  Requisition,
  RequisitionApi,
  RequisitionInput,
  requisitionError,
  requisitionLabels,
} from './requisition-api';
import { RequisitionOption, RequisitionPicker } from './requisition-picker';
import { canonicalRequisitionQuantity } from './requisition-quantity';

type LineForm = FormGroup<{
  productId: FormControl<string>;
  productLabel: FormControl<string>;
  unit: FormControl<string>;
  quantity: FormControl<string>;
  reason: FormControl<string>;
  locked: FormControl<boolean>;
}>;

@Component({
  imports: [
    ReactiveFormsModule,
    RouterLink,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    RequisitionPicker,
  ],
  templateUrl: './requisition-editor.html',
  styles: [
    `
      .fields {
        display: grid;
        gap: 0.75rem;
      }
      fieldset {
        border: 1px solid #cbd5e1;
        border-radius: 6px;
        margin: 0;
        min-width: 0;
      }
      .line-controls {
        display: flex;
        flex-wrap: wrap;
        gap: 0.75rem;
        align-items: start;
      }
      mat-form-field {
        flex: 1 1 12rem;
      }
    `,
  ],
})
export class RequisitionEditor {
  private readonly api = inject(RequisitionApi);
  private readonly cycles = inject(CycleApi);
  private readonly auth = inject(AuthSession);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  private readonly key = new CycleMutationKey();
  readonly id = inject(ActivatedRoute).snapshot.paramMap.get('id');
  readonly department = signal('');
  readonly selectedCycle = signal<RequisitionOption | null>(null);
  readonly heldCycle = signal<OrderCycle | null>(null);
  readonly draft = signal<Requisition | null>(null);
  readonly latest = signal<Requisition | null>(null);
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly stale = signal(false);
  readonly error = signal('');
  readonly selectingProduct = signal(false);
  readonly selectingCycle = signal(false);
  readonly labels = requisitionLabels;
  readonly format = formatVietnamDeadline;
  readonly productSearchLabel = $localize`Tìm vật phẩm`;
  readonly cycleSearchLabel = $localize`Tìm kỳ đang mở`;
  readonly lines = new FormArray<LineForm>([]);
  readonly form = new FormGroup({
    notes: new FormControl('', { nonNullable: true, validators: Validators.maxLength(1000) }),
    items: this.lines,
  });
  readonly canEdit = computed(() => {
    if (!this.id) return true;
    const draft = this.draft();
    const cycle = this.heldCycle();
    return (
      !!draft &&
      canEditRequisition(this.auth.user(), draft) &&
      !!cycle &&
      cycle.status === 'Open' &&
      Date.now() < Date.parse(cycle.deadlineAt)
    );
  });

  constructor() {
    this.load();
  }

  canLeave() {
    return (
      !this.form.dirty ||
      window.confirm($localize`Bạn có muốn rời màn hình và bỏ thay đổi chưa lưu?`)
    );
  }

  load(compare = false) {
    if (this.loading()) return;
    this.loading.set(true);
    this.error.set('');
    if (!this.id) {
      this.api
        .department()
        .pipe(takeUntilDestroyed(this.destroy))
        .subscribe({
          next: ({ items }) => {
            this.department.set(
              items.find((item) => item.id === this.auth.user()?.departmentId)?.name ?? '',
            );
            this.loading.set(false);
          },
          error: (error: unknown) => {
            this.loading.set(false);
            this.fail(error);
          },
        });
      return;
    }
    this.api
      .find(this.id)
      .pipe(
        switchMap((draft) =>
          this.cycles.find(draft.cycleId).pipe(map((cycle) => ({ draft, cycle }))),
        ),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe({
        next: ({ draft, cycle }) => {
          this.loading.set(false);
          this.heldCycle.set(cycle);
          if (compare) {
            this.latest.set(draft);
            return;
          }
          this.draft.set(draft);
          this.department.set(draft.departmentName);
          this.lines.clear();
          for (const row of draft.items)
            this.lines.push(
              this.line(
                row.productId,
                `${row.productCode} · ${row.productName}`,
                row.unitName,
                displayStockQuantity(row.quantity),
                row.reason ?? '',
                !row.canChangeLine,
              ),
            );
          this.form.controls.notes.setValue(draft.notes ?? '');
          this.form.markAsPristine();
        },
        error: (error: unknown) => {
          this.loading.set(false);
          this.fail(error);
        },
      });
  }

  chooseCycle(cycle: RequisitionOption) {
    this.selectedCycle.set(cycle);
    this.selectingCycle.set(false);
    this.form.markAsDirty();
  }

  add(option: RequisitionOption) {
    this.lines.push(this.line(option.id, `${option.code} · ${option.name}`, option.detail));
    this.selectingProduct.set(false);
    this.form.markAsDirty();
  }

  remove(index: number) {
    this.lines.removeAt(index);
    this.form.markAsDirty();
  }

  useLatest() {
    const latest = this.latest();
    if (!latest || !canEditRequisition(this.auth.user(), latest)) return;
    this.draft.set(latest);
    this.latest.set(null);
    this.stale.set(false);
    this.error.set('');
  }

  save() {
    if (this.busy() || this.stale() || this.loading() || !this.canEdit()) return;
    this.form.markAllAsTouched();
    const draft = this.draft();
    const cycleId = this.selectedCycle()?.id;
    const departmentId = this.auth.user()?.departmentId;
    const raw = this.form.getRawValue();
    const items = raw.items.flatMap((row) => {
      const quantity = canonicalRequisitionQuantity(row.quantity);
      return quantity
        ? [{ productId: row.productId, quantity, reason: row.reason.trim() || null }]
        : [];
    });
    if (
      this.form.invalid ||
      items.length === 0 ||
      items.length !== raw.items.length ||
      (!draft && (!cycleId || !departmentId))
    ) {
      this.error.set(
        $localize`Chọn kỳ và nhập ít nhất một dòng số lượng dương, tối đa ba chữ số thập phân.`,
      );
      return;
    }
    const body: RequisitionInput = { notes: raw.notes.trim() || null, items };
    const createBody = { ...body, cycleId: cycleId ?? '', departmentId: departmentId ?? '' };
    this.error.set('');
    this.busy.set(true);
    const request = draft
      ? this.api.update(draft, body)
      : this.api.create(createBody, this.key.for(createBody));
    request.pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: (saved) => {
        this.busy.set(false);
        this.form.markAsPristine();
        if (canViewRequisitions(this.auth.user()))
          void this.router.navigate(['/requests/requisitions', saved.id]);
        else void this.router.navigateByUrl('/account');
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.stale.set(error instanceof HttpErrorResponse && error.status === 412);
        this.fail(error);
      },
    });
  }

  private line(
    id: string,
    label: string,
    unit: string,
    quantity = '',
    reason = '',
    locked = false,
  ): LineForm {
    return new FormGroup({
      productId: new FormControl(id, { nonNullable: true }),
      productLabel: new FormControl(label, { nonNullable: true }),
      unit: new FormControl(unit, { nonNullable: true }),
      locked: new FormControl(locked, { nonNullable: true }),
      quantity: new FormControl(
        { value: quantity, disabled: locked },
        { nonNullable: true, validators: Validators.required },
      ),
      reason: new FormControl(
        { value: reason, disabled: locked },
        { nonNullable: true, validators: Validators.maxLength(1000) },
      ),
    });
  }

  private fail(error: unknown) {
    this.error.set(requisitionError(error));
    if (error instanceof HttpErrorResponse && error.status === 401) {
      this.form.markAsPristine();
      void this.router.navigateByUrl('/login');
    }
  }
}
