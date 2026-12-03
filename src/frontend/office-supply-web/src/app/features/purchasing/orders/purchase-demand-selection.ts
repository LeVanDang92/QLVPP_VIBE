import { effect, inject, Injectable, signal } from '@angular/core';
import { from, map, mergeMap, toArray } from 'rxjs';
import { AuthSession } from '../../../core/auth/auth-session';
import { ConsolidationApi, DemandLine } from '../consolidation/consolidation-api';
import { canSelectDemand, purchasable } from './purchase-order-values';

export interface SelectedDemand {
  readonly row: DemandLine;
  readonly available: boolean;
}

@Injectable({ providedIn: 'root' })
export class PurchaseDemandSelection {
  private readonly auth = inject(AuthSession);
  private readonly api = inject(ConsolidationApi);
  private readonly selected = signal<readonly SelectedDemand[]>([]);
  readonly rows = this.selected.asReadonly();

  constructor() {
    let owner: string | undefined;
    effect(() => {
      const user = this.auth.user();
      if (owner !== user?.userId || !canSelectDemand(user)) this.clear();
      owner = user?.userId;
    });
  }

  toggle(row: DemandLine) {
    if (!canSelectDemand(this.auth.user())) return;
    const id = row.requisitionItemId;
    this.selected.update((current) =>
      current.some((entry) => entry.row.requisitionItemId === id)
        ? current.filter((entry) => entry.row.requisitionItemId !== id)
        : purchasable(row)
          ? [...current, { row, available: true }]
          : current,
    );
  }

  clear() {
    this.selected.set([]);
  }

  remove(ids: readonly string[]) {
    this.selected.update((current) =>
      current.filter((entry) => !ids.includes(entry.row.requisitionItemId)),
    );
  }

  verify(rows: readonly DemandLine[]) {
    return from(rows).pipe(
      mergeMap(
        (row) =>
          this.api
            .demand({
              requisitionId: row.requisitionId,
              productId: row.product.id,
              page: 1,
              shortageStatus: 'all',
              sort: 'requisitionNumber',
            })
            .pipe(
              map((page): SelectedDemand => {
                const latest = page.items.find(
                  (item) => item.requisitionItemId === row.requisitionItemId,
                );
                return { row: latest ?? row, available: !!latest && purchasable(latest) };
              }),
            ),
        6,
      ),
      toArray(),
    );
  }

  apply(results: readonly SelectedDemand[]) {
    if (!canSelectDemand(this.auth.user())) return;
    const byId = new Map(results.map((entry) => [entry.row.requisitionItemId, entry]));
    this.selected.update((current) =>
      current.map((entry) => byId.get(entry.row.requisitionItemId) ?? entry),
    );
  }
}
