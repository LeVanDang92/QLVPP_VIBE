import { inject, Injectable } from '@angular/core';
import { catchError, from, map, mergeMap, Observable, of, toArray } from 'rxjs';
import { AuthSession } from '../../../core/auth/auth-session';
import { categoryAccess } from '../../catalog/categories/category-access';
import { ProductApi } from '../../catalog/products/product-api';
import { WarehouseApi } from '../../inventory/warehouses/warehouse-api';
import { canViewWarehouses } from '../../inventory/warehouses/warehouse-access';
import { SupplierApi } from '../../suppliers/supplier-api';
import { supplierAccess } from '../../suppliers/supplier-access';
import { OrderSummary } from './purchase-order-api';
import { Reference } from '../quotations/purchasing-picker';

@Injectable({ providedIn: 'root' })
export class PurchaseOrderDirectory {
  private readonly auth = inject(AuthSession);
  private readonly suppliers = inject(SupplierApi);
  private readonly warehouses = inject(WarehouseApi);
  private readonly products = inject(ProductApi);

  labels(orders: readonly OrderSummary[], products: readonly string[] = []) {
    const user = this.auth.user();
    const requests: Observable<Reference>[] = [
      ...(supplierAccess(user, 'suppliers.view')
        ? [...new Set(orders.map((order) => order.supplierId))].map((id) => this.suppliers.get(id))
        : []),
      ...(canViewWarehouses(user)
        ? [...new Set(orders.map((order) => order.warehouseId))].map((id) =>
            this.warehouses.get(id),
          )
        : []),
      ...(categoryAccess(user, 'catalog.view')
        ? [...new Set(products)].map((id) => this.products.get(id))
        : []),
    ];
    return from(requests).pipe(
      mergeMap(
        (request) =>
          request.pipe(
            map((row) => [row.id, `${row.code} · ${row.name}`] as const),
            catchError(() => of(null)),
          ),
        6,
      ),
      toArray(),
      map((pairs) => new Map(pairs.filter((pair) => pair !== null))),
    );
  }
}
