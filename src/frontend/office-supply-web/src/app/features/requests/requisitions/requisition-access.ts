import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AuthSession, CurrentUser } from '../../../core/auth/auth-session';
import { RequisitionSummary } from './requisition-api';

export function canViewRequisitions(user: CurrentUser | null) {
  return user?.permissions.some((grant) => grant.permission === 'requisitions.view') ?? false;
}

export function canOpenApprovalQueue(user: CurrentUser | null) {
  return (
    !!user?.departmentId &&
    canViewRequisitions(user) &&
    user.permissions.some(
      (grant) => grant.permission === 'requisitions.approve' && grant.scope === 'Assigned',
    ) &&
    user.permissions.some(
      (grant) => grant.permission === 'requisitions.approve' && grant.scope === 'Department',
    )
  );
}

export function canDecideRequisition(user: CurrentUser | null, request: RequisitionSummary) {
  return (
    !!user &&
    canOpenApprovalQueue(user) &&
    request.status === 'PendingApproval' &&
    request.assignedApproverId === user.userId &&
    request.requestedBy !== user.userId &&
    request.departmentId === user.departmentId
  );
}

export function canWriteRequisition(user: CurrentUser | null, action: 'create' | 'edit') {
  return (
    !!user?.departmentId &&
    user.permissions.some(
      (grant) => grant.permission === `requisitions.${action}` && grant.scope === 'Own',
    ) &&
    user.permissions.some((grant) => grant.permission === 'cycles.view' && grant.scope === 'All')
  );
}

export function canEditRequisition(user: CurrentUser | null, draft: RequisitionSummary) {
  return (
    canWriteRequisition(user, 'edit') &&
    draft.status === 'Draft' &&
    draft.requestedBy === user?.userId &&
    draft.departmentId === user.departmentId
  );
}

export function canEditReturnedRequisition(user: CurrentUser | null, item: RequisitionSummary) {
  return (
    !!user &&
    item.status === 'Returned' &&
    canWriteRequisition(user, 'edit') &&
    item.requestedBy === user.userId &&
    item.departmentId === user.departmentId
  );
}

export function canCancelRequisition(user: CurrentUser | null, item: RequisitionSummary) {
  return (
    !!user?.departmentId &&
    user.userId === item.requestedBy &&
    user.departmentId === item.departmentId &&
    user.permissions.some(
      (grant) => grant.permission === 'requisitions.cancel' && grant.scope === 'Own',
    ) &&
    (item.status === 'Draft' || item.status === 'Returned' || item.status === 'Approved')
  );
}

export function canSubmitRequisition(user: CurrentUser | null, draft: RequisitionSummary) {
  return (
    !!user?.departmentId &&
    user.permissions.some(
      (grant) => grant.permission === 'requisitions.submit' && grant.scope === 'Own',
    ) &&
    draft.status === 'Draft' &&
    draft.requestedBy === user.userId &&
    draft.departmentId === user.departmentId
  );
}

export const requisitionGuard: CanActivateFn = (route) => {
  const router = inject(Router);
  return inject(AuthSession)
    .refresh()
    .pipe(
      catchError(() => of(null)),
      map((user) => {
        if (!user) return router.createUrlTree(['/login']);
        if (user.mustChangePassword) return router.createUrlTree(['/change-password']);
        const allowed = route.data['approvalQueue']
          ? canOpenApprovalQueue(user)
          : route.data['create']
            ? canWriteRequisition(user, 'create')
            : canViewRequisitions(user) &&
              (!route.data['edit'] || canWriteRequisition(user, 'edit'));
        return allowed ? true : router.createUrlTree(['/account']);
      }),
    );
};
