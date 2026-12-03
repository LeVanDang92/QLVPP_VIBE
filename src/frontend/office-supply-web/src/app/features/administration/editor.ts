import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal, TemplateRef, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatDialog, MatDialogModule } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Observable, Subject, catchError, finalize, map, of, startWith, switchMap } from 'rxjs';
import {
  AdministrationApi,
  AdministrationDetail,
  DepartmentManagers,
  DirectoryItem,
  EditableDirectory,
  Grant,
  Scope,
  scopes,
} from './administration-api';
import { directories } from './directories';

@Component({
  imports: [
    MatButtonModule,
    MatCheckboxModule,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    ReactiveFormsModule,
    RouterLink,
  ],
  templateUrl: './editor.html',
  styles: [
    `
      form,
      fieldset {
        display: grid;
        gap: 0.75rem;
        max-width: 44rem;
      }
      .actions,
      .options {
        display: flex;
        flex-wrap: wrap;
        gap: 0.5rem;
        align-items: baseline;
      }
      fieldset {
        margin-block: 1rem;
        border: 1px solid #b5c4c1;
      }
    `,
  ],
})
export class Editor {
  private readonly api = inject(AdministrationApi);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  private readonly dialog = inject(MatDialog);
  private readonly deactivateConfirmation =
    viewChild.required<TemplateRef<unknown>>('deactivateConfirmation');
  private readonly forms = inject(NonNullableFormBuilder);
  private readonly searches = new Subject<string>();
  private readonly keys = new Map<string, string>();
  private readonly labels = new Map<string, string>();
  readonly managers = this.route.snapshot.data['managers'] === true;
  readonly directory = this.managers
    ? 'departments'
    : (this.route.snapshot.paramMap.get('directory') ??
      this.route.parent?.parent?.snapshot.paramMap.get('directory') ??
      null);
  readonly id = this.route.snapshot.paramMap.get('id') ?? 'new';
  readonly creating = this.id === 'new';
  readonly label =
    directories.find((entry) => entry.key === this.directory)?.label ?? $localize`Quản trị`;
  readonly scopes = scopes;
  readonly busy = signal(false);
  readonly loading = signal(true);
  readonly error = signal('');
  readonly stale = signal(false);
  readonly lookupError = signal('');
  readonly notice = signal('');
  readonly detail = signal<AdministrationDetail | null>(null);
  readonly managerVersion = signal('');
  readonly selections = signal<readonly string[]>([]);
  readonly grants = signal<readonly Grant[]>([]);
  readonly options = signal<readonly DirectoryItem[]>([]);
  readonly lookupSearch = this.forms.control('');
  readonly lookupMode = signal<'employees' | 'roles'>('employees');
  readonly form = this.forms.group({
    name: '',
    code: '',
    email: '',
    initialPassword: '',
    departmentId: '',
    employeeId: '',
  });

