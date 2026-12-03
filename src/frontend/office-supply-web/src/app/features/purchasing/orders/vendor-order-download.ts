import { HttpErrorResponse, HttpResponse } from '@angular/common/http';
import { catchError, from, map, of } from 'rxjs';
import { CurrentUser } from '../../../core/auth/auth-session';
import { hasAll } from '../quotations/purchasing-access';
import { OrderSummary } from './purchase-order-api';
import { orderError } from './purchase-order-values';

export const canExportVendorList = (user: CurrentUser | null, order: OrderSummary | null) =>
  !!order?.orderedAt &&
  ['Confirmed', 'PartiallyReceived', 'Received', 'Closed'].includes(order.status) &&
  hasAll(user, 'purchase-orders.view') &&
  hasAll(user, 'purchase-orders.manage') &&
  hasAll(user, 'prices.view');

export function vendorFile(response: HttpResponse<Blob>) {
  const content = response.body;
  const mediaType = response.headers.get('Content-Type')?.split(';')[0].trim().toLowerCase();
  const disposition = response.headers.get('Content-Disposition') ?? '';
  const filename = /;\s*filename="?([a-z0-9-]{1,40}\.csv)"?(?:;|$)/i.exec(disposition)?.[1];
  return response.ok &&
    content?.size &&
    mediaType === 'text/csv' &&
    /^attachment\s*;/i.test(disposition) &&
    filename
    ? { content, filename }
    : null;
}

export function saveVendorFile(content: Blob, filename: string) {
  const url = URL.createObjectURL(content);
  const link = document.createElement('a');
  link.href = url;
  link.download = filename;
  document.body.append(link);
  try {
    link.click();
  } finally {
    link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  }
}

const messages: Readonly<Record<string, string>> = {
  PO_EXPORT_INELIGIBLE: $localize`Trạng thái hiện tại không cho phép xuất. Hãy tải lại chi tiết đơn.`,
  PO_EXPORT_DATA_INCONSISTENT: $localize`Dữ liệu đơn mua hoặc đơn vị lịch sử chưa nhất quán. Hãy kiểm tra đơn trước khi xuất.`,
  PO_EXPORT_LIMIT_EXCEEDED: $localize`Đơn vượt giới hạn xuất 10.000 dòng hoặc 5 MiB. Hãy liên hệ người phụ trách để xử lý đơn này.`,
};

export function vendorDownloadError(error: unknown) {
  if (error instanceof HttpErrorResponse && error.error instanceof Blob) {
    const fallback = orderError(error);
    return from(error.error.text()).pipe(
      map((value) => {
        const problem: { code?: unknown } | null = JSON.parse(value);
        const code = problem?.code;
        return typeof code === 'string' && Object.hasOwn(messages, code)
          ? messages[code]
          : fallback;
      }),
      catchError(() => of(fallback)),
    );
  }
  return of(orderError(error));
}
