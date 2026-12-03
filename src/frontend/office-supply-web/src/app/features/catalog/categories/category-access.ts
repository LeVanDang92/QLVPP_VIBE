import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AuthSession, CurrentUser } from '../../../core/auth/auth-session';

export function categoryAccess(
  user: CurrentUser | null,
  permission: 'catalog.view' | 'catalog.manage',
) {
  return (
    user?.permissions.some((grant) => grant.permission === permission && grant.scope === 'All') ??
    false
  );
}

export const categoryGuard: CanActivateFn = (route) => {
  const router = inject(Router);
  return inject(AuthSession)
    .refresh()
    .pipe(
      catchError(() => of(null)),
      map((user) => {
        if (!user) return router.createUrlTree(['/login']);
        if (user.mustChangePassword) return router.createUrlTree(['/change-password']);
        const write = route.data['mode'] === 'new' || route.data['mode'] === 'edit';
        const view = route.data['mode'] !== 'new';
        return (!view || categoryAccess(user, 'catalog.view')) &&
          (!write || categoryAccess(user, 'catalog.manage'))
          ? true
          : router.createUrlTree(['/account']);
      }),
    );
};
