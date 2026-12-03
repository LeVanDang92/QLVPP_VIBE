import { Routes } from '@angular/router';
import { requisitionGuard } from './requisition-access';
import type { RequisitionEditor } from './requisition-editor';

import {
  guardListOnly,
  workspaceDialogRoute,
} from '../../../shared/workspace-dialog/workspace-dialog-route';

export const requisitionRoutes: Routes = [
  {
    path: 'approval-queue',
    data: { approvalQueue: true },
    canActivate: [requisitionGuard],
    loadComponent: () => import('./requisition-list').then((m) => m.RequisitionList),
    children: [
      workspaceDialogRoute(
        {
          path: ':id',
          canActivate: [requisitionGuard],
          loadComponent: () => import('./requisition-detail').then((m) => m.RequisitionDetailPage),
        },
        $localize`Chi tiết yêu cầu vật phẩm`,
      ),
    ],
  },
  {
    path: '',
    canActivate: [guardListOnly(requisitionGuard)],
    loadComponent: () => import('./requisition-list').then((m) => m.RequisitionList),
    children: [
      workspaceDialogRoute(
        {
          path: 'new',
          data: { create: true },
          canActivate: [requisitionGuard],
          canDeactivate: [(editor: RequisitionEditor) => editor.canLeave()],
          loadComponent: () => import('./requisition-editor').then((m) => m.RequisitionEditor),
        },
        $localize`Thêm yêu cầu vật phẩm`,
      ),
      workspaceDialogRoute(
        {
          path: ':id/edit',
          data: { edit: true },
          canActivate: [requisitionGuard],
          canDeactivate: [(editor: RequisitionEditor) => editor.canLeave()],
          loadComponent: () => import('./requisition-editor').then((m) => m.RequisitionEditor),
        },
        $localize`Sửa yêu cầu vật phẩm`,
      ),
      workspaceDialogRoute(
        {
          path: ':id',
          canActivate: [requisitionGuard],
          loadComponent: () => import('./requisition-detail').then((m) => m.RequisitionDetailPage),
        },
        $localize`Chi tiết yêu cầu vật phẩm`,
      ),
    ],
  },
];
