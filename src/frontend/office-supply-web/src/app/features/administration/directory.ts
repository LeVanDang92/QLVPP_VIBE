import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  DestroyRef,
  computed,
  inject,
  signal,
  TemplateRef,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog, MatDialogModule } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import {
  ActivatedRoute,
  Router,
  RouterLink,
  RouterLinkActive,
  RouterOutlet,
} from '@angular/router';
import { refreshWhenDialogCloses } from '../../shared/workspace-dialog/workspace-dialog-route';
import { catchError, map, of, startWith, Subject, switchMap } from 'rxjs';
import { AuthSession } from '../../core/auth/auth-session';
import { AdministrationApi, AuditEntry, DirectoryItem, DirectoryPage } from './administration-api';
import { authorizedDirectories, directories } from './directories';

type DisplayItem = DirectoryItem & { readonly audit?: AuditEntry };

@Component({
  imports: [
    DatePipe,
    MatButtonModule,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
    ReactiveFormsModule,
    RouterLink,
    RouterLinkActive,
    RouterOutlet,
  ],
  template: `
    <section class="admin-directory" aria-labelledby="directory-title">
      <a mat-button routerLink="/account" i18n>Tài khoản</a>
      <nav class="directory-nav" aria-label="Quản trị" i18n-aria-label>
        @for (item of navigation(); track item.key) {
          <a
            mat-button
            [routerLink]="['/administration', item.key]"
            routerLinkActive="directory-current"
            ariaCurrentWhenActive="page"
            >{{ item.label }}</a
          >
        }
      </nav>
      <h2 id="directory-title">{{ directory()?.label ?? unknownTitle }}</h2>
      @if (canCreate()) {
        <a mat-flat-button [routerLink]="['/administration', directory()?.key, 'new']" i18n
          >Thêm mới</a
        >
      }

      @if (directory()) {
        <form (submit)="$event.preventDefault(); find()" class="directory-filters">
          <mat-form-field appearance="outline" subscriptSizing="dynamic">
            <mat-label i18n>Tìm kiếm</mat-label>
            <input matInput [formControl]="search" maxlength="100" />
          </mat-form-field>
          <button mat-flat-button type="submit" [disabled]="loading()" i18n>Tìm</button>
        </form>
      }
      @if (loading()) {
        <p role="status" i18n>Đang tải dữ liệu…</p>
      } @else if (error()) {
        <p role="alert" class="auth-error">{{ error() }}</p>
      } @else if (result(); as page) {
        @if (!page.items.length) {
          <p role="status" i18n>Không có dữ liệu.</p>
        } @else {
          <div class="directory-table">
            <table>
              <thead>
                <tr>
                  <th scope="col" i18n>Tên</th>
                  @if (showCode()) {
                    <th scope="col" i18n>Mã</th>
                  }
                  @if (showDetails()) {
                    <th scope="col" i18n>Thông tin</th>
                  }
                  @if (showStatus()) {
                    <th scope="col" i18n>Trạng thái</th>
                  }
                  @if (editable() || isAudit()) {
                    <th scope="col" i18n>Chi tiết</th>
                  }
                </tr>
              </thead>
              <tbody>
                @for (item of page.items; track item.id) {
                  <tr>
                    <td>{{ item.name }}</td>
                    @if (showCode()) {
                      <td>{{ item.code }}</td>
                    }
                    @if (showDetails()) {
                      <td>{{ item.details }}</td>
                    }
                    @if (showStatus()) {
                      <td>
                        @if (item.isActive) {
                          <span i18n>Hoạt động</span>
                        } @else {
                          <span i18n>Ngừng hoạt động</span>
                        }
                      </td>
                    }
                    @if (editable()) {
                      <td>
                        <a
                          mat-button
                          [routerLink]="['/administration', directory()?.key, item.id]"
                          i18n
                          >Mở</a
                        >
                        @if (directory()?.key === 'departments') {
                          <a
                            mat-button
                            [routerLink]="['/administration', 'departments', item.id, 'managers']"
                            i18n
                            >Trưởng phòng</a
                          >
                        }
                      </td>
                    }
                    @if (item.audit; as log) {
                      <td>
                        <button mat-button type="button" (click)="openAudit(log)">
                          {{ log.occurredAt | date: 'dd/MM/yyyy HH:mm' }}
                        </button>
                      </td>
                    }
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
        <div class="directory-pages">
          <button mat-button type="button" [disabled]="page.page <= 1" (click)="move(-1)" i18n>
            Trang trước
          </button>
          <span i18n>Trang {{ page.page }} / {{ pageCount() }}</span>
          <button
            mat-button
            type="button"
            [disabled]="page.page >= pageCount()"
            (click)="move(1)"
            i18n
          >
            Trang sau
          </button>
        </div>
      }
    </section>
    <router-outlet />
    <ng-template #auditDetail let-log>
      <h2 mat-dialog-title id="audit-detail-title" i18n>Chi tiết nhật ký kiểm toán</h2>
      <mat-dialog-content>
        <dl class="directory-summary">
          <div>
            <dt i18n>Người thực hiện</dt>
            <dd>{{ log.actorId ?? '—' }}</dd>
          </div>
          <div>
            <dt i18n>Đối tượng</dt>
            <dd>{{ log.resourceType }} {{ log.resourceId }}</dd>
          </div>
          <div>
            <dt i18n>Mã theo dõi</dt>
            <dd>{{ log.correlationId }}</dd>
          </div>
          @if (log.beforeJson) {
            <div class="directory-summary-wide">
              <dt i18n>Trước</dt>
              <dd>{{ log.beforeJson }}</dd>
            </div>
          }
          @if (log.afterJson) {
            <div class="directory-summary-wide">
              <dt i18n>Sau</dt>
              <dd>{{ log.afterJson }}</dd>
            </div>
          }
          @if (log.reason) {
            <div class="directory-summary-wide">
              <dt i18n>Lý do</dt>
              <dd>{{ log.reason }}</dd>
            </div>
          }
        </dl>
      </mat-dialog-content>
      <mat-dialog-actions align="end">
        <button mat-button mat-dialog-close i18n>Đóng hộp thoại</button>
      </mat-dialog-actions>
    </ng-template>
  `,
})
export class Directory {
  private readonly api = inject(AdministrationApi);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  private readonly session = inject(AuthSession);
  private readonly dialog = inject(MatDialog);
  private readonly auditDetail = viewChild.required<TemplateRef<unknown>>('auditDetail');
  private readonly requests = new Subject<{ page: number; search: string }>();
  private activeSearch = '';
  readonly search = new FormControl('', { nonNullable: true });
  readonly directory = signal<(typeof directories)[number] | null>(null);
  readonly result = signal<DirectoryPage<DisplayItem> | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly navigation = computed(() => authorizedDirectories(this.session.user()));
  readonly isAudit = computed(() => this.directory()?.key === 'audit-logs');
  readonly editable = computed(() =>
    ['users', 'roles', 'departments', 'employees'].includes(this.directory()?.key ?? ''),
  );
  readonly canCreate = computed(() => {
    const key = this.directory()?.key;
    return (
      this.editable() &&
      this.navigation().some((item) => item.key === key) &&
      (key !== 'departments' ||
        !!this.session
          .user()
          ?.permissions.some(
            (grant) => grant.permission === 'organization.manage' && grant.scope === 'All',
          ))
    );
  });
  readonly unknownTitle = $localize`Quản trị`;
  readonly pageCount = computed(() => {
    const page = this.result();
    return page ? Math.max(1, Math.ceil(page.totalCount / page.pageSize)) : 1;
  });
  readonly showCode = computed(() =>
    ['departments', 'employees'].includes(this.directory()?.key ?? ''),
  );
  readonly showDetails = computed(() =>
    ['users', 'employees', 'permissions'].includes(this.directory()?.key ?? ''),
  );
  readonly showStatus = computed(() =>
    ['users', 'departments', 'employees'].includes(this.directory()?.key ?? ''),
  );

