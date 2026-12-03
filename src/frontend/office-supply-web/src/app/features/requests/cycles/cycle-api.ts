import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { switchMap } from 'rxjs';

export type CycleStatus = 'Draft' | 'Open' | 'Closed';
export type CycleSort = 'code' | '-code' | 'deadlineAt' | '-deadlineAt';
export type CycleAction = 'open' | 'close' | 'reopen' | 'extend-deadline';
export interface CycleDraft {
  readonly code: string;
  readonly deadlineAt: string;
}

export interface OrderCycle {
  readonly id: string;
  readonly code: string;
  readonly deadlineAt: string;
  readonly status: CycleStatus;
  readonly reopenedReason: string | null;
  readonly createdAt: string;
  readonly updatedAt: string | null;
  readonly version: string;
}

export interface CyclePage {
  readonly items: readonly OrderCycle[];
  readonly page: number;
  readonly pageSize: number;
  readonly totalCount: number;
}

export interface CycleQuery {
  readonly page: number;
  readonly search: string;
  readonly status: CycleStatus | '';
  readonly sort: CycleSort;
}

@Injectable({ providedIn: 'root' })
export class CycleApi {
  private readonly http = inject(HttpClient);
  private readonly url = '/api/v1/order-cycles';

  list(query: CycleQuery) {
    const params: Record<string, string> = { page: String(query.page), sort: query.sort };
    if (query.search) params['search'] = query.search;
    if (query.status) params['status'] = query.status;
    return this.http.get<CyclePage>(this.url, { params });
  }

  find(id: string) {
    return this.http.get<OrderCycle>(`${this.url}/${id}`);
  }

  save(body: CycleDraft, cycle?: OrderCycle, key?: string) {
    return this.mutate(
      cycle ? 'PUT' : 'POST',
      cycle ? `${this.url}/${cycle.id}` : this.url,
      body,
      cycle?.version,
      key,
    );
  }

  act(
    cycle: OrderCycle,
    action: CycleAction,
    body: { reason?: string; deadlineAt?: string },
    key: string,
  ) {
    return this.mutate('POST', `${this.url}/${cycle.id}/${action}`, body, cycle.version, key);
  }

  private mutate(method: string, url: string, body: object, version?: string, key?: string) {
    const headers: Record<string, string> = {};
    if (version) headers['If-Match'] = `"${version}"`;
    if (key) headers['Idempotency-Key'] = key;
    return this.http
      .get<void>('/api/v1/auth/csrf')
      .pipe(switchMap(() => this.http.request<OrderCycle>(method, url, { body, headers })));
  }
}

export class CycleMutationKey {
  private previous?: string;
  private key = '';

  for(body: object) {
    const fingerprint = JSON.stringify(body);
    if (this.previous !== fingerprint) {
      this.previous = fingerprint;
      this.key = crypto.randomUUID();
    }
    return this.key;
  }
}

export const cycleLabels: Record<CycleStatus, string> = {
  Draft: $localize`Bản nháp`,
  Open: $localize`Đang mở`,
  Closed: $localize`Đã đóng`,
};

export function cycleError(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    switch (error.error?.code) {
      case 'DUPLICATE_VALUE':
        return $localize`Mã kỳ đặt hàng đã tồn tại.`;
      case 'INVALID_STATE':
        return $localize`Trạng thái hiện tại không cho phép thao tác này.`;
      case 'DEADLINE_EXCEEDED':
        return $localize`Hạn gửi yêu cầu phải sau thời điểm hiện tại.`;
      case 'DEADLINE_NOT_EXTENDED':
        return $localize`Hạn gia hạn phải sau hạn hiện tại.`;
      case 'IDEMPOTENCY_CONFLICT':
        return $localize`Mã thao tác đã được dùng cho nội dung khác.`;
    }
    switch (error.status) {
      case 400:
        return $localize`Kiểm tra lại thông tin đã nhập.`;
      case 403:
        return $localize`Bạn không có quyền thực hiện thao tác này.`;
      case 404:
        return $localize`Không tìm thấy kỳ đặt hàng.`;
      case 412:
      case 428:
        return $localize`Hãy tải phiên bản mới và đối chiếu trước khi lưu.`;
    }
  }
  return $localize`Không thể hoàn tất thao tác. Vui lòng thử lại.`;
}
