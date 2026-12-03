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
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Observable, finalize } from 'rxjs';
import { AuthSession } from '../../../core/auth/auth-session';
import { categoryAccess } from '../categories/category-access';
import { Unit, UnitApi } from './unit-api';

@Component({
  imports: [
    RouterLink,
    ReactiveFormsModule,
    MatButtonModule,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
  ],
  templateUrl: './unit-editor.html',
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
export class UnitEditor {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly api = inject(UnitApi);
  private readonly auth = inject(AuthSession);
  private readonly destroy = inject(DestroyRef);
  private readonly dialog = inject(MatDialog);
  private readonly forms = inject(NonNullableFormBuilder);
  private readonly confirmation = viewChild.required<TemplateRef<unknown>>('confirm');
  private readonly id = this.route.snapshot.paramMap.get('id') ?? '';
  private createIntent?: { code: string; name: string; key: string };
  private deactivateKey?: string;

  readonly isNew = this.route.snapshot.data['mode'] === 'new';
  readonly editing = this.route.snapshot.data['mode'] !== 'detail';
  readonly title = this.isNew
    ? $localize`Thêm đơn vị tính`
    : this.editing
      ? $localize`Chỉnh sửa đơn vị tính`
      : $localize`Chi tiết đơn vị tính`;
  readonly entry = signal<Unit | null>(null);
  readonly newer = signal<Unit | null>(null);
  readonly loading = signal(!this.isNew);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  readonly stale = signal(false);
  readonly canManage = computed(() => categoryAccess(this.auth.user(), 'catalog.manage'));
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

  save() {
    if (this.busy() || this.stale() || !this.canManage()) return;
    this.form.markAllAsTouched();
    const form = this.form.getRawValue();
    const body = { code: form.code.trim(), name: form.name.trim() };
    if (this.form.invalid || !body.code || !body.name) {
      this.error.set($localize`Nhập mã và tên đơn vị tính hợp lệ.`);
      return;
    }

    if (this.isNew) {
      if (this.createIntent?.code !== body.code || this.createIntent.name !== body.name) {
        this.createIntent = { ...body, key: crypto.randomUUID() };
      }
      this.run(this.api.create(body, this.createIntent.key), () => {
        this.createIntent = undefined;
        void this.router.navigate(['/catalog/units'], { state: { unitSaved: true } });
      });
    } else {
      const item = this.entry();
      if (item)
        this.run(this.api.update(item, body), (updated) => {
          this.setEntry(updated);
          this.notice.set($localize`Đã lưu đơn vị tính.`);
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
          this.notice.set($localize`Đã ngừng hoạt động đơn vị tính.`);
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

  private setEntry(item: Unit, keepInputs = false) {
    this.entry.set(item);
    this.newer.set(null);
    this.stale.set(false);
    this.deactivateKey = undefined;
    if (!keepInputs) this.form.reset({ code: item.code, name: item.name });
  }

  private run(request: Observable<Unit>, complete: (item: Unit) => void, pending = this.busy) {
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
      return $localize`Mã đơn vị tính đã được sử dụng.`;
    if (error.status === 409) return $localize`Yêu cầu xung đột với thao tác trước đó.`;
    if (error.status === 412)
      return $localize`Đơn vị tính đã thay đổi. Hãy tải và so sánh phiên bản mới.`;
    if (error.status === 400) return $localize`Kiểm tra mã và tên đơn vị tính.`;
    if (error.status === 403) return $localize`Bạn không có quyền thực hiện thao tác này.`;
    if (error.status === 404) return $localize`Không tìm thấy đơn vị tính.`;
    return $localize`Không hoàn tất được thao tác. Vui lòng thử lại.`;
  }
}
