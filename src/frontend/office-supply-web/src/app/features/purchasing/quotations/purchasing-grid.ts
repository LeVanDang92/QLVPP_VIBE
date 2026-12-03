import { inject, Signal, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { BehaviorSubject, catchError, combineLatest, Observable, of, switchMap, timer } from 'rxjs';
import { AuthSession } from '../../../core/auth/auth-session';
import { Page } from './purchasing-api';
import { httpStatus, purchasingError, refreshAccess } from './purchasing-values';

export function usePurchasingGrid<T, Q extends { page: number }>(
  initial: Q,
  allowed: Signal<boolean>,
  read: (query: Q) => Observable<Page<T>>,
) {
  const auth = inject(AuthSession);
  const router = inject(Router);
  const page = signal<Page<T> | null>(null);
  const error = signal('');
  const loading = signal(false);
  const query = new BehaviorSubject({ value: initial, delay: 0 });
  combineLatest([toObservable(allowed), query])
    .pipe(
      switchMap(([access, update]) => {
        page.set(null);
        if (!access) {
          loading.set(false);
          return of(null);
        }
        loading.set(true);
        error.set('');
        return timer(update.delay).pipe(
          switchMap(() => read(update.value)),
          catchError((failure: unknown) => {
            error.set(purchasingError(failure));
            if (httpStatus(failure) === 401) {
              refreshAccess(auth);
              void router.navigate(['/login']);
            }
            if ([403, 404].includes(httpStatus(failure))) refreshAccess(auth);
            return of(null);
          }),
        );
      }),
      takeUntilDestroyed(),
    )
    .subscribe((data) => {
      page.set(data);
      loading.set(false);
    });

  return {
    page,
    error,
    loading,
    filter: (fields: Partial<Q>, delay = 0) =>
      query.next({ value: { ...query.value.value, ...fields, page: 1 }, delay }),
    move: (offset: number) =>
      query.next({
        value: { ...query.value.value, page: query.value.value.page + offset },
        delay: 0,
      }),
    refresh: () => query.next({ value: query.value.value, delay: 0 }),
  };
}
