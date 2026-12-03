import { HttpErrorResponse, HttpHeaders, HttpResponse } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { describe, expect, it } from 'vitest';
import { canExportVendorList, vendorDownloadError, vendorFile } from './vendor-order-download';

describe('vendor CSV download', () => {
  const contents = new Blob(['PONumber\r\n'], { type: 'text/csv' });
  const buyer = {
    userId: 'buyer',
    displayName: 'Buyer',
    departmentId: null,
    roles: [],
    mustChangePassword: false,
    permissions: ['purchase-orders.view', 'purchase-orders.manage', 'prices.view'].map(
      (permission) => ({
        permission,
        scope: 'All',
      }),
    ),
  };
  const confirmed = {
    id: 'test-po',
    number: 'PO-204201-000001',
    supplierId: 'supplier',
    warehouseId: 'warehouse',
    status: 'Confirmed' as const,
    currency: 'VND',
    orderedAt: '2042-01-01T00:00:00Z',
    expectedDate: null,
    createdAt: '2042-01-01T00:00:00Z',
    version: 'test-version',
  };

  it('shows the action only for an eligible state and all three grants', () => {
    expect(canExportVendorList(buyer, confirmed)).toBe(true);
    expect(canExportVendorList(buyer, { ...confirmed, status: 'Cancelled' })).toBe(false);
    expect(canExportVendorList(buyer, { ...confirmed, orderedAt: null })).toBe(false);
    expect(
      canExportVendorList({ ...buyer, permissions: buyer.permissions.slice(0, 2) }, confirmed),
    ).toBe(false);
    expect(
      canExportVendorList(
        {
          ...buyer,
          permissions: buyer.permissions.map((grant) =>
            grant.permission === 'purchase-orders.view' ? { ...grant, scope: 'Assigned' } : grant,
          ),
        },
        confirmed,
      ),
    ).toBe(false);
  });

  it('uses an attachment filename and rejects unexpected response or filename', () => {
    const packet = (disposition: string, type = 'text/csv; charset=utf-8') =>
      new HttpResponse({
        body: contents,
        headers: new HttpHeaders()
          .set('Content-Type', type)
          .set('Content-Disposition', disposition),
      });
    expect(
      vendorFile(
        packet("attachment; filename=PO-204201-000001.csv; filename*=UTF-8''PO-204201-000001.csv"),
      ),
    ).toEqual({ content: contents, filename: 'PO-204201-000001.csv' });
    expect(vendorFile(packet('attachment; filename="../outside.csv"'))).toBeNull();
    expect(vendorFile(packet('inline; filename=order.csv'))).toBeNull();
    expect(
      vendorFile(packet('attachment; filename=order.csv', 'application/problem+json')),
    ).toBeNull();
  });

  it('decodes a Blob problem as a localized error rather than a file', async () => {
    const error = new HttpErrorResponse({
      status: 409,
      error: Object.assign(new Blob(), {
        text: async () => '{"code":"PO_EXPORT_LIMIT_EXCEEDED"}',
      }),
    });
    expect(await firstValueFrom(vendorDownloadError(error))).toContain('10.000');
  });
});
