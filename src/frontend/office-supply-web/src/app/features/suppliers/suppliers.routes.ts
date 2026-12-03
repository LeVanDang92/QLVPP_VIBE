import { Routes } from '@angular/router';
import { supplierGuard } from './supplier-access';

import {
  guardListOnly,
  workspaceDialogRoute,
} from '../../shared/workspace-dialog/workspace-dialog-route';

export const supplierRoutes: Routes = [
  {
    path: '',
    canActivate: [guardListOnly(supplierGuard)],
    loadComponent: () => import('./supplier-list').then((m) => m.SupplierList),
    children: [
      workspaceDialogRoute(
        {
          path: 'new',
          data: { mode: 'new' },
          canActivate: [supplierGuard],
          loadComponent: () => import('./supplier-editor').then((m) => m.SupplierEditor),
        },
        $localize`Thêm nhà cung cấp`,
      ),
      workspaceDialogRoute(
        {
          path: ':id/edit',
          data: { mode: 'edit' },
          canActivate: [supplierGuard],
          loadComponent: () => import('./supplier-editor').then((m) => m.SupplierEditor),
        },
        $localize`Sửa nhà cung cấp`,
      ),
      workspaceDialogRoute(
        {
          path: ':id',
          data: { mode: 'detail' },
          canActivate: [supplierGuard],
          loadComponent: () => import('./supplier-editor').then((m) => m.SupplierEditor),
        },
        $localize`Chi tiết nhà cung cấp`,
      ),
    ],
  },
];
