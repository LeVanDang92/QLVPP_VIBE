import { Routes } from '@angular/router';
import { warehouseGuard } from './warehouse-access';

import {
  guardListOnly,
  workspaceDialogRoute,
} from '../../../shared/workspace-dialog/workspace-dialog-route';

export const warehouseRoutes: Routes = [
  {
    path: '',
    canActivate: [guardListOnly(warehouseGuard)],
    loadComponent: () => import('./warehouse-list').then((m) => m.WarehouseList),
    children: [
      workspaceDialogRoute(
        {
          path: 'new',
          data: { mode: 'new' },
          canActivate: [warehouseGuard],
          loadComponent: () => import('./warehouse-editor').then((m) => m.WarehouseEditor),
        },
        $localize`Thêm kho`,
      ),
      workspaceDialogRoute(
        {
          path: ':id/edit',
          data: { mode: 'edit' },
          canActivate: [warehouseGuard],
          loadComponent: () => import('./warehouse-editor').then((m) => m.WarehouseEditor),
        },
        $localize`Sửa kho`,
      ),
      workspaceDialogRoute(
        {
          path: ':id',
          data: { mode: 'detail' },
          canActivate: [warehouseGuard],
          loadComponent: () => import('./warehouse-editor').then((m) => m.WarehouseEditor),
        },
        $localize`Chi tiết kho`,
      ),
    ],
  },
];
