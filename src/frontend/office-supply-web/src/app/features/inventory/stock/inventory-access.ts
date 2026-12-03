import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AuthSession, CurrentUser } from '../../../core/auth/auth-session';

export function canViewInventory(user: CurrentUser | null): boolean {
  return (
    user?.permissions.some(
      ({ permission, scope }) =>
        permission === 'inventory.view' &&
        (scope === 'All' || scope === 'Department' || scope === 'Assigned'),
    ) ?? false
  );
}

export const inventoryGuard: CanActivateFn = () => {
  const router = inject(Router);
  return inject(AuthSession)
    .refresh()
    .pipe(
      catchError(() => of(null)),
      map((user) => {
        if (!user) return router.createUrlTree(['/login']);
        if (user.mustChangePassword) return router.createUrlTree(['/change-password']);
        return canViewInventory(user) ? true : router.createUrlTree(['/account']);
      }),
    );
};
