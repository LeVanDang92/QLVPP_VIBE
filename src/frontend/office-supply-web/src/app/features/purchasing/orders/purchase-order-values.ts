import { HttpErrorResponse } from '@angular/common/http';
import { CurrentUser } from '../../../core/auth/auth-session';
import { DemandLine } from '../consolidation/consolidation-api';
import { hasAll, canReadQuotes } from '../quotations/purchasing-access';
import { exactDecimal, httpStatus, purchasingError } from '../quotations/purchasing-values';
import { OrderStatus, PurchaseOrder } from './purchase-order-api';

export const canReadOrders = (user: CurrentUser | null) =>
  !!user &&
  !user.mustChangePassword &&
  user.permissions.some(
    (grant) =>
      grant.permission === 'purchase-orders.view' && ['All', 'Assigned'].includes(grant.scope),
  );
export const canManageOrders = (user: CurrentUser | null) => hasAll(user, 'purchase-orders.manage');
export const canDraftOrders = (user: CurrentUser | null) =>
  canManageOrders(user) && hasAll(user, 'prices.view');
export const canSelectDemand = (user: CurrentUser | null) =>
  canDraftOrders(user) && hasAll(user, 'requisitions.consolidate');

export const orderStates: Readonly<Record<OrderStatus, string>> = {
  Draft: $localize`Nháp`,
  Confirmed: $localize`Đã xác nhận`,
  PartiallyReceived: $localize`Đã nhận một phần`,
  Received: $localize`Đã nhận đủ`,
  Closed: $localize`Đã đóng`,
  Cancelled: $localize`Đã hủy`,
};

export function units(value: string): bigint | null {
  if (/^0(?:[.,]0{1,3})?$/.test(value.trim())) return 0n;
  const decimal = exactDecimal(value, 3);
  if (!decimal) return null;
  const [whole, fraction = ''] = decimal.split('.');
  return BigInt(whole + fraction.padEnd(3, '0'));
}

export function quantity(value: bigint): string {
  const digits = value.toString().padStart(4, '0');
  return digits.slice(0, -3) + '.' + digits.slice(-3);
}

export const maximumQuantity = 999999999999999999n;
export const purchasable = (row: DemandLine) =>
  !row.reservationEligibilityIssues.length && (units(row.shortage) ?? 0n) > 0n;

export function visibleOrder(order: PurchaseOrder, user: CurrentUser | null): PurchaseOrder {
  const money = hasAll(user, 'prices.view');
  const quote = money && canReadQuotes(user);
  const allocations = hasAll(user, 'purchase-orders.view');
  return {
    ...order,
    notes: allocations ? order.notes : undefined,
    totalAmount: money ? order.totalAmount : undefined,
    items: order.items.map((item) => ({
      ...item,
      allocations: allocations ? item.allocations : undefined,
      unitPrice: money ? item.unitPrice : undefined,
      lineAmount: money ? item.lineAmount : undefined,
      priceId: money ? item.priceId : undefined,
      quotationItemId: quote ? item.quotationItemId : undefined,
    })),
  };
}

export const uncertain = (error: unknown) => httpStatus(error) === 0 || httpStatus(error) >= 500;

const errors: Readonly<Record<string, string>> = {
  QUOTATION_REQUIRED: $localize`Lần mua đầu cần dòng báo giá đã chấp nhận, còn hạn của nhà cung cấp này.`,
  PO_EFFECTIVE_PRICE_REQUIRED: $localize`Chưa có giá hiệu lực. Hãy chọn báo giá hợp lệ hoặc kiểm tra lịch sử giá.`,
  PO_PRICE_PREVIEW_CHANGED: $localize`Giá hoặc nguồn đã đổi. Mở nháp, chọn lại nguồn giá rõ ràng rồi lưu trước khi xác nhận.`,
  PO_SOURCE_INELIGIBLE: $localize`Nguồn giá không hợp lệ. Kiểm tra hạn, nhà cung cấp, vật phẩm và đơn vị tính.`,
  ALLOCATION_EXCEEDED: $localize`Số lượng vượt phần còn thiếu hiện tại. Tải lại nhu cầu và sửa phân bổ.`,
  ALLOCATION_TOTAL_MISMATCH: $localize`Mỗi dòng mua phải được phân bổ đủ số lượng.`,
  PO_DEMAND_INELIGIBLE: $localize`Nhu cầu không còn đủ điều kiện. Tải lại và kiểm tra vật phẩm, đơn vị hoặc phòng ban.`,
  PO_MASTER_DATA_INELIGIBLE: $localize`Kiểm tra nhà cung cấp và kho trung tâm đang hoạt động.`,
  PO_DOWNSTREAM_BLOCKED: $localize`Không thể hủy vì có dấu vết nhập hàng hoặc chưa thể xác minh dữ liệu nhận.`,
  INVALID_STATE: $localize`Trạng thái đơn đã thay đổi. Hãy tải lại chi tiết.`,
  CONCURRENCY_CONFLICT: $localize`Đơn đã thay đổi ở phiên khác. Tải phiên bản mới và so sánh trước khi gửi lại.`,
  PRECONDITION_REQUIRED: $localize`Thiếu phiên bản đơn. Hãy tải lại chi tiết.`,
};

export function orderError(error: unknown, write = false) {
  if (error instanceof HttpErrorResponse) {
    const code: unknown = error.error?.code;
    if (typeof code === 'string' && Object.hasOwn(errors, code)) return errors[code];
  }
  return purchasingError(error, write);
}
