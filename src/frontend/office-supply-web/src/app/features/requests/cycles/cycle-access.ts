import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AuthSession, CurrentUser } from '../../../core/auth/auth-session';

export function canViewCycles(user: CurrentUser | null) {
  return (
    user?.permissions.some(
      (grant) => grant.permission === 'cycles.view' && grant.scope === 'All',
    ) ?? false
  );
}

export function canManageCycles(user: CurrentUser | null) {
  return (
    user?.permissions.some(
      (grant) => grant.permission === 'cycles.manage' && grant.scope === 'All',
    ) ?? false
  );
}

export const cycleGuard: CanActivateFn = (route) => {
  const router = inject(Router);
  return inject(AuthSession)
    .refresh()
    .pipe(
      catchError(() => of(null)),
      map((user) => {
        if (!user) return router.createUrlTree(['/login']);
        if (user.mustChangePassword) return router.createUrlTree(['/change-password']);
        const allowed = route.data['create']
          ? canManageCycles(user)
          : canViewCycles(user) && (!route.data['edit'] || canManageCycles(user));
        return allowed ? true : router.createUrlTree(['/account']);
      }),
    );
};
