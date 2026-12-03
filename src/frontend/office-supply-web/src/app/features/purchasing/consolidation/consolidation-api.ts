import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { map, of, switchMap, throwError } from 'rxjs';
import {
  BalanceRow,
  InventoryApi,
  InventoryOption,
  InventoryPage,
} from '../../inventory/stock/inventory-api';
import { WarehouseApi } from '../../inventory/warehouses/warehouse-api';

export type FilterKind = 'cycle' | 'department' | 'product';
export type ShortageStatus = 'shortage' | 'covered' | 'all';
export type ShortageSort = 'requisitionNumber' | '-requisitionNumber';
export type ConsolidationPage<T> = InventoryPage<T>;
export type Reference = InventoryOption;

export interface DemandFilters {
  readonly cycleId?: string;
  readonly departmentId?: string;
  readonly productId?: string;
  readonly requisitionId?: string;
  readonly shortageStatus: ShortageStatus;
  readonly sort: ShortageSort;
  readonly page: number;
}

export interface DemandLine {
  readonly requisitionItemId: string;
  readonly requisitionId: string;
  readonly requisitionNumber: string;
  readonly cycleId: string;
  readonly cycleCode: string;
  readonly department: Reference;
  readonly product: Reference;
  readonly unitOfMeasure: Reference;
  readonly requested: string;
  readonly fulfilled: string;
  readonly reserved: string;
  readonly openPurchase: string;
  readonly shortage: string;
  readonly reservationEligibilityIssues: readonly string[];
}

export interface Reservation {
  readonly id: string;
  readonly requisitionItemId: string;
  readonly warehouse: Reference;
  readonly quantity: string;
  readonly consumedQuantity: string;
  readonly releasedQuantity: string;
  readonly activeHeld: string;
  readonly createdAt: string;
  readonly version: string;
}

interface ReservationMutation {
  readonly id: string;
  readonly requisitionItemId: string;
  readonly warehouseId: string;
  readonly quantity: string;
  readonly activeHeld: string;
  readonly version: string;
}

export interface CentralStock {
  readonly warehouse: Reference;
  readonly available: string;
}

export type ReservationIntent =
  | {
      readonly key: string;
      readonly action: 'reserve';
      readonly body: { requisitionItemId: string; warehouseId: string; quantity: string };
    }
  | {
      readonly key: string;
      readonly action: 'release';
      readonly body: { reason: string };
      readonly reservation: Pick<Reservation, 'id' | 'version'>;
    };

@Injectable({ providedIn: 'root' })
export class ConsolidationApi {
  private readonly http = inject(HttpClient);
  private readonly warehouses = inject(WarehouseApi);
  private readonly inventory = inject(InventoryApi);
  private readonly base = '/api/v1/consolidations';

  demand(filters: DemandFilters) {
    const params: Record<string, string | number> = {};
    for (const [key, value] of Object.entries(filters)) {
      if (typeof value === 'number' || typeof value === 'string') params[key] = value;
    }
    return this.http.get<ConsolidationPage<DemandLine>>(`${this.base}/shortages`, { params });
  }

  options(kind: FilterKind, search: string, page: number) {
    return this.http.get<ConsolidationPage<Reference>>(`${this.base}/shortages/options`, {
      params: { kind, search, page },
    });
  }

  history(itemId: string, page: number) {
    return this.http.get<ConsolidationPage<Reservation>>(
      `${this.base}/requisition-items/${encodeURIComponent(itemId)}/reservations`,
      { params: { page, pageSize: 10 } },
    );
  }

  centralStock(productId: string) {
    return this.warehouses
      .list({ page: 1, sort: 'code', kind: 'central', status: 'active', search: '' })
      .pipe(
        switchMap((page) => {
          const warehouse = page.items.find((item) => item.isActive && item.departmentId === null);
          if (!warehouse || page.totalCount !== 1) return of(null);
          return this.inventory.options('warehouse', 'balance', 1, '', warehouse.id).pipe(
            switchMap((scope) => {
              if (!scope.items.some((item) => item.id === warehouse.id)) {
                return throwError(() => new HttpErrorResponse({ status: 403 }));
              }
              return this.inventory
                .list('balance', {
                  page: 1,
                  sort: 'code',
                  warehouseId: warehouse.id,
                  productId,
                })
                .pipe(
                  map((balances): CentralStock => ({
                    warehouse,
                    available:
                      balances.items.find(
                        (item): item is BalanceRow =>
                          item.item.warehouseId === warehouse.id &&
                          item.item.productId === productId &&
                          'available' in item,
                      )?.available ?? '0.000',
                  })),
                );
            }),
          );
        }),
      );
  }

  mutate(intent: ReservationIntent) {
    const path =
      intent.action === 'release'
        ? `${this.base}/reservations/${encodeURIComponent(intent.reservation.id)}/release`
        : `${this.base}/reservations`;
    const headers: Record<string, string> = { 'Idempotency-Key': intent.key };
    if (intent.action === 'release') headers['If-Match'] = `"${intent.reservation.version}"`;
    return this.http
      .get<void>('/api/v1/auth/csrf')
      .pipe(
        switchMap(() =>
          this.http.post<ReservationMutation>(path, intent.body, { headers, observe: 'response' }),
        ),
      );
  }
}
