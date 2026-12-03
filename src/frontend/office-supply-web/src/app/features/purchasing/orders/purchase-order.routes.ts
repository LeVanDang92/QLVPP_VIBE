import { ActivatedRoute, Routes } from '@angular/router';
import { purchasingGuard, hasAll } from '../quotations/purchasing-access';
import type { PurchaseOrderEditor } from './purchase-order-editor';
import { canDraftOrders, canReadOrders, canSelectDemand } from './purchase-order-values';

import {
  guardListOnly,
  workspaceDialogRoute,
} from '../../../shared/workspace-dialog/workspace-dialog-route';

export function purchaseOrderDialogRoutes(prefix = ''): Routes {
  return [
    workspaceDialogRoute(
      {
        path: prefix + 'new',
        canActivate: [purchasingGuard(canSelectDemand)],
        canDeactivate: [(editor: PurchaseOrderEditor) => editor.canLeave()],
        loadComponent: () => import('./purchase-order-editor').then((m) => m.PurchaseOrderEditor),
      },
      $localize`Thêm đơn mua hàng`,
    ),
    workspaceDialogRoute(
      {
        path: prefix + ':id/edit',
        canActivate: [
          purchasingGuard((user) => canDraftOrders(user) && hasAll(user, 'purchase-orders.view')),
        ],
        canDeactivate: [(editor: PurchaseOrderEditor) => editor.canLeave()],
        loadComponent: () => import('./purchase-order-editor').then((m) => m.PurchaseOrderEditor),
      },
      $localize`Sửa đơn mua hàng`,
    ),
    workspaceDialogRoute(
      {
        path: prefix + ':id',
        canActivate: [purchasingGuard(canReadOrders)],
        loadComponent: () => import('./purchase-order-detail').then((m) => m.PurchaseOrderDetail),
      },
      $localize`Chi tiết đơn mua hàng`,
    ),
  ];
}

export function purchaseOrderDialogPath(route: ActivatedRoute): string {
  return route.snapshot.pathFromRoot.some(
    (step) => step.routeConfig?.path === 'purchasing/consolidation',
  )
    ? '/purchasing/consolidation/purchase-orders'
    : '/purchasing/purchase-orders';
}

export const purchaseOrderRoutes: Routes = [
  {
    path: '',
    canActivate: [guardListOnly(purchasingGuard(canReadOrders))],
    loadComponent: () => import('./purchase-order-list').then((m) => m.PurchaseOrderList),
    children: purchaseOrderDialogRoutes(),
  },
];
