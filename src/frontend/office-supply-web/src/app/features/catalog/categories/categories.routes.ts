import { Routes } from '@angular/router';
import { categoryGuard } from './category-access';

import {
  guardListOnly,
  workspaceDialogRoute,
} from '../../../shared/workspace-dialog/workspace-dialog-route';

export const categoryRoutes: Routes = [
  {
    path: '',
    canActivate: [guardListOnly(categoryGuard)],
    loadComponent: () => import('./category-list').then((m) => m.CategoryList),
    children: [
      workspaceDialogRoute(
        {
          path: 'new',
          data: { mode: 'new' },
          canActivate: [categoryGuard],
          loadComponent: () => import('./category-editor').then((m) => m.CategoryEditor),
        },
        $localize`Thêm danh mục vật phẩm`,
      ),
      workspaceDialogRoute(
        {
          path: ':id/edit',
          data: { mode: 'edit' },
          canActivate: [categoryGuard],
          loadComponent: () => import('./category-editor').then((m) => m.CategoryEditor),
        },
        $localize`Sửa danh mục vật phẩm`,
      ),
      workspaceDialogRoute(
        {
          path: ':id',
          data: { mode: 'detail' },
          canActivate: [categoryGuard],
          loadComponent: () => import('./category-editor').then((m) => m.CategoryEditor),
        },
        $localize`Chi tiết danh mục vật phẩm`,
      ),
    ],
  },
];
