import { NgTemplateOutlet } from '@angular/common';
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
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog, MatDialogModule } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import {
  Subject,
  catchError,
  debounceTime,
  distinctUntilChanged,
  finalize,
  of,
  switchMap,
} from 'rxjs';
import { AuthSession } from '../../core/auth/auth-session';
import {
  AdministrationApi,
  AdministrationDetail,
  DirectoryPage,
  WarehouseAssignment,
} from './administration-api';

@Component({
  imports: [
    NgTemplateOutlet,
    RouterLink,
    ReactiveFormsModule,
    MatButtonModule,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
  ],
  templateUrl: './user-warehouse-assignments.html',
  styles: [
    `
      .actions {
        display: flex;
        flex-wrap: wrap;
        gap: 0.5rem;
        align-items: center;
      }
      section {
        margin-block: 1rem;
      }
    `,
  ],
})
export class UserWarehouseAssignments {
  private readonly api = inject(AdministrationApi);
  private readonly auth = inject(AuthSession);
  private readonly destroy = inject(DestroyRef);
  private readonly dialog = inject(MatDialog);
  private readonly router = inject(Router);
  private readonly confirmation = viewChild.required<TemplateRef<unknown>>('confirmation');
  private readonly queries = new Subject<{ page: number; search: string }>();
  private query = { page: 1, search: '' };
  private intent?: { payload: string; key: string };
  readonly id = inject(ActivatedRoute).snapshot.paramMap.get('id') ?? '';
  readonly detail = signal<AdministrationDetail | null>(null);
  readonly latest = signal<AdministrationDetail | null>(null);
  readonly selected = signal<readonly WarehouseAssignment[]>([]);
  readonly options = signal<DirectoryPage<WarehouseAssignment> | null>(null);
  readonly optionsLoading = signal(false);
  readonly optionsError = signal('');
  readonly search = new FormControl('', { nonNullable: true });
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly confirming = signal(false);
  readonly stale = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  readonly added = computed(() =>
    this.selected().filter(
      (item) =>
        !this.detail()?.warehouseAssignments?.some((old) => old.warehouseId === item.warehouseId),
    ),
  );
  readonly removed = computed(() =>
    (this.detail()?.warehouseAssignments ?? []).filter(
      (item) => !this.selected().some((selected) => selected.warehouseId === item.warehouseId),
    ),
  );
  readonly changed = computed(() => this.added().length + this.removed().length > 0);

  constructor() {
    this.search.valueChanges
      .pipe(debounceTime(300), distinctUntilChanged(), takeUntilDestroyed(this.destroy))
      .subscribe((search) => {
        this.query = { page: 1, search: search.trim() };
        this.refreshOptions();
      });
    this.queries
      .pipe(
        switchMap(({ page, search }) => {
          this.optionsLoading.set(true);
          this.optionsError.set('');
          return this.api.warehouseOptions(this.id, page, search).pipe(
            catchError((error: unknown) => {
              this.optionsError.set(this.message(error));
              return of(null);
            }),
          );
        }),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe((result) => {
        this.options.set(result);
        this.optionsLoading.set(false);
      });
    this.load();
  }

  load(compare = false) {
    if (this.loading() || this.busy()) return;
    this.loading.set(true);
    this.error.set('');
    this.api
      .detail('users', this.id)
      .pipe(
        finalize(() => this.loading.set(false)),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe({
        next: (detail) => {
          if (!detail.warehouseAssignments) {
            this.detail.set(null);
            this.error.set($localize`Bạn không có quyền quản lý phân công của người dùng này.`);
          } else if (compare) {
            this.latest.set(detail);
          } else {
            this.setDetail(detail);
          }
        },
        error: (error: unknown) => this.error.set(this.message(error)),
      });
  }

  useLatest() {
    const latest = this.latest();
    if (latest) this.setDetail(latest);
  }

  refreshOptions(offset = 0) {
    if (!this.detail()?.isActive) return;
    this.query = { ...this.query, page: this.query.page + offset };
    this.queries.next(this.query);
  }

  has(id: string) {
    return this.selected().some((item) => item.warehouseId === id);
  }

  add(item: WarehouseAssignment) {
    if (this.busy() || this.stale() || this.has(item.warehouseId) || !item.isActive) return;
    this.selected.update((items) => [...items, item]);
  }

  remove(id: string) {
    if (this.busy() || this.stale()) return;
    this.selected.update((items) => items.filter((item) => item.warehouseId !== id));
  }

  cancel() {
    if (this.busy() || this.stale()) return;
    this.selected.set(this.detail()?.warehouseAssignments ?? []);
    this.error.set('');
  }

  confirm() {
    if (
      !this.detail() ||
      this.busy() ||
      this.loading() ||
      this.confirming() ||
      this.stale() ||
      !this.changed()
    )
      return;
    this.confirming.set(true);
    this.dialog
      .open(this.confirmation(), { ariaLabelledBy: 'warehouse-assignment-confirmation' })
      .afterClosed()
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe((confirmed) => {
        this.confirming.set(false);
        if (confirmed === true) this.save();
      });
  }

  private setDetail(detail: AdministrationDetail) {
    this.detail.set(detail);
    this.selected.set(detail.warehouseAssignments ?? []);
    this.latest.set(null);
    this.stale.set(false);
    this.intent = undefined;
    this.error.set('');
    this.refreshOptions();
  }

  private save() {
    const document = this.detail();
    if (!document?.warehouseAssignments || this.busy() || this.stale()) return;
    const ids = this.selected()
      .map((item) => item.warehouseId)
      .sort();
    const payload = JSON.stringify([document.version, ids]);
    if (this.intent?.payload !== payload) this.intent = { payload, key: crypto.randomUUID() };
    this.busy.set(true);
    this.error.set('');
    this.notice.set('');
    this.api
      .replaceWarehouseAssignments(this.id, ids, document.version, this.intent.key)
      .pipe(
        switchMap((result) =>
          this.auth.user()?.userId === this.id
            ? this.auth.refresh().pipe(
                switchMap((user) => {
                  if (!user) void this.router.navigateByUrl('/login');
                  return of(user ? result : null);
                }),
              )
            : of(result),
        ),
        finalize(() => this.busy.set(false)),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe({
        next: (result) => {
          if (!result) return;
          this.setDetail(result);
          this.notice.set($localize`Đã lưu phân công kho.`);
        },
        error: (error: unknown) => {
          this.stale.set(error instanceof HttpErrorResponse && error.status === 412);
          this.error.set(this.message(error));
        },
      });
  }

  private message(error: unknown) {
    if (error instanceof HttpErrorResponse) {
      if (error.status === 401) void this.router.navigateByUrl('/login');
      if (error.status === 403 || error.status === 404)
        return $localize`Không thể truy cập phân công kho của người dùng này.`;
      if (error.status === 412)
        return $localize`Thông tin người dùng đã thay đổi. Hãy tải và so sánh phiên bản mới.`;
      if (error.error?.code === 'INACTIVE_ASSIGNMENT_USER')
        return $localize`Tài khoản đã ngừng hoạt động. Chỉ có thể giữ hoặc gỡ phân công cũ.`;
      if (error.status === 409) return $localize`Yêu cầu xung đột với thao tác trước đó.`;
      if (error.status === 400)
        return $localize`Kiểm tra các kho đã chọn. Kho được thêm phải đang hoạt động.`;
    }
    return $localize`Không thể hoàn tất thao tác. Vui lòng thử lại.`;
  }
}
