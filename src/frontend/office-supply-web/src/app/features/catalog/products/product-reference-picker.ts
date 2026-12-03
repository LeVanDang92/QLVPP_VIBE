import {
  Component,
  DestroyRef,
  OnInit,
  computed,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import {
  BehaviorSubject,
  catchError,
  debounceTime,
  distinctUntilChanged,
  of,
  switchMap,
} from 'rxjs';
import { CategoryApi } from '../categories/category-api';
import { UnitApi } from '../units/unit-api';

export interface ProductReference {
  readonly id: string;
  readonly name: string;
  readonly isActive: boolean;
  readonly code?: string;
}

@Component({
  selector: 'app-product-reference-picker',
  imports: [
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    MatSelectModule,
    ReactiveFormsModule,
  ],
  templateUrl: './product-reference-picker.html',
  styles: [
    `
      :host {
        display: block;
      }
      .fields {
        display: flex;
        flex-wrap: wrap;
        column-gap: 0.75rem;
      }
      .fields mat-form-field {
        flex: 1 1 11rem;
      }
      .pages {
        display: flex;
        flex-wrap: wrap;
        align-items: center;
        gap: 0.5rem;
      }
    `,
  ],
})
export class ProductReferencePicker implements OnInit {
  private readonly categories = inject(CategoryApi);
  private readonly units = inject(UnitApi);
  private readonly destroy = inject(DestroyRef);
  private readonly queries = new BehaviorSubject({ page: 1, search: '' });
  private readonly result = signal<{
    items: readonly ProductReference[];
    page: number;
    pageSize: number;
    totalCount: number;
  } | null>(null);
  readonly source = input.required<'category' | 'unit'>();
  readonly selected = input<ProductReference | null>(null);
  readonly allowAll = input(false);
  readonly disabled = input(false);
  readonly selection = output<ProductReference | null>();
  readonly search = new FormControl('', { nonNullable: true });
  readonly loading = signal(true);
  readonly failed = signal(false);
  readonly page = computed(() => this.result()?.page ?? 1);
  readonly lastPage = computed(() => {
    const data = this.result();
    return data ? Math.max(1, Math.ceil(data.totalCount / data.pageSize)) : 1;
  });
  readonly label = computed(() =>
    this.source() === 'category' ? $localize`Danh mục` : $localize`Đơn vị tính`,
  );
  readonly searchLabel = computed(() =>
    this.source() === 'category' ? $localize`Tìm danh mục` : $localize`Tìm đơn vị tính`,
  );
  readonly choices = computed(() => {
    const selected = this.selected();
    const rows = this.result()?.items ?? [];
    return selected && !rows.some((row) => row.id === selected.id) ? [selected, ...rows] : rows;
  });

  ngOnInit() {
    this.search.valueChanges
      .pipe(debounceTime(300), distinctUntilChanged(), takeUntilDestroyed(this.destroy))
      .subscribe((search) => this.queries.next({ search: search.trim(), page: 1 }));
    const catalog = this.source() === 'category' ? this.categories : this.units;
    this.queries
      .pipe(
        switchMap((query) => {
          this.loading.set(true);
          this.failed.set(false);
          return catalog
            .list({ ...query, sort: 'code', status: this.allowAll() ? 'all' : 'active' })
            .pipe(
              catchError(() => {
                this.failed.set(true);
                return of(null);
              }),
            );
        }),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe((data) => {
        this.result.set(data);
        this.loading.set(false);
      });
  }

  choose(id: string | null) {
    this.selection.emit(this.choices().find((choice) => choice.id === id) ?? null);
  }

  move(offset: number) {
    this.queries.next({ ...this.queries.value, page: this.page() + offset });
  }

  retry() {
    this.queries.next(this.queries.value);
  }
}