  constructor() {
    const directory = this.editableDirectory();
    if (!directory || (this.managers && this.creating)) {
      this.loading.set(false);
      this.error.set($localize`Không tìm thấy mục quản trị.`);
      return;
    }
    this.form.valueChanges
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe(() => this.keys.delete('save'));
    this.searches
      .pipe(
        startWith(''),
        switchMap((search) =>
          this.lookup(directory, search).pipe(
            catchError(() => {
              this.lookupError.set($localize`Không thể tải danh sách lựa chọn.`);
              return of([]);
            }),
          ),
        ),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe((options) => {
        for (const option of options) this.labels.set(option.id, option.name);
        this.options.set(options);
      });

    this.refreshDetail();
  }

  refreshDetail() {
    const directory = this.editableDirectory();
    if (!directory) return;
    this.keys.clear();
    if (this.managers) {
      this.run(
        this.api.managers(this.id),
        (result) => {
          this.managerVersion.set(result.version);
          this.selections.set(result.managerUserIds);
        },
        this.loading,
      );
    } else if (!this.creating) {
      this.run(
        this.api.detail(directory, this.id),
        (result) => this.setDetail(result),
        this.loading,
      );
    } else {
      this.loading.set(false);
    }
  }

  scopeLabel(scope: Scope) {
    return {
      Own: $localize`Của mình`,
      Department: $localize`Phòng ban`,
      Assigned: $localize`Được phân công`,
      All: $localize`Toàn bộ`,
    }[scope];
  }

  search() {
    this.lookupError.set('');
    this.searches.next(this.lookupSearch.value.trim());
  }

  selectedLabel(id: string) {
    return this.labels.get(id) ?? id;
  }

  optionsInclude(id: string) {
    return this.options().some((item) => item.id === id);
  }

  toggle(id: string, checked: boolean) {
    this.keys.delete('roles');
    this.selections.update((ids) =>
      checked ? [...new Set([...ids, id])] : ids.filter((value) => value !== id),
    );
  }

  hasGrant(permission: string, scope: Scope) {
    return this.grants().some((grant) => grant.permission === permission && grant.scope === scope);
  }

  toggleGrant(permission: string, scope: Scope, checked: boolean) {
    this.grants.update((grants) =>
      checked
        ? [...grants, { permission, scope }]
        : grants.filter((grant) => grant.permission !== permission || grant.scope !== scope),
    );
  }

  save() {
    const directory = this.editableDirectory();
    if (!directory || this.busy() || this.form.invalid) return;
    const data = this.form.getRawValue();
    const name = data.name.trim();
    const code = data.code.trim();
    const email = data.email.trim();
    const body =
      directory === 'roles'
        ? { name }
        : directory === 'departments'
          ? { code, name }
          : directory === 'employees'
            ? { code, name, email, departmentId: data.departmentId }
            : {
                name,
                email,
                employeeId: data.employeeId || null,
                ...(this.creating ? { initialPassword: data.initialPassword } : {}),
              };
    const path = this.creating ? directory : `${directory}/${this.id}`;
    this.run(
      this.api.save<AdministrationDetail>(
        this.creating ? 'POST' : 'PUT',
        path,
        body,
        this.detail()?.version,
        this.creating ? this.key('save') : undefined,
      ),
      (result) => {
        this.keys.delete('save');
        this.setDetail(result);
        this.notice.set($localize`Đã lưu thay đổi.`);
        if (this.creating) void this.router.navigate(['/administration', directory]);
      },
    );
  }

  saveRoles() {
    const record = this.detail();
    if (!record || this.busy()) return;
    this.run(
      this.api.save<AdministrationDetail>(
        'POST',
        `users/${this.id}/roles`,
        { roleIds: this.selections() },
        record.version,
        this.key('roles'),
      ),
      (result) => {
        this.keys.delete('roles');
        this.setDetail(result);
        this.notice.set($localize`Đã cập nhật vai trò.`);
      },
    );
  }

  savePermissions() {
    const record = this.detail();
    if (!record || this.busy()) return;
    this.run(
      this.api.save<AdministrationDetail>(
        'PUT',
        `roles/${this.id}/permissions`,
        { grants: this.grants() },
        record.version,
      ),
      (result) => {
        this.setDetail(result);
        this.notice.set($localize`Đã cập nhật quyền.`);
      },
    );
  }

  saveManagers() {
    if (!this.managerVersion() || this.busy()) return;
    this.run(
      this.api.save<DepartmentManagers>(
        'PUT',
        `departments/${this.id}/managers`,
        { managerUserIds: this.selections() },
        this.managerVersion(),
      ),
      (result) => {
        this.managerVersion.set(result.version);
        this.selections.set(result.managerUserIds);
        this.notice.set($localize`Đã cập nhật trưởng phòng.`);
      },
    );
  }

  deactivate() {
    if (this.busy()) return;
    this.dialog
      .open(this.deactivateConfirmation(), { ariaLabelledBy: 'admin-deactivate-title' })
      .afterClosed()
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe((confirmed) => {
        const record = this.detail();
        const directory = this.editableDirectory();
        if (confirmed !== true || !directory || !record || this.busy()) return;
        this.run(
          this.api.save<AdministrationDetail>(
            'POST',
            `${directory}/${this.id}/deactivate`,
            {},
            record.version,
            this.key('deactivate'),
          ),
          (result) => {
            this.keys.delete('deactivate');
            this.setDetail(result);
            this.notice.set($localize`Đã ngừng hoạt động.`);
          },
        );
      });
  }

  chooseLookup(mode: 'employees' | 'roles') {
    this.lookupMode.set(mode);
    this.lookupSearch.reset();
    this.options.set([]);
    this.search();
  }

  private key(action: string) {
    const key = this.keys.get(action) ?? crypto.randomUUID();
    this.keys.set(action, key);
    return key;
  }

  private editableDirectory(): EditableDirectory | null {
    return this.directory === 'users' ||
      this.directory === 'roles' ||
      this.directory === 'departments' ||
      this.directory === 'employees'
      ? this.directory
      : null;
  }

  private lookup(
    directory: EditableDirectory,
    search: string,
  ): Observable<readonly DirectoryItem[]> {
    if (this.managers) {
      return this.api.managers(this.id, search).pipe(map((data) => data.candidates?.items ?? []));
    }
    const source =
      directory === 'employees'
        ? 'departments'
        : directory === 'roles' && !this.creating
          ? 'permissions'
          : directory === 'users'
            ? this.lookupMode()
            : null;
    return source ? this.api.list(source, 1, search, 100).pipe(map((data) => data.items)) : of([]);
  }

  private setDetail(result: AdministrationDetail) {
    this.detail.set(result);
    this.selections.set(result.roleIds ?? []);
    this.grants.set(result.grants ?? []);
    this.form.reset({
      name: result.name,
      code: result.code ?? '',
      email: result.email ?? '',
      departmentId: result.departmentId ?? '',
      employeeId: result.employeeId ?? '',
      initialPassword: '',
    });
  }

  private run<T>(request: Observable<T>, completed: (result: T) => void, state = this.busy) {
    this.error.set('');
    this.stale.set(false);
    this.notice.set('');
    state.set(true);
    request
      .pipe(
        finalize(() => state.set(false)),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe({
        next: completed,
        error: (error: unknown) => {
          if (error instanceof HttpErrorResponse && error.status === 401)
            void this.router.navigateByUrl('/login');
          const code = error instanceof HttpErrorResponse ? error.error?.code : null;
          this.stale.set(error instanceof HttpErrorResponse && error.status === 412);
          this.error.set(
            code === 'LAST_ACTIVE_ADMINISTRATOR'
              ? $localize`Không thể thay đổi quản trị viên đang hoạt động cuối cùng.`
              : code === 'DUPLICATE_VALUE'
                ? $localize`Thông tin này đã được sử dụng.`
                : code === 'ACTIVE_MANAGER_ASSIGNMENT'
                  ? $localize`Hãy gỡ phân công trưởng phòng trước khi thay đổi.`
                  : code === 'ACTIVE_DEPARTMENT_REFERENCES'
                    ? $localize`Phòng ban vẫn có nhân viên hoạt động hoặc trưởng phòng.`
                    : error instanceof HttpErrorResponse && error.status === 412
                      ? $localize`Dữ liệu đã thay đổi. Hãy tải lại trang trước khi lưu.`
                      : error instanceof HttpErrorResponse && error.status === 403
                        ? $localize`Bạn không có quyền thực hiện thao tác này.`
                        : error instanceof HttpErrorResponse && error.status === 404
                          ? $localize`Không tìm thấy dữ liệu trong phạm vi của bạn.`
                          : error instanceof HttpErrorResponse && error.status === 400
                            ? $localize`Kiểm tra thông tin nhập và các lựa chọn.`
                            : $localize`Không thể hoàn tất thao tác. Vui lòng thử lại.`,
          );
        },
      });
  }
}
