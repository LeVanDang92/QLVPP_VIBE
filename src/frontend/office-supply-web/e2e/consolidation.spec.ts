import { expect, test } from '@playwright/test';

test('shows actionable inventory and demand conflicts and clears data after consolidation access is revoked', async ({
  page,
}) => {
  const product = { id: 'product-1', code: 'PEN', name: 'Bút' };
  const warehouse = {
    id: 'central-1',
    code: 'CENTRAL',
    name: 'Kho trung tâm',
    departmentId: null,
    isActive: true,
  };
  const demand = {
    requisitionItemId: 'line-1',
    requisitionId: 'req-1',
    requisitionNumber: 'REQ-EXAMPLE',
    cycleId: 'cycle-1',
    cycleCode: '2035-12',
    department: { id: 'department-1', code: 'D1', name: 'Phòng 1' },
    product,
    unitOfMeasure: { id: 'unit-1', code: 'PCS', name: 'Cái' },
    requested: '10.000',
    fulfilled: '0.000',
    reserved: '0.000',
    openPurchase: '0.000',
    shortage: '10.000',
    reservationEligibilityIssues: [],
  };
  const pageOf = (items: readonly unknown[]) => ({
    items,
    page: 1,
    pageSize: 25,
    totalCount: items.length,
  });
  let conflict = 'INSUFFICIENT_STOCK';
  let access = true;
  await page.route('**/api/v1/**', async (route) => {
    const path = new URL(route.request().url()).pathname;
    if (path.endsWith('/auth/me'))
      return route.fulfill({
        json: {
          userId: 'buyer',
          displayName: 'Purchasing',
          departmentId: null,
          roles: [],
          permissions: [
            { permission: 'requisitions.consolidate', scope: 'All' },
            { permission: 'inventory.view', scope: 'All' },
          ],
          mustChangePassword: false,
        },
      });
    if (path.endsWith('/auth/csrf')) return route.fulfill({ status: 204 });
    if (path.endsWith('/shortages'))
      return access ? route.fulfill({ json: pageOf([demand]) }) : route.fulfill({ status: 403 });
    if (path.includes('/requisition-items/')) return route.fulfill({ json: pageOf([]) });
    if (path.endsWith('/warehouses') || path.endsWith('/stock-balances/options'))
      return route.fulfill({ json: pageOf([warehouse]) });
    if (path.endsWith('/stock-balances'))
      return route.fulfill({
        json: pageOf([
          {
            item: { warehouseId: warehouse.id, productId: product.id },
            onHand: '10.000',
            reserved: '0.000',
            available: '10.000',
          },
        ]),
      });
    if (path.endsWith('/reservations'))
      return route.fulfill({ status: 409, json: { code: conflict } });
    return route.continue();
  });
  await page.goto('/purchasing/consolidation');
  await page.getByRole('button', { name: 'Xem giữ hàng' }).click();
  await confirmReserve();
  await expect(page.getByRole('dialog').getByRole('alert')).toContainText('Tồn khả dụng không đủ');
  await page.getByRole('dialog').getByRole('button', { name: 'Tải lại dữ liệu' }).click();
  conflict = 'ALLOCATION_EXCEEDED';
  await confirmReserve();
  await expect(page.getByRole('dialog').getByRole('alert')).toContainText('vượt nhu cầu còn thiếu');
  await page.getByRole('dialog').getByRole('button', { name: 'Tải lại dữ liệu' }).click();
  await expect(page.getByRole('table', { name: 'Nhu cầu đã duyệt' })).toBeVisible();
  access = false;
  await page.getByRole('button', { name: 'Tải lại dữ liệu', exact: true }).click();
  await expect(page.getByRole('alert')).toContainText('không còn quyền điều phối');
  await expect(page.getByText('REQ-EXAMPLE', { exact: true })).toHaveCount(0);

  async function confirmReserve() {
    await page.getByRole('button', { name: 'Giữ hàng', exact: true }).click();
    await page
      .getByRole('dialog')
      .getByLabel(/Số lượng giữ/)
      .fill('1,001');
    await page.getByRole('dialog').getByRole('button', { name: 'Xác nhận giữ' }).click();
  }
});
