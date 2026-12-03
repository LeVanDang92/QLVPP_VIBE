import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AuthSession, CurrentUser } from '../../../core/auth/auth-session';

export function canViewWarehouses(user: CurrentUser | null) {
  return (
    user?.permissions.some(
      ({ permission, scope }) =>
        (permission === 'organization.manage' || permission === 'inventory.view') &&
        (scope === 'All' || scope === 'Department' || scope === 'Assigned'),
    ) ?? false
  );
}

export function canManageWarehouses(user: CurrentUser | null, departmentId?: string | null) {
  return (
    user?.permissions.some(
      ({ permission, scope }) =>
        permission === 'organization.manage' &&
        (scope === 'All' ||
          (scope === 'Department' &&
            !!user.departmentId &&
            (departmentId === undefined || departmentId === user.departmentId))),
    ) ?? false
  );
}

export const warehouseGuard: CanActivateFn = (route) => {
  const router = inject(Router);
  return inject(AuthSession)
    .refresh()
    .pipe(
      catchError(() => of(null)),
      map((user) => {
        if (!user) return router.createUrlTree(['/login']);
        if (user.mustChangePassword) return router.createUrlTree(['/change-password']);
        const mode = route.data['mode'];
        const allowed =
          mode === 'new' || mode === 'edit' ? canManageWarehouses(user) : canViewWarehouses(user);
        return allowed ? true : router.createUrlTree(['/account']);
      }),
    );
};
