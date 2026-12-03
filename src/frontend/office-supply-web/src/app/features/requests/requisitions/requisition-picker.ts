import { Component, DestroyRef, OnInit, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import {
  BehaviorSubject,
  catchError,
  debounceTime,
  distinctUntilChanged,
  map,
  of,
  switchMap,
} from 'rxjs';
import { ProductApi } from '../../catalog/products/product-api';
import { CycleApi } from '../cycles/cycle-api';
import { formatVietnamDeadline } from '../cycles/cycle-deadline';

export interface RequisitionOption {
  readonly id: string;
  readonly code: string;
  readonly name: string;
  readonly detail: string;
}

@Component({
  selector: 'app-requisition-picker',
  imports: [ReactiveFormsModule, MatFormFieldModule, MatInputModule, MatButtonModule],
  template: `
    <section [attr.aria-label]="label()">
      <mat-form-field>
        <mat-label>{{ label() }}</mat-label>
        <input matInput [formControl]="search" maxlength="50" />
      </mat-form-field>
      @if (loading()) {
        <p role="status" i18n>Đang tải…</p>
      } @else if (failed()) {
        <p role="alert" i18n>Không tải được danh sách tra cứu.</p>
        <button mat-button type="button" (click)="go(page())" i18n>Thử lại</button>
      } @else {
        <ul>
          @for (option of options(); track option.id) {
            <li>
              <button mat-button type="button" (click)="chosen.emit(option)">
                {{ option.code }} {{ option.name }} · {{ option.detail }}
              </button>
            </li>
          } @empty {
            <li i18n>Không có kết quả phù hợp ở trang này.</li>
          }
        </ul>
        <button mat-button type="button" [disabled]="page() <= 1" (click)="go(page() - 1)" i18n>
          Trang trước
        </button>
        <button mat-button type="button" [disabled]="!hasNext()" (click)="go(page() + 1)" i18n>
          Trang sau
        </button>
      }
    </section>
  `,
  styles: [
    `
      ul {
        list-style: none;
        padding-inline-start: 0;
        max-height: 17rem;
        overflow: auto;
      }
      button {
        white-space: normal;
      }
    `,
  ],
})
export class RequisitionPicker implements OnInit {
  private readonly cycles = inject(CycleApi);
  private readonly products = inject(ProductApi);
  private readonly destroy = inject(DestroyRef);
  private readonly query = new BehaviorSubject({ page: 1, search: '' });
  readonly kind = input.required<'product' | 'cycle'>();
  readonly eligibleCycles = input(false);
  readonly label = input.required<string>();
  readonly chosen = output<RequisitionOption>();
  readonly search = new FormControl('', { nonNullable: true });
  readonly options = signal<readonly RequisitionOption[]>([]);
  readonly page = signal(1);
  readonly hasNext = signal(false);
  readonly loading = signal(true);
  readonly failed = signal(false);

  ngOnInit() {
    this.search.valueChanges
      .pipe(debounceTime(260), distinctUntilChanged(), takeUntilDestroyed(this.destroy))
      .subscribe((search) => this.query.next({ page: 1, search: search.trim() }));
    this.query
      .pipe(
        switchMap((query) => {
          this.loading.set(true);
          this.failed.set(false);
          const source =
            this.kind() === 'product'
              ? this.products
                  .list({
                    ...query,
                    sort: 'code',
                    status: 'active',
                    categoryId: null,
                    unitOfMeasureId: null,
                  })
                  .pipe(
                    map((result) => ({
                      ...result,
                      items: result.items
                        .filter((item) => item.isActive && item.unitOfMeasureIsActive)
                        .map((item) => ({
                          id: item.id,
                          code: item.code,
                          name: item.name,
                          detail: item.unitOfMeasureName,
                        })),
                    })),
                  )
              : this.cycles
                  .list({ ...query, sort: '-code', status: this.eligibleCycles() ? 'Open' : '' })
                  .pipe(
                    map((result) => ({
                      ...result,
                      items: result.items
                        .filter(
                          (item) =>
                            !this.eligibleCycles() ||
                            (item.status === 'Open' && Date.now() < Date.parse(item.deadlineAt)),
                        )
                        .map((item) => ({
                          id: item.id,
                          code: item.code,
                          name: '',
                          detail: formatVietnamDeadline(item.deadlineAt),
                        })),
                    })),
                  );
          return source.pipe(catchError(() => of(null)));
        }),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe((result) => {
        this.loading.set(false);
        this.failed.set(!result);
        if (!result) return;
        this.options.set(result.items);
        this.page.set(result.page);
        this.hasNext.set(result.page * result.pageSize < result.totalCount);
      });
  }

  go(page: number) {
    this.query.next({ ...this.query.value, page });
  }
}