  constructor() {
    refreshWhenDialogCloses(() =>
      this.requests.next({ page: this.result()?.page ?? 1, search: this.activeSearch }),
    );
    this.route.paramMap
      .pipe(
        map(
          (parameters) =>
            directories.find((entry) => entry.key === parameters.get('directory')) ?? null,
        ),
        switchMap((directory) => {
          this.directory.set(directory);
          this.search.reset();
          this.activeSearch = '';
          this.result.set(null);
          this.error.set('');
          this.loading.set(false);
          if (!directory) {
            this.error.set($localize`Không tìm thấy mục quản trị.`);
            return of(null);
          }

          return this.requests.pipe(
            startWith({ page: 1, search: '' }),
            switchMap(({ page, search }) => {
              this.loading.set(true);
              this.error.set('');
              const request =
                directory.key === 'audit-logs'
                  ? this.api.audit(page, search).pipe(
                      map((data): DirectoryPage<DisplayItem> => ({
                        ...data,
                        items: data.items.map((audit) => ({
                          id: audit.id,
                          name: audit.action,
                          code: null,
                          details: null,
                          isActive: null,
                          audit,
                        })),
                      })),
                    )
                  : this.api.list(directory.key, page, search);
              return request.pipe(
                catchError((error: unknown) => {
                  if (error instanceof HttpErrorResponse && error.status === 401) {
                    void this.router.navigateByUrl('/login');
                  }
                  this.error.set(
                    error instanceof HttpErrorResponse && error.status === 403
                      ? $localize`Bạn không có quyền xem mục quản trị này.`
                      : $localize`Không thể tải dữ liệu. Vui lòng thử lại.`,
                  );
                  return of(null);
                }),
              );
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

  find() {
    this.activeSearch = this.search.value.trim();
    this.requests.next({ page: 1, search: this.activeSearch });
  }

  openAudit(data: AuditEntry) {
    this.dialog.open(this.auditDetail(), {
      data,
      ariaLabelledBy: 'audit-detail-title',
      width: '680px',
    });
  }

  move(direction: number) {
    const page = this.result();
    if (page) this.requests.next({ page: page.page + direction, search: this.activeSearch });
  }
}
