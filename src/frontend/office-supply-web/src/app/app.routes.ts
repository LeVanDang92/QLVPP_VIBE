import { Routes } from '@angular/router';
import { authRouteGuard } from './core/auth/auth-route.guard';
import { inventoryGuard } from './features/inventory/stock/inventory-access';
import { consolidationGuard } from './features/purchasing/consolidation/consolidation-access';
import { priceGuard } from './features/purchasing/quotations/purchasing-access';
import { workspaceDialogRoute } from './shared/workspace-dialog/workspace-dialog-route';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'login' },
  {
    path: 'purchasing/purchase-orders',
    loadChildren: () =>
      import('./features/purchasing/orders/purchase-order.routes').then(
        (m) => m.purchaseOrderRoutes,
      ),
  },
  {
    path: 'purchasing/quotations',
    loadChildren: () =>
      import('./features/purchasing/quotations/quotation.routes').then((m) => m.quotationRoutes),
  },
  {
    path: 'catalog/supplier-prices',
    canActivate: [priceGuard],
    loadComponent: () =>
      import('./features/purchasing/quotations/supplier-price-page').then(
        (m) => m.SupplierPricePage,
      ),
  },
  {
    path: 'purchasing/consolidation',
    canActivate: [consolidationGuard],
    loadComponent: () =>
      import('./features/purchasing/consolidation/consolidation-workspace').then(
        (m) => m.ConsolidationWorkspace,
      ),
    loadChildren: () =>
      import('./features/purchasing/orders/purchase-order.routes').then((m) =>
        m.purchaseOrderDialogRoutes('purchase-orders/'),
      ),
  },
  {
    path: 'requests/requisitions',
    loadChildren: () =>
      import('./features/requests/requisitions/requisitions.routes').then(
        (m) => m.requisitionRoutes,
      ),
  },
  {
    path: 'requests/cycles',
    loadChildren: () =>
      import('./features/requests/cycles/cycles.routes').then((m) => m.cycleRoutes),
  },
  {
    path: 'inventory/warehouses',
    loadChildren: () =>
      import('./features/inventory/warehouses/warehouses.routes').then((m) => m.warehouseRoutes),
  },
  {
    path: 'inventory/stock-balances',
    canActivate: [inventoryGuard],
    data: { inventoryView: 'balance' },
    loadComponent: () =>
      import('./features/inventory/stock/inventory-page').then((m) => m.InventoryPage),
  },
  {
    path: 'inventory/stock-movements',
    canActivate: [inventoryGuard],
    data: { inventoryView: 'movement' },
    loadComponent: () =>
      import('./features/inventory/stock/inventory-page').then((m) => m.InventoryPage),
  },
  {
    path: 'suppliers',
    loadChildren: () =>
      import('./features/suppliers/suppliers.routes').then((m) => m.supplierRoutes),
  },
  {
    path: 'catalog/products',
    loadChildren: () =>
      import('./features/catalog/products/products.routes').then((m) => m.productRoutes),
  },
  {
    path: 'catalog/units',
    loadChildren: () => import('./features/catalog/units/units.routes').then((m) => m.unitRoutes),
  },
  {
    path: 'catalog/categories',
    loadChildren: () =>
      import('./features/catalog/categories/categories.routes').then((m) => m.categoryRoutes),
  },
  {
    path: 'login',
    canActivate: [authRouteGuard],
    loadComponent: () => import('./features/auth/login').then((m) => m.Login),
  },
  {
    path: 'account',
    canActivate: [authRouteGuard],
    loadComponent: () => import('./features/auth/account').then((m) => m.Account),
  },
  {
    path: 'change-password',
    canActivate: [authRouteGuard],
    loadComponent: () => import('./features/auth/change-password').then((m) => m.ChangePassword),
  },
  {
    path: 'administration/:directory',
    canActivate: [authRouteGuard],
    loadComponent: () => import('./features/administration/directory').then((m) => m.Directory),
    children: [
      workspaceDialogRoute(
        {
          path: ':id/warehouses',
          data: { administrationEditor: true, userWarehouseAssignments: true },
          canActivate: [authRouteGuard],
          loadComponent: () =>
            import('./features/administration/user-warehouse-assignments').then(
              (m) => m.UserWarehouseAssignments,
            ),
        },
        $localize`Phân công kho`,
      ),
      workspaceDialogRoute(
        {
          path: ':id/managers',
          data: { managers: true, administrationEditor: true },
          canActivate: [authRouteGuard],
          loadComponent: () => import('./features/administration/editor').then((m) => m.Editor),
        },
        $localize`Phân công quản lý phòng ban`,
      ),
      workspaceDialogRoute(
        {
          path: ':id',
          data: { administrationEditor: true },
          canActivate: [authRouteGuard],
          loadComponent: () => import('./features/administration/editor').then((m) => m.Editor),
        },
        $localize`Thông tin quản trị`,
      ),
    ],
  },
  {
    path: 'forgot-password',
    loadComponent: () => import('./features/auth/recovery').then((m) => m.Recovery),
  },
  {
    path: 'confirm-email',
    loadComponent: () => import('./features/auth/recovery').then((m) => m.Recovery),
  },
  {
    path: 'reset-password',
    loadComponent: () => import('./features/auth/recovery').then((m) => m.Recovery),
  },
  { path: '**', redirectTo: 'login' },
];
