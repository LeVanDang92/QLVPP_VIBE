import { Routes } from '@angular/router';
import { quoteGuard, quoteWriteGuard } from './purchasing-access';
import type { QuotationEditor } from './quotation-editor';

import {
  guardListOnly,
  workspaceDialogRoute,
} from '../../../shared/workspace-dialog/workspace-dialog-route';

export const quotationRoutes: Routes = [
  {
    path: '',
    canActivate: [guardListOnly(quoteGuard)],
    loadComponent: () => import('./quotation-list').then((m) => m.QuotationList),
    children: [
      workspaceDialogRoute(
        {
          path: 'new',
          canActivate: [quoteWriteGuard],
          canDeactivate: [(editor: QuotationEditor) => editor.canLeave()],
          loadComponent: () => import('./quotation-editor').then((m) => m.QuotationEditor),
        },
        $localize`Thêm báo giá`,
      ),
      workspaceDialogRoute(
        {
          path: ':id/edit',
          canActivate: [quoteWriteGuard],
          canDeactivate: [(editor: QuotationEditor) => editor.canLeave()],
          loadComponent: () => import('./quotation-editor').then((m) => m.QuotationEditor),
        },
        $localize`Sửa báo giá`,
      ),
      workspaceDialogRoute(
        {
          path: ':id',
          canActivate: [quoteGuard],
          loadComponent: () => import('./quotation-detail').then((m) => m.QuotationDetail),
        },
        $localize`Chi tiết báo giá`,
      ),
    ],
  },
];
