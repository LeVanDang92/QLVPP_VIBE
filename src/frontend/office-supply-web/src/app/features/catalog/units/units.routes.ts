import { Routes } from '@angular/router';
import { categoryGuard } from '../categories/category-access';

import {
  guardListOnly,
  workspaceDialogRoute,
} from '../../../shared/workspace-dialog/workspace-dialog-route';

export const unitRoutes: Routes = [
  {
    path: '',
    canActivate: [guardListOnly(categoryGuard)],
    loadComponent: () => import('./unit-list').then((m) => m.UnitList),
    children: [
      workspaceDialogRoute(
        {
          path: 'new',
          data: { mode: 'new' },
          canActivate: [categoryGuard],
          loadComponent: () => import('./unit-editor').then((m) => m.UnitEditor),
        },
        $localize`Thêm đơn vị tính`,
      ),
      workspaceDialogRoute(
        {
          path: ':id/edit',
          data: { mode: 'edit' },
          canActivate: [categoryGuard],
          loadComponent: () => import('./unit-editor').then((m) => m.UnitEditor),
        },
        $localize`Sửa đơn vị tính`,
      ),
      workspaceDialogRoute(
        {
          path: ':id',
          data: { mode: 'detail' },
          canActivate: [categoryGuard],
          loadComponent: () => import('./unit-editor').then((m) => m.UnitEditor),
        },
        $localize`Chi tiết đơn vị tính`,
      ),
    ],
  },
];
