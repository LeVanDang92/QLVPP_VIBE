import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { switchMap } from 'rxjs';

export type RequisitionStatus =
  | 'Draft'
  | 'PendingApproval'
  | 'Approved'
  | 'Rejected'
  | 'Returned'
  | 'Cancelled'
  | 'PartiallyFulfilled'
  | 'Fulfilled';

export interface RequisitionSummary {
  readonly id: string;
  readonly number: string;
  readonly cycleId: string;
  readonly cycleCode: string;
  readonly departmentId: string;
  readonly departmentCode: string;
  readonly departmentName: string;
  readonly requestedBy: string;
  readonly assignedApproverId: string | null;
  readonly status: RequisitionStatus;
  readonly createdAt: string;
  readonly updatedAt: string | null;
  readonly version: string;
}

export interface RequisitionLine {
  readonly id: string;
  readonly productId: string;
  readonly productCode: string;
  readonly productName: string;
  readonly unitOfMeasureId: string;
  readonly unitCode: string;
  readonly unitName: string;
  readonly quantity: string;
  readonly reason: string | null;
  readonly canChangeLine: boolean;
}

export interface ApprovalHistoryEntry {
  readonly actorId: string;
  readonly fromStatus: RequisitionStatus;
  readonly toStatus: RequisitionStatus;
  readonly reason: string | null;
  readonly occurredAt: string;
}

export type ApprovalDecision = 'approve' | 'reject' | 'return';
export type RequisitionAction = ApprovalDecision | 'submit' | 'edit-returned' | 'cancel';

export interface Requisition extends RequisitionSummary {
  readonly submittedAt: string | null;
  readonly approvalHistory: readonly ApprovalHistoryEntry[];
  readonly notes: string | null;
  readonly items: readonly RequisitionLine[];
}

export interface RequisitionInput {
  readonly notes: string | null;
  readonly items: readonly { productId: string; quantity: string; reason: string | null }[];
}

export interface RequisitionQuery {
  readonly page: number;
  readonly mine: boolean;
  readonly assignedToMe?: boolean;
  readonly search: string;
  readonly cycleId: string;
  readonly status: RequisitionStatus | '';
  readonly sort: 'createdAt' | '-createdAt' | 'number' | '-number';
}

export interface RequisitionPage {
  readonly items: readonly RequisitionSummary[];
  readonly page: number;
  readonly pageSize: number;
  readonly totalCount: number;
}

@Injectable({ providedIn: 'root' })
export class RequisitionApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/v1/requisitions';

  list(query: RequisitionQuery) {
    const params: Record<string, string | number | boolean> = {
      page: query.page,
      sort: query.sort,
      mine: query.mine,
    };
    if (query.search) params['search'] = query.search;
    if (query.status) params['status'] = query.status;
    if (query.cycleId) params['cycleId'] = query.cycleId;
    if (query.assignedToMe) params['assignedToMe'] = true;
    return this.http.get<RequisitionPage>(this.base, { params });
  }

  find(id: string) {
    return this.http.get<Requisition>(`${this.base}/${encodeURIComponent(id)}`);
  }

  department() {
    return this.http.get<{ items: readonly { id: string; name: string }[] }>(
      '/api/v1/departments',
      { params: { options: true } },
    );
  }

  create(body: RequisitionInput & { cycleId: string; departmentId: string }, key: string) {
    return this.mutate('POST', this.base, body, { 'Idempotency-Key': key });
  }

  update(draft: Requisition, body: RequisitionInput) {
    return this.mutate('PUT', `${this.base}/${encodeURIComponent(draft.id)}`, body, {
      'If-Match': `"${draft.version}"`,
    });
  }

  workflow(draft: Requisition, action: RequisitionAction, reason: string | null, key: string) {
    return this.mutate(
      'POST',
      `${this.base}/${encodeURIComponent(draft.id)}/${action}`,
      { reason },
      {
        'If-Match': `"${draft.version}"`,
        'Idempotency-Key': key,
      },
    );
  }

  private mutate(
    method: 'POST' | 'PUT',
    url: string,
    body: RequisitionInput | { reason: string | null },
    headers: Record<string, string>,
  ) {
    return this.http
      .get<void>('/api/v1/auth/csrf')
      .pipe(switchMap(() => this.http.request<Requisition>(method, url, { body, headers })));
  }
}

export const requisitionLabels: Record<RequisitionStatus, string> = {
  Draft: $localize`Bản nháp`,
  PendingApproval: $localize`Chờ phê duyệt`,
  Approved: $localize`Đã duyệt`,
  Rejected: $localize`Từ chối`,
  Returned: $localize`Trả về chỉnh sửa`,
  Cancelled: $localize`Đã hủy`,
  PartiallyFulfilled: $localize`Đã đáp ứng một phần`,
  Fulfilled: $localize`Đã đáp ứng`,
};

export function requisitionError(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    switch (error.error?.code) {
      case 'ACTIVE_REQUISITION_EXISTS':
        return $localize`Phòng ban đã có yêu cầu đang hiệu lực cho kỳ này.`;
      case 'DEADLINE_EXCEEDED':
        return $localize`Kỳ đặt hàng đã hết hạn.`;
      case 'INVALID_STATE':
        return $localize`Kỳ hoặc bản nháp hiện không cho phép lưu.`;
      case 'REQUISITION_DOWNSTREAM_BLOCKED':
        return $localize`Chưa thể hủy vì không xác minh được yêu cầu có liên kết giữ hàng, mua hàng hoặc xuất kho. Hãy liên hệ bộ phận phụ trách để kiểm tra.`;
      case 'IDEMPOTENCY_CONFLICT':
        return $localize`Nội dung đã thay đổi. Hãy kiểm tra lại trước khi lưu.`;
      case 'NO_ELIGIBLE_APPROVER':
        return $localize`Phòng ban chưa có người duyệt hợp lệ. Hãy liên hệ quản trị viên để kiểm tra phân công.`;
      case 'AMBIGUOUS_APPROVER':
        return $localize`Phòng ban có nhiều người duyệt hợp lệ. Hãy liên hệ quản trị viên để xác định người duyệt.`;
      case 'REQUISITION_ITEMS_NOT_SUBMITTABLE':
        return $localize`Vật phẩm hoặc đơn vị tính không còn hợp lệ. Hãy sửa bản nháp trước khi gửi duyệt.`;
    }
    switch (error.status) {
      case 400:
        return $localize`Kiểm tra số lượng, lý do và đơn vị tính. Dòng có vật phẩm hoặc đơn vị đã thay đổi chỉ được giữ nguyên hoặc xóa.`;
      case 403:
        return $localize`Bạn không có quyền thực hiện thao tác này.`;
      case 404:
        return $localize`Không tìm thấy dữ liệu trong phạm vi của bạn.`;
      case 412:
        return $localize`Bản nháp đã thay đổi. Hãy đối chiếu với phiên bản mới.`;
    }
  }
  return $localize`Không thể hoàn tất thao tác. Vui lòng thử lại.`;
}
