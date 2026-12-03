import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, OnInit, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { Router } from '@angular/router';
import {
  BehaviorSubject,
  catchError,
  debounceTime,
  distinctUntilChanged,
  of,
  switchMap,
} from 'rxjs';
import {
  InventoryApi,
  InventoryOption,
  InventoryPage,
  InventoryView,
  OptionKind,
} from './inventory-api';

@Component({
  selector: 'app-inventory-picker',
  imports: [ReactiveFormsModule, MatButtonModule, MatFormFieldModule, MatInputModule],
  templateUrl: './inventory-picker.html',
})
export class InventoryPicker implements OnInit {
  private readonly api = inject(InventoryApi);
  private readonly destroy = inject(DestroyRef);
  private readonly router = inject(Router);
  private readonly queries = new BehaviorSubject({ page: 1, search: '' });
  readonly kind = input.required<OptionKind>();
  readonly view = input.required<InventoryView>();
  readonly warehouseId = input<string>();
  readonly label = input.required<string>();
  readonly picked = output<InventoryOption>();
  readonly search = new FormControl('', { nonNullable: true });
  readonly loading = signal(true);
  readonly error = signal('');
  readonly result = signal<InventoryPage<InventoryOption> | null>(null);

  ngOnInit() {
    this.search.valueChanges
      .pipe(debounceTime(250), distinctUntilChanged(), takeUntilDestroyed(this.destroy))
      .subscribe((search) => this.queries.next({ page: 1, search: search.trim() }));

    this.queries
      .pipe(
        switchMap(({ page, search }) => {
          this.loading.set(true);
          this.result.set(null);
          this.error.set('');
          return this.api.options(this.kind(), this.view(), page, search, this.warehouseId()).pipe(
            catchError((error: unknown) => {
              if (error instanceof HttpErrorResponse && error.status === 401)
                void this.router.navigateByUrl('/login');
              this.error.set(
                error instanceof HttpErrorResponse && error.status === 403
                  ? $localize`Bạn không có quyền tra cứu tồn kho.`
                  : $localize`Không tải được tùy chọn.`,
              );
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

  page(offset: number) {
    this.queries.next({ ...this.queries.value, page: this.queries.value.page + offset });
  }
}
