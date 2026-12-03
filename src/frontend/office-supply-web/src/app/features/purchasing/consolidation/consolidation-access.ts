import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AuthSession, CurrentUser } from '../../../core/auth/auth-session';

export function canConsolidate(user: CurrentUser | null): boolean {
  return (
    user?.permissions.some(
      (grant) => grant.permission === 'requisitions.consolidate' && grant.scope === 'All',
    ) ?? false
  );
}

export const consolidationGuard: CanActivateFn = () => {
  const router = inject(Router);
  return inject(AuthSession)
    .refresh()
    .pipe(
      catchError(() => of(null)),
      map((user) => {
        if (!user) return router.createUrlTree(['/login']);
        if (user.mustChangePassword) return router.createUrlTree(['/change-password']);
        return canConsolidate(user) ? true : router.createUrlTree(['/account']);
      }),
    );
};
