import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';

export type InventoryView = 'balance' | 'movement';
export type OptionKind = 'warehouse' | 'product';
export type MovementType =
  'Receipt' | 'TransferOut' | 'TransferIn' | 'Issue' | 'StocktakeAdjustment' | 'Reversal';
export type SourceType = 'GoodsReceipt' | 'StockTransfer' | 'StockIssue' | 'Stocktake';

export interface InventoryPage<T> {
  readonly items: readonly T[];
  readonly page: number;
  readonly pageSize: number;
  readonly totalCount: number;
}

export interface InventoryItem {
  readonly warehouseId: string;
  readonly warehouseCode: string;
  readonly warehouseName: string;
  readonly warehouseActive: boolean;
  readonly departmentId: string | null;
  readonly productId: string;
  readonly productCode: string;
  readonly productName: string;
  readonly productActive: boolean;
  readonly unitOfMeasureId: string;
  readonly unitCode: string;
  readonly unitName: string;
}

export interface BalanceRow {
  readonly item: InventoryItem;
  readonly onHand: string;
  readonly reserved: string;
  readonly available: string;
}

export interface MovementRow {
  readonly id: string;
  readonly item: InventoryItem;
  readonly movementType: MovementType;
  readonly quantityDelta: string;
  readonly occurredAt: string;
  readonly sourceType: SourceType;
  readonly reversesMovementId: string | null;
}

export interface InventoryFilters {
  readonly page: number;
  readonly sort: 'code' | '-code' | 'occurredAt' | '-occurredAt';
  readonly warehouseId?: string;
  readonly productId?: string;
  readonly search?: string;
  readonly movementType?: MovementType;
  readonly from?: string;
  readonly to?: string;
}

export interface InventoryOption {
  readonly id: string;
  readonly code: string;
  readonly name: string;
}

@Injectable({ providedIn: 'root' })
export class InventoryApi {
  private readonly http = inject(HttpClient);

  list(view: InventoryView, filters: InventoryFilters) {
    const path = view === 'balance' ? 'stock-balances' : 'stock-movements';
    return this.http.get<InventoryPage<BalanceRow | MovementRow>>(`/api/v1/${path}`, {
      params: this.params(filters),
    });
  }

  options(
    kind: OptionKind,
    view: InventoryView,
    page: number,
    search: string,
    warehouseId?: string,
  ) {
    return this.http.get<InventoryPage<InventoryOption>>('/api/v1/stock-balances/options', {
      params: this.params({ kind, view, page, search, warehouseId }),
    });
  }

  private params(filters: object) {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(filters)) {
      if (typeof value === 'number' || (typeof value === 'string' && value.length)) {
        params = params.set(key, value);
      }
    }
    return params;
  }
}
