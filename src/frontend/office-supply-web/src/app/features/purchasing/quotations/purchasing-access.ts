import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AuthSession, CurrentUser } from '../../../core/auth/auth-session';

export const hasAll = (user: CurrentUser | null, permission: string) =>
  !!user &&
  !user.mustChangePassword &&
  user.permissions.some((grant) => grant.permission === permission && grant.scope === 'All');

export const canReadQuotes = (user: CurrentUser | null) => hasAll(user, 'quotations.manage');
export const canWriteQuotes = (user: CurrentUser | null) =>
  canReadQuotes(user) && hasAll(user, 'prices.view');
export const canUsePrices = (user: CurrentUser | null) =>
  hasAll(user, 'prices.view') || hasAll(user, 'prices.manage');

export function purchasingGuard(allowed: (user: CurrentUser | null) => boolean): CanActivateFn {
  return () => {
    const router = inject(Router);
    return inject(AuthSession)
      .refresh()
      .pipe(
        catchError(() => of(null)),
        map((user) => {
          if (!user) return router.createUrlTree(['/login']);
          if (user.mustChangePassword) return router.createUrlTree(['/change-password']);
          return allowed(user) || router.createUrlTree(['/account']);
        }),
      );
  };
}

export const quoteGuard = purchasingGuard(canReadQuotes);
export const quoteWriteGuard = purchasingGuard(canWriteQuotes);
export const priceGuard = purchasingGuard(canUsePrices);
