import { HttpErrorResponse } from '@angular/common/http';
import { AbstractControl } from '@angular/forms';
import { AuthSession } from '../../../core/auth/auth-session';

export const businessDay = () =>
  new Intl.DateTimeFormat('sv-SE', {
    timeZone: 'Asia/Ho_Chi_Minh',
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  }).format(new Date());

export function displayDate(value: string | null): string {
  return value ? value.split('-').reverse().join('/') : '—';
}

export function exactDecimal(value: string, scale: 3 | 4): string | null {
  const match = /^(\d+)(?:[.,](\d+))?$/.exec(value.trim());
  if (!match) return null;
  const whole = match[1].replace(/^0+(?=\d)/, '');
  const fraction = match[2] ?? '';
  if (whole.length > 15 || fraction.length > scale || !/[1-9]/.test(whole + fraction)) return null;
  return fraction ? whole + '.' + fraction : whole;
}

export const decimalValidator = (scale: 3 | 4) => (control: AbstractControl<string>) =>
  exactDecimal(control.value, scale) ? null : { decimal: true };

export function displayDecimal(value: string | undefined): string {
  if (value === undefined) return '—';
  const [whole, part] = value.split('.');
  return whole.replace(/\B(?=(\d{3})+(?!\d))/g, '.') + (part ? ',' + part : '');
}

export function httpStatus(error: unknown): number {
  return error instanceof HttpErrorResponse ? error.status : 0;
}

export function refreshAccess(auth: AuthSession): void {
  auth.refresh().subscribe({ error: () => undefined });
}

const businessErrors: Readonly<Record<string, string>> = {
  INVALID_STATE: $localize`Trạng thái đã thay đổi. Hãy tải lại báo giá.`,
  QUOTATION_INCOMPLETE: $localize`Báo giá cần có ít nhất một dòng vật phẩm hợp lệ.`,
  QUOTATION_EXPIRED: $localize`Báo giá đã hết hạn theo ngày Việt Nam.`,
  QUOTATION_MASTER_DATA_INELIGIBLE: $localize`Hãy kiểm tra nhà cung cấp, vật phẩm và đơn vị cơ sở hiện hành.`,
  PRICE_PERIOD_CONFLICT: $localize`Ngày hiệu lực phải sau mốc bắt đầu cuối cùng, kể cả kỳ đã lập lịch.`,
  PRICE_PERIOD_INCONSISTENT: $localize`Lịch sử giá đang có kỳ chồng lấn. Hãy liên hệ quản trị để kiểm tra dữ liệu.`,
  PRICE_BACKDATED: $localize`Ngày hiệu lực phải từ hôm nay theo giờ Việt Nam.`,
  PRICE_MASTER_DATA_INELIGIBLE: $localize`Nhà cung cấp, vật phẩm và đơn vị cơ sở phải còn hoạt động.`,
  PRICE_QUOTATION_INELIGIBLE: $localize`Hãy chọn dòng báo giá đã chấp nhận, còn hạn và khớp vật phẩm, đơn vị và giá.`,
  IDEMPOTENCY_CONFLICT: $localize`Yêu cầu trùng mã với một thao tác khác. Hãy tải lại dữ liệu trước khi gửi lại.`,
};

export function purchasingError(error: unknown, mutation = false): string {
  if (error instanceof HttpErrorResponse) {
    const code: unknown = error.error?.code;
    if (typeof code === 'string' && Object.hasOwn(businessErrors, code))
      return businessErrors[code];
    if ([401, 403, 404].includes(error.status))
      return $localize`Dữ liệu không còn khả dụng hoặc bạn không có quyền truy cập.`;
    if (error.status === 400) {
      const errors: unknown = error.error?.errors;
      if (errors && typeof errors === 'object') {
        const fields = Object.keys(errors).slice(0, 8).join(', ');
        if (fields) return $localize`Hãy kiểm tra các trường: ${fields}.`;
      }
      return $localize`Dữ liệu không hợp lệ. Hãy kiểm tra các trường trong biểu mẫu.`;
    }
    if (error.status === 412)
      return $localize`Bản ghi đã thay đổi. Hãy tải phiên bản hiện tại để so sánh.`;
    if (error.status === 428) return $localize`Thiếu phiên bản báo giá. Hãy tải lại dữ liệu.`;
    if (error.status === 409)
      return $localize`Dữ liệu xung đột với trạng thái hiện tại. Hãy kiểm tra và thử lại.`;
  }
  return mutation
    ? $localize`Chưa xác nhận được kết quả. Thử lại giữ nguyên yêu cầu đã gửi.`
    : $localize`Không tải được dữ liệu. Hãy thử tải lại.`;
}

export class PostIntent<T> {
  private current?: { signature: string; key: string; body: T };
  prepare(body: T) {
    const signature = JSON.stringify(body);
    if (this.current?.signature !== signature)
      this.current = { signature, key: crypto.randomUUID(), body };
    return this.current;
  }
  clear() {
    this.current = undefined;
  }
}
