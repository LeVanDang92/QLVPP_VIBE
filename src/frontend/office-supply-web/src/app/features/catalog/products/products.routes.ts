import { Routes } from '@angular/router';
import { categoryGuard } from '../categories/category-access';

import {
  guardListOnly,
  workspaceDialogRoute,
} from '../../../shared/workspace-dialog/workspace-dialog-route';

export const productRoutes: Routes = [
  {
    path: '',
    canActivate: [guardListOnly(categoryGuard)],
    loadComponent: () => import('./product-list').then((m) => m.ProductList),
    children: [
      workspaceDialogRoute(
        {
          path: 'new',
          data: { mode: 'new' },
          canActivate: [categoryGuard],
          loadComponent: () => import('./product-editor').then((m) => m.ProductEditor),
        },
        $localize`Thêm vật phẩm`,
      ),
      workspaceDialogRoute(
        {
          path: ':id/edit',
          data: { mode: 'edit' },
          canActivate: [categoryGuard],
          loadComponent: () => import('./product-editor').then((m) => m.ProductEditor),
        },
        $localize`Sửa vật phẩm`,
      ),
      workspaceDialogRoute(
        {
          path: ':id',
          data: { mode: 'detail' },
          canActivate: [categoryGuard],
          loadComponent: () => import('./product-editor').then((m) => m.ProductEditor),
        },
        $localize`Chi tiết vật phẩm`,
      ),
    ],
  },
];
