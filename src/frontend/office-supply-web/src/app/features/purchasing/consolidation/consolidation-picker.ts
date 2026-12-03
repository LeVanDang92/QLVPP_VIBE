import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, OnInit, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { BehaviorSubject, catchError, of, switchMap, timer } from 'rxjs';
import { ConsolidationApi, ConsolidationPage, FilterKind, Reference } from './consolidation-api';

@Component({
  selector: 'app-consolidation-picker',
  imports: [ReactiveFormsModule, MatButtonModule, MatFormFieldModule, MatInputModule],
  templateUrl: '../../inventory/stock/inventory-picker.html',
})
export class ConsolidationPicker implements OnInit {
  private readonly api = inject(ConsolidationApi);
  private readonly destroy = inject(DestroyRef);
  readonly kind = input.required<FilterKind>();
  readonly label = input.required<string>();
  readonly picked = output<Reference>();
  readonly denied = output<number>();
  readonly search = new FormControl('', { nonNullable: true });
  readonly loading = signal(true);
  readonly error = signal('');
  readonly result = signal<ConsolidationPage<Reference> | null>(null);
  private readonly queries = new BehaviorSubject({ page: 1, search: '', delay: 0 });

  ngOnInit() {
    this.search.valueChanges.pipe(takeUntilDestroyed(this.destroy)).subscribe((search) => {
      this.queries.next({ page: 1, search: search.trim(), delay: 250 });
    });
    this.queries
      .pipe(
        switchMap(({ page, search, delay }) => {
          this.loading.set(true);
          this.result.set(null);
          this.error.set('');
          return timer(delay).pipe(
            switchMap(() => this.api.options(this.kind(), search, page)),
            catchError((error: unknown) => {
              if (
                error instanceof HttpErrorResponse &&
                (error.status === 401 || error.status === 403)
              )
                this.denied.emit(error.status);
              this.error.set($localize`Không tải được tùy chọn.`);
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
    this.queries.next({ ...this.queries.value, page: this.queries.value.page + offset, delay: 0 });
  }
}
