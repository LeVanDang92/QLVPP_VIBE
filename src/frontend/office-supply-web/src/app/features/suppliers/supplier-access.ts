import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AuthSession, CurrentUser } from '../../core/auth/auth-session';

export function supplierAccess(
  user: CurrentUser | null,
  permission: 'suppliers.view' | 'suppliers.manage',
) {
  return (
    user?.permissions.some((grant) => grant.permission === permission && grant.scope === 'All') ??
    false
  );
}

export const supplierGuard: CanActivateFn = (route) => {
  const router = inject(Router);
  return inject(AuthSession)
    .refresh()
    .pipe(
      catchError(() => of(null)),
      map((user) => {
        if (!user) return router.createUrlTree(['/login']);
        if (user.mustChangePassword) return router.createUrlTree(['/change-password']);
        const mode = route.data['mode'];
        const canView = mode === 'new' || supplierAccess(user, 'suppliers.view');
        const canWrite =
          (mode !== 'new' && mode !== 'edit') || supplierAccess(user, 'suppliers.manage');
        return canView && canWrite ? true : router.createUrlTree(['/account']);
      }),
    );
};
