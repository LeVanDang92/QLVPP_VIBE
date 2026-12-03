import { Component, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { BehaviorSubject, catchError, debounceTime, of, switchMap } from 'rxjs';
import {
  AdministrationApi,
  DirectoryItem,
  DirectoryPage,
} from '../../administration/administration-api';

@Component({
  selector: 'app-warehouse-department-picker',
  imports: [ReactiveFormsModule, MatButtonModule, MatFormFieldModule, MatInputModule],
  template: `
    <mat-form-field appearance="outline">
      <mat-label i18n>Tìm phòng ban</mat-label>
      <input matInput [formControl]="search" maxlength="100" />
    </mat-form-field>
    @if (loading()) {
      <p role="status" i18n>Đang tải phòng ban…</p>
    } @else if (error()) {
      <p role="alert" i18n>Không tải được phòng ban.</p>
      <button mat-button type="button" (click)="pageBy(0)" i18n>Thử lại</button>
    } @else if (result(); as data) {
      @for (entry of data.items; track entry.id) {
        @if (!activeOnly() || entry.isActive) {
          <button mat-button type="button" (click)="picked.emit(entry)">
            {{ entry.code }} · {{ entry.name }}
          </button>
        }
      } @empty {
        <p role="status" i18n>Không tìm thấy phòng ban.</p>
      }
      @if (activeOnly() && data.items.length && !hasActive(data)) {
        <p role="status" i18n>Trang này không có phòng ban đang hoạt động.</p>
      }
      @if (data.totalCount > data.pageSize) {
        <div>
          <button mat-button type="button" [disabled]="data.page <= 1" (click)="pageBy(-1)" i18n>
            Trang trước
          </button>
          <span i18n>Trang {{ data.page }}</span>
          <button
            mat-button
            type="button"
            [disabled]="data.page * data.pageSize >= data.totalCount"
            (click)="pageBy(1)"
            i18n
          >
            Trang sau
          </button>
        </div>
      }
    }
  `,
})
export class WarehouseDepartmentPicker {
  private readonly api = inject(AdministrationApi);
  private readonly destroy = inject(DestroyRef);
  private readonly query = new BehaviorSubject({ page: 1, search: '' });
  readonly activeOnly = input(false);
  readonly picked = output<DirectoryItem>();
  readonly search = new FormControl('', { nonNullable: true });
  readonly result = signal<DirectoryPage | null>(null);
  readonly loading = signal(true);
  readonly error = signal(false);

  constructor() {
    this.search.valueChanges
      .pipe(debounceTime(300), takeUntilDestroyed(this.destroy))
      .subscribe((search) => this.query.next({ page: 1, search: search.trim() }));
    this.query
      .pipe(
        switchMap(({ page, search }) => {
          this.loading.set(true);
          this.error.set(false);
          return this.api.list('departments', page, search, 10).pipe(
            catchError(() => {
              this.error.set(true);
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

  pageBy(offset: number) {
    this.query.next({ ...this.query.value, page: this.query.value.page + offset });
  }

  hasActive(data: DirectoryPage) {
    return data.items.some((entry) => entry.isActive);
  }
}
