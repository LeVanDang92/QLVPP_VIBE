import { Routes } from '@angular/router';
import { cycleGuard } from './cycle-access';
import type { CycleEditor } from './cycle-editor';

import {
  guardListOnly,
  workspaceDialogRoute,
} from '../../../shared/workspace-dialog/workspace-dialog-route';

export const cycleRoutes: Routes = [
  {
    path: '',
    canActivate: [guardListOnly(cycleGuard)],
    loadComponent: () => import('./cycle-list').then((m) => m.CycleList),
    children: [
      workspaceDialogRoute(
        {
          path: 'new',
          data: { create: true },
          canActivate: [cycleGuard],
          canDeactivate: [(editor: CycleEditor) => editor.canLeave()],
          loadComponent: () => import('./cycle-editor').then((m) => m.CycleEditor),
        },
        $localize`Thêm kỳ đặt hàng`,
      ),
      workspaceDialogRoute(
        {
          path: ':id/edit',
          data: { edit: true },
          canActivate: [cycleGuard],
          canDeactivate: [(editor: CycleEditor) => editor.canLeave()],
          loadComponent: () => import('./cycle-editor').then((m) => m.CycleEditor),
        },
        $localize`Sửa kỳ đặt hàng`,
      ),
      workspaceDialogRoute(
        {
          path: ':id',
          canActivate: [cycleGuard],
          loadComponent: () => import('./cycle-detail').then((m) => m.CycleDetail),
        },
        $localize`Chi tiết kỳ đặt hàng`,
      ),
    ],
  },
];
