import { Injectable, computed, inject } from '@angular/core';
import { AuthSession } from './core/auth/auth-session';
import { authorizedDirectories } from './features/administration/directories';
import { categoryAccess } from './features/catalog/categories/category-access';
import { canViewInventory } from './features/inventory/stock/inventory-access';
import { canViewWarehouses } from './features/inventory/warehouses/warehouse-access';
import { canConsolidate } from './features/purchasing/consolidation/consolidation-access';
import { canReadOrders } from './features/purchasing/orders/purchase-order-values';
import { canReadQuotes, canUsePrices } from './features/purchasing/quotations/purchasing-access';
import { canViewCycles } from './features/requests/cycles/cycle-access';
import { canViewRequisitions } from './features/requests/requisitions/requisition-access';
import { supplierAccess } from './features/suppliers/supplier-access';

export interface WorkspaceLink {
  readonly label: string;
  readonly path: string;
}

interface WorkspaceGroup {
  readonly key: string;
  readonly label: string;
  readonly description: string;
  readonly links: readonly WorkspaceLink[];
}

@Injectable({ providedIn: 'root' })
export class WorkspaceNavigation {
  private readonly session = inject(AuthSession);

  readonly groups = computed<readonly WorkspaceGroup[]>(() => {
    const user = this.session.user();
    if (!user || user.mustChangePassword) return [];

    const groups: WorkspaceGroup[] = [
      {
        key: 'requests',
        label: $localize`Yêu cầu`,
        description: $localize`Lập yêu cầu vật phẩm, theo dõi kỳ đặt hàng và xử lý phê duyệt.`,
        links: [
          ...(canViewRequisitions(user)
            ? [{ label: $localize`Yêu cầu vật phẩm`, path: '/requests/requisitions' }]
            : []),
          ...(canViewCycles(user)
            ? [{ label: $localize`Kỳ đặt hàng`, path: '/requests/cycles' }]
            : []),
        ],
      },
      {
        key: 'purchasing',
        label: $localize`Mua hàng`,
        description: $localize`Theo dõi nhu cầu đã duyệt và danh mục nhà cung cấp.`,
        links: [
          ...(canConsolidate(user)
            ? [{ label: $localize`Tổng hợp nhu cầu`, path: '/purchasing/consolidation' }]
            : []),
          ...(canReadOrders(user)
            ? [{ label: $localize`Đơn mua hàng`, path: '/purchasing/purchase-orders' }]
            : []),
          ...(supplierAccess(user, 'suppliers.view')
            ? [{ label: $localize`Nhà cung cấp`, path: '/suppliers' }]
            : []),
          ...(canReadQuotes(user)
            ? [{ label: $localize`Báo giá`, path: '/purchasing/quotations' }]
            : []),
        ],
      },
      {
        key: 'inventory',
        label: $localize`Kho vận`,
        description: $localize`Tra cứu số dư, lịch sử biến động và thông tin kho.`,
        links: [
          ...(canViewInventory(user)
            ? [
                { label: $localize`Tồn kho vật phẩm`, path: '/inventory/stock-balances' },
                { label: $localize`Lịch sử biến động tồn kho`, path: '/inventory/stock-movements' },
              ]
            : []),
          ...(canViewWarehouses(user)
            ? [{ label: $localize`Kho`, path: '/inventory/warehouses' }]
            : []),
        ],
      },
      {
        key: 'catalog',
        label: $localize`Danh mục`,
        description: $localize`Tra cứu và quản lý vật phẩm, nhóm vật phẩm và đơn vị tính.`,
        links: [
          ...(categoryAccess(user, 'catalog.view')
            ? [
                { label: $localize`Vật phẩm`, path: '/catalog/products' },
                { label: $localize`Danh mục vật phẩm`, path: '/catalog/categories' },
                { label: $localize`Đơn vị tính`, path: '/catalog/units' },
              ]
            : []),
          ...(canUsePrices(user)
            ? [{ label: $localize`Lịch sử giá`, path: '/catalog/supplier-prices' }]
            : []),
        ],
      },
      {
        key: 'administration',
        label: $localize`Quản trị`,
        description: $localize`Quản lý tài khoản, cơ cấu tổ chức và nhật ký kiểm toán.`,
        links: authorizedDirectories(user).map(({ key, label }) => ({
          label,
          path: '/administration/' + key,
        })),
      },
    ];
    return groups.filter(({ links }) => links.length > 0);
  });
}
