import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AuthSession } from './auth-session';

export const authRouteGuard: CanActivateFn = (route) => {
  const router = inject(Router);
  const page = route.routeConfig?.path;
  return inject(AuthSession)
    .refresh()
    .pipe(
      catchError(() => of(null)),
      map((user) => {
        if (!user) {
          return page === 'login' ? true : router.createUrlTree(['/login']);
        }

        if (page === 'login' || (page !== 'change-password' && user.mustChangePassword)) {
          return router.createUrlTree([user.mustChangePassword ? '/change-password' : '/account']);
        }

        if (route.data['administrationEditor'] === true) {
          const directory =
            route.paramMap.get('directory') ?? route.parent?.paramMap.get('directory');
          if (
            (route.data['userWarehouseAssignments'] === true && directory !== 'users') ||
            (route.data['managers'] === true && directory !== 'departments')
          ) {
            return router.createUrlTree(['/account']);
          }
          const organization = directory === 'departments' || directory === 'employees';
          const identity = directory === 'users' || directory === 'roles';
          const departmentCreate =
            directory === 'departments' && route.paramMap.get('id') === 'new';
          const allowed =
            (organization || identity) &&
            user.permissions.some(
              (grant) =>
                grant.permission === (organization ? 'organization.manage' : 'identity.manage') &&
                (grant.scope === 'All' ||
                  (organization && !departmentCreate && grant.scope === 'Department')),
            );
          if (!allowed) return router.createUrlTree(['/account']);
        }

        return true;
      }),
    );
};
