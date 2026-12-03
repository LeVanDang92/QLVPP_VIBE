import { expect, test } from '@playwright/test';

const warehouseId = '019d0010-0000-7000-8000-000000000001';
const productId = '019d0010-0000-7000-8000-000000000002';
const item = {
  warehouseId,
  warehouseCode: 'WH-A',
  warehouseName: 'Kho được phân công',
  departmentId: null,
  warehouseActive: true,
  productId,
  productCode: 'PEN',
  productName: 'Bút thử',
  productActive: true,
  unitOfMeasureId: '019d0010-0000-7000-8000-000000000003',
  unitCode: 'PCS',
  unitName: 'Cái',
};
const user = {
  userId: '019d0010-0000-7000-8000-000000000004',
  departmentId: null,
  displayName: 'Inventory QA',
  roles: [],
  mustChangePassword: false,
};

test('loads scoped inventory filters, formats exact decimals, pages and displays Vietnam history', async ({
  page,
}) => {
  await page.route('**/api/v1/auth/me', (route) =>
    route.fulfill({
      json: { ...user, permissions: [{ permission: 'inventory.view', scope: 'Assigned' }] },
    }),
  );
  await page.route('**/api/v1/stock-balances/options?*', (route) => {
    const filters = new URL(route.request().url()).searchParams;
    if (filters.get('kind') === 'product') expect(filters.get('warehouseId')).toBe(warehouseId);
    return route.fulfill({
      json: {
        items:
          filters.get('kind') === 'warehouse'
            ? [{ id: warehouseId, code: 'WH-A', name: 'Kho được phân công' }]
            : [{ id: productId, code: 'PEN', name: 'Bút thử' }],
        page: 1,
        pageSize: 25,
        totalCount: 1,
      },
    });
  });
  let slowStarted: () => void = () => undefined;
  const oldStarted = new Promise<void>((resolve) => {
    slowStarted = resolve;
  });
  await page.route(/\/api\/v1\/stock-balances\?/, async (route) => {
    const filters = new URL(route.request().url()).searchParams;
    const search = filters.get('search');
    if (search === 'cũ') {
      slowStarted();
      await new Promise((resolve) => setTimeout(resolve, 900));
    }
    const pageNumber = Number(filters.get('page'));
    return route.fulfill({
      json: {
        items: [
          {
            item: { ...item, productName: search === 'cũ' ? 'Kết quả cũ' : 'Bút thử' },
            onHand: pageNumber === 1 ? '999999999999999.999' : '2.125',
            reserved: '0.001',
            available: pageNumber === 1 ? '999999999999999.998' : '2.124',
          },
        ],
        page: pageNumber,
        pageSize: 1,
        totalCount: 2,
      },
    });
  });
  await page.route('**/api/v1/stock-movements?*', (route) => {
    const filters = new URL(route.request().url()).searchParams;
    return route.fulfill({
      json: {
        items: [
          {
            id: '019d0010-0000-7000-8000-000000000005',
            item,
            movementType: 'Issue',
            quantityDelta: '-1.250',
            occurredAt: '2035-11-30T17:00:00+00:00',
            sourceType: 'StockIssue',
            reversesMovementId: null,
          },
        ],
        page: Number(filters.get('page')),
        pageSize: 25,
        totalCount: 1,
      },
    });
  });

  await page.goto('/account');
  await page.getByRole('link', { name: 'Tồn kho vật phẩm' }).click();
  await expect(page.getByRole('cell', { name: '999999999999999,998' })).toBeVisible();
  await page.getByRole('button', { name: 'Chọn kho' }).click();
  await expect(page.getByRole('button', { name: /WH-A.*Kho được phân công/ })).toBeVisible();
  await page.getByRole('button', { name: /WH-A.*Kho được phân công/ }).click();
  await page.getByRole('button', { name: 'Chọn vật phẩm' }).click();
  await page.getByRole('button', { name: /PEN.*Bút thử/ }).click();
  const search = page.getByRole('searchbox', { name: 'Tìm theo mã hoặc tên vật phẩm' });
  await search.fill('cũ');
  await oldStarted;
  const fresh = page.waitForResponse((response) => {
    const query = new URL(response.url()).searchParams;
    return (
      query.get('search') === 'bút' &&
      query.get('warehouseId') === warehouseId &&
      query.get('productId') === productId
    );
  });
  await search.fill('bút');
  await fresh;
  await page.getByRole('button', { name: 'Trang sau' }).click();
  await expect(page.getByRole('cell', { name: '2,124' })).toBeVisible();
  await expect(page.getByText('Kết quả cũ')).toHaveCount(0);
  await page.getByRole('button', { name: 'Tải lại' }).click();
  await expect(page.getByRole('cell', { name: '2,124' })).toBeVisible();

  await page.getByRole('main').getByRole('link', { name: 'Lịch sử biến động tồn kho' }).click();
  await expect(page.getByRole('cell', { name: '01/12/2035 00:00:00' })).toBeVisible();
  await expect(page.getByRole('cell', { name: '-1,250', exact: true })).toBeVisible();
  await expect(page.getByRole('cell', { name: 'Phiếu xuất kho', exact: true })).toBeVisible();
  await page.getByLabel('Từ ngày (giờ Việt Nam)').fill('2035-12-01');
  const ranged = page.waitForRequest((request) => {
    const url = new URL(request.url());
    return (
      url.pathname.endsWith('/stock-movements') &&
      url.searchParams.get('from') === '2035-12-01' &&
      url.searchParams.get('to') === '2035-12-02'
    );
  });
  await page.getByLabel('Đến trước ngày (giờ Việt Nam)').fill('2035-12-02');
  await ranged;
  await expect(page.getByRole('button', { name: 'Giữ hàng' })).toHaveCount(0);
});

test('blocks inventory routes without inventory.view and handles a forbidden API response', async ({
  page,
}) => {
  let allowed = false;
  await page.route('**/api/v1/auth/me', (route) =>
    route.fulfill({
      json: {
        ...user,
        permissions: allowed
          ? [{ permission: 'inventory.view', scope: 'Assigned' }]
          : [{ permission: 'organization.manage', scope: 'All' }],
      },
    }),
  );
  await page.route('**/api/v1/stock-balances?*', (route) => route.fulfill({ status: 403 }));
  await page.goto('/inventory/stock-balances');
  await expect(page).toHaveURL(/\/account$/);
  await expect(page.getByRole('link', { name: 'Tồn kho vật phẩm' })).toHaveCount(0);
  allowed = true;
  await page.goto('/inventory/stock-balances');
  await expect(page.getByRole('alert')).toHaveText('Bạn không có quyền tra cứu tồn kho.');
  await expect(page.getByRole('table')).toHaveCount(0);
});
