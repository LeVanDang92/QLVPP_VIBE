import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  DestroyRef,
  TemplateRef,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog, MatDialogModule } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Observable, finalize } from 'rxjs';
import { AuthSession } from '../../../core/auth/auth-session';
import { canManageWarehouses } from './warehouse-access';
import { Warehouse, WarehouseApi, WarehouseInput } from './warehouse-api';
import { WarehouseDepartmentPicker } from './warehouse-department-picker';

@Component({
  imports: [
    RouterLink,
    ReactiveFormsModule,
    MatButtonModule,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    WarehouseDepartmentPicker,
  ],
  templateUrl: './warehouse-editor.html',
  styles: [
    `
      form {
        display: grid;
        gap: 0.75rem;
        max-width: 36rem;
      }
      .actions {
        display: flex;
        flex-wrap: wrap;
        gap: 0.75rem;
      }
    `,
  ],
})
export class WarehouseEditor {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly api = inject(WarehouseApi);
  private readonly auth = inject(AuthSession);
  private readonly destroy = inject(DestroyRef);
  private readonly dialog = inject(MatDialog);
  private readonly forms = inject(NonNullableFormBuilder);
  private readonly confirmation = viewChild.required<TemplateRef<unknown>>('confirm');
  private readonly id = this.route.snapshot.paramMap.get('id') ?? '';
  private createIntent?: { payload: string; key: string };
  private deactivateKey?: string;

  readonly isNew = this.route.snapshot.data['mode'] === 'new';
  readonly editing = this.route.snapshot.data['mode'] !== 'detail';
  readonly title = this.isNew
    ? $localize`Thêm kho`
    : this.editing
      ? $localize`Chỉnh sửa kho`
      : $localize`Chi tiết kho`;
  readonly entry = signal<Warehouse | null>(null);
  readonly newer = signal<Warehouse | null>(null);
  readonly loading = signal(!this.isNew);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  readonly stale = signal(false);
  readonly canManage = computed(() =>
    this.isNew
      ? canManageWarehouses(this.auth.user())
      : !!this.entry() && canManageWarehouses(this.auth.user(), this.entry()?.departmentId),
  );
  readonly canCreateCentral = computed(() => canManageWarehouses(this.auth.user(), null));
  readonly kind = signal<'central' | 'departmental'>(
    this.canCreateCentral() ? 'central' : 'departmental',
  );
  readonly department = signal<{ id: string; name: string } | null>(null);
  readonly form = this.forms.group({
    code: ['', [Validators.required, Validators.maxLength(50)]],
    name: ['', [Validators.required, Validators.maxLength(200)]],
  });

  constructor() {
    if (!this.isNew) this.load();
  }

  load() {
    this.run(this.api.get(this.id), (item) => this.setEntry(item), this.loading);
  }

  selectKind(kind: 'central' | 'departmental') {
    this.kind.set(kind);
    this.department.set(null);
  }

  save() {
    if (this.busy() || this.stale() || !this.canManage()) return;
    this.form.markAllAsTouched();
    const form = this.form.getRawValue();
    const body: WarehouseInput = {
      code: form.code.trim(),
      name: form.name.trim(),
    };
    if (this.form.invalid || !body.code || !body.name) {
      this.error.set($localize`Kiểm tra mã kho và tên kho.`);
      return;
    }

    if (this.isNew) {
      const departmentId = this.kind() === 'departmental' ? this.department()?.id : null;
      if (departmentId === undefined) {
        this.error.set($localize`Chọn phòng ban đang hoạt động cho kho.`);
        return;
      }
      const request = { ...body, departmentId };
      const payload = JSON.stringify(request);
      if (this.createIntent?.payload !== payload) {
        this.createIntent = { payload, key: crypto.randomUUID() };
      }
      this.run(this.api.create(request, this.createIntent.key), () => {
        this.createIntent = undefined;
        void this.router.navigate(['/inventory/warehouses'], { state: { warehouseSaved: true } });
      });
    } else {
      const item = this.entry();
      if (item)
        this.run(this.api.update(item, body), (updated) => {
          this.setEntry(updated);
          this.notice.set($localize`Đã lưu kho.`);
        });
    }
  }

  confirmDeactivate() {
    if (this.busy() || this.stale() || !this.canManage()) return;
    this.dialog
      .open(this.confirmation(), { ariaLabelledBy: 'deactivate-title' })
      .afterClosed()
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe((confirmed) => {
        const item = this.entry();
        if (confirmed !== true || !item?.isActive || this.busy()) return;
        this.deactivateKey ??= crypto.randomUUID();
        this.run(this.api.deactivate(item, this.deactivateKey), (updated) => {
          this.setEntry(updated);
          this.notice.set($localize`Đã ngừng hoạt động kho.`);
        });
      });
  }

  compare() {
    this.run(this.api.get(this.id), (item) => this.newer.set(item));
  }

  useLatest(keepInputs: boolean) {
    const item = this.newer();
    if (!item) return;
    this.setEntry(item, keepInputs);
    this.error.set('');
  }

  private setEntry(item: Warehouse, keepInputs = false) {
    this.entry.set(item);
    this.newer.set(null);
    this.stale.set(false);
    this.deactivateKey = undefined;
    if (!keepInputs)
      this.form.reset({
        code: item.code,
        name: item.name,
      });
  }

  private run(
    request: Observable<Warehouse>,
    complete: (item: Warehouse) => void,
    pending = this.busy,
  ) {
    this.error.set('');
    this.notice.set('');
    pending.set(true);
    request
      .pipe(
        finalize(() => pending.set(false)),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe({
        next: complete,
        error: (error: unknown) => {
          if (error instanceof HttpErrorResponse) {
            if (error.status === 401) void this.router.navigateByUrl('/login');
            if (error.status === 412) this.stale.set(true);
            this.error.set(this.message(error));
          } else {
            this.error.set($localize`Không hoàn tất được thao tác. Vui lòng thử lại.`);
          }
        },
      });
  }

  private message(error: HttpErrorResponse) {
    if (error.status === 409 && error.error?.code === 'DUPLICATE_VALUE')
      return $localize`Mã kho đã được sử dụng.`;
    if (error.status === 409 && error.error?.code === 'CENTRAL_WAREHOUSE_ALREADY_ACTIVE')
      return $localize`Đã có kho trung tâm đang hoạt động.`;
    if (error.status === 409 && error.error?.code === 'DEPARTMENT_WAREHOUSE_ALREADY_ACTIVE')
      return $localize`Phòng ban này đã có kho đang hoạt động.`;
    if (error.status === 409) return $localize`Yêu cầu xung đột với thao tác trước đó.`;
    if (error.status === 412) return $localize`Kho đã thay đổi. Hãy tải và so sánh phiên bản mới.`;
    if (error.status === 400 && error.error?.code === 'INVALID_WAREHOUSE_DEPARTMENT')
      return $localize`Chọn phòng ban đang hoạt động cho kho.`;
    if (error.status === 400) return $localize`Kiểm tra mã kho và tên kho.`;
    if (error.status === 403) return $localize`Bạn không có quyền thực hiện thao tác này.`;
    if (error.status === 404) return $localize`Không tìm thấy kho.`;
    return $localize`Không hoàn tất được thao tác. Vui lòng thử lại.`;
  }
}
