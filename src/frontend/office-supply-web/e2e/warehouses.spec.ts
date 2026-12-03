import { expect, Page, test } from '@playwright/test';

const department = {
  id: '018f48e3-8a35-7bf1-93ef-749b9f3a0b21',
  code: 'IT',
  name: 'Công nghệ thông tin',
  isActive: true,
};
const inactiveDepartment = {
  ...department,
  id: '018f48e3-8a35-7bf1-93ef-749b9f3a0b22',
  name: 'Phòng cũ',
  isActive: false,
};
const item = {
  id: '018f48e3-8a35-7bf1-93ef-749b9f3a0b27',
  code: 'WH-IT',
  name: 'Kho vật phẩm IT',
  departmentId: department.id as string | null,
  departmentName: department.name as string | null,
  isActive: true,
  createdAt: '2026-11-27T00:00:00Z',
  updatedAt: null,
  version: 'AAAAAAAAAAE=',
};

async function identity(page: Page, scope: 'Admin' | 'Department' | 'Assigned') {
  await page.route('**/api/v1/auth/me', (route) =>
    route.fulfill({
      json: {
        userId: 'test-user',
        displayName: 'Kiểm thử',
        departmentId: scope === 'Department' ? department.id : null,
        roles: scope === 'Admin' ? ['SystemAdmin'] : [],
        permissions:
          scope === 'Admin'
            ? [{ permission: 'organization.manage', scope: 'All' }]
            : [{ permission: 'inventory.view', scope }],
        mustChangePassword: false,
      },
    }),
  );
  await page.route('**/api/v1/auth/csrf', (route) =>
    route.fulfill({
      status: 204,
      headers: { 'Set-Cookie': 'XSRF-TOKEN=warehouse-csrf; Path=/; SameSite=Lax' },
    }),
  );
}

test('selects an active department, confirms classification payloads, and handles uniqueness conflicts', async ({
  page,
}) => {
  await identity(page, 'Admin');
  await page.route('**/api/v1/departments?*', (route) => {
    expect(new URL(route.request().url()).searchParams.get('pageSize')).toBe('10');
    return route.fulfill({
      json: { items: [department, inactiveDepartment], page: 1, pageSize: 10, totalCount: 2 },
    });
  });
  const errors = [
    'DEPARTMENT_WAREHOUSE_ALREADY_ACTIVE',
    'CENTRAL_WAREHOUSE_ALREADY_ACTIVE',
    'DUPLICATE_VALUE',
  ];
  const payloads: unknown[] = [];
  const keys: string[] = [];
  const firstPost = Promise.withResolvers<void>();
  await page.route('**/api/v1/warehouses**', async (route) => {
    if (route.request().method() === 'GET') {
      const items = payloads.length === 4 ? [item] : [];
      return route.fulfill({ json: { items, page: 1, pageSize: 25, totalCount: items.length } });
    }
    const headers = route.request().headers();
    expect(headers['x-xsrf-token']).toBe('warehouse-csrf');
    keys.push(headers['idempotency-key']);
    payloads.push(route.request().postDataJSON());
    if (payloads.length === 1) await firstPost.promise;
    const code = errors[payloads.length - 1];
    if (code) return route.fulfill({ status: 409, json: { code } });
    return route.fulfill({ status: 201, json: item });
  });

  await page.goto('/account');
  await page.getByRole('link', { name: 'Kho', exact: true }).click();
  await expect(page.getByText('Không có kho phù hợp.')).toBeVisible();
  await page.getByRole('link', { name: 'Thêm kho' }).click();
  const save = page.getByRole('button', { name: 'Lưu kho' });
  await page.getByLabel('Mã kho').fill(item.code);
  await page.getByLabel('Tên kho').fill(item.name);
  const kind = page
    .getByRole('dialog', { name: 'Thêm kho' })
    .getByRole('combobox', { name: 'Loại kho' });
  await kind.click();
  await page.getByRole('option', { name: 'Kho phòng ban' }).click();
  await save.click();
  await expect(page.getByRole('alert')).toHaveText('Chọn phòng ban đang hoạt động cho kho.');
  expect(payloads).toHaveLength(0);
  await expect(page.getByRole('button', { name: /Phòng cũ/ })).toHaveCount(0);
  await page.getByRole('button', { name: /Công nghệ thông tin/ }).click();
  await save.click();
  await expect(save).toBeDisabled();
  await expect.poll(() => payloads.length).toBe(1);
  await save.press('Enter');
  firstPost.resolve();
  await expect(page.getByRole('alert')).toHaveText('Phòng ban này đã có kho đang hoạt động.');
  await kind.click();
  await page.getByRole('option', { name: 'Kho trung tâm' }).click();
  await expect(page.getByText(/Phòng ban đã chọn/)).toHaveCount(0);
  await save.click();
  await expect(page.getByRole('alert')).toHaveText('Đã có kho trung tâm đang hoạt động.');
  await save.click();
  await expect(page.getByRole('alert')).toHaveText('Mã kho đã được sử dụng.');
  await kind.click();
  await page.getByRole('option', { name: 'Kho phòng ban' }).click();
  await save.click();
  await expect(page.getByRole('alert')).toHaveText('Chọn phòng ban đang hoạt động cho kho.');
  await page.getByRole('button', { name: /Công nghệ thông tin/ }).click();
  await save.click();
  await expect(page.getByRole('cell', { name: item.code })).toBeVisible();
  expect(payloads).toEqual(
    [department.id, null, null, department.id].map((departmentId) => ({
      code: item.code,
      name: item.name,
      departmentId,
    })),
  );
  expect(keys[1]).toBe(keys[2]);
  expect(keys[0]).not.toBe(keys[1]);
});

test('keeps ownership immutable while resolving stale edits and confirming deactivation', async ({
  page,
}) => {
  await identity(page, 'Admin');
  let current = { ...item };
  let updates = 0;
  let deactivations = 0;
  await page.route(`**/api/v1/warehouses/${item.id}**`, (route) => {
    if (route.request().method() === 'GET') return route.fulfill({ json: current });
    const version = route.request().headers()['if-match'];
    expect(version).toBe(`"${current.version}"`);
    if (route.request().method() === 'PUT') {
      updates++;
      if (updates === 1) {
        current = { ...item, name: 'Tên từ phiên khác', version: 'AAAAAAAAAAI=' };
        return route.fulfill({ status: 412, json: { code: 'CONCURRENCY_CONFLICT' } });
      }
      expect(route.request().postDataJSON()).toEqual({ code: item.code, name: 'Tên đã chỉnh sửa' });
      current = { ...current, name: 'Tên đã chỉnh sửa', version: 'AAAAAAAAAAM=' };
    } else {
      deactivations++;
      expect(route.request().headers()['idempotency-key']).toBeTruthy();
      current = { ...current, isActive: false, version: 'AAAAAAAAAAQ=' };
    }
    return route.fulfill({ json: current });
  });
  await page.goto(`/inventory/warehouses/${item.id}/edit`);
  await expect(page.getByText(department.name, { exact: true })).toBeVisible();
  await expect(page.getByRole('combobox', { name: 'Loại kho' })).toHaveCount(0);
  await page.getByLabel('Tên kho').fill('Tên đã chỉnh sửa');
  await page.getByRole('button', { name: 'Lưu kho' }).click();
  await expect(page.getByRole('alert')).toContainText('Kho đã thay đổi');
  await page.getByRole('button', { name: 'Tải phiên bản mới' }).click();
  await expect(page.getByText(/Tên từ phiên khác/)).toBeVisible();
  await page.getByRole('button', { name: 'Giữ nội dung đang nhập' }).click();
  await page.getByRole('button', { name: 'Lưu kho' }).click();
  const deactivate = page.getByRole('button', { name: 'Ngừng hoạt động', exact: true });
  await expect(page.getByRole('status')).toHaveText('Đã lưu kho.');
  await deactivate.click();
  await page.getByRole('button', { name: 'Hủy' }).click();
  expect(deactivations).toBe(0);
  await deactivate.click();
  await page
    .getByRole('dialog', { name: 'Ngừng hoạt động kho' })
    .getByRole('button', { name: 'Xác nhận', exact: true })
    .click();
  await expect(page.getByRole('status')).toHaveText('Đã ngừng hoạt động kho.');
  await expect(deactivate).toHaveCount(0);
  expect(deactivations).toBe(1);
});

test('keeps scoped metadata read-only and sends authorized list filters', async ({ page }) => {
  await identity(page, 'Department');
  const requests: URLSearchParams[] = [];
  const firstRead = Promise.withResolvers<void>();
  await page.route('**/api/v1/warehouses?*', async (route) => {
    requests.push(new URL(route.request().url()).searchParams);
    if (requests.length === 1) {
      await firstRead.promise;
      return route.fulfill({ status: 503 });
    }
    return route.fulfill({ json: { items: [item], page: 1, pageSize: 25, totalCount: 1 } });
  });
  await page.goto('/inventory/warehouses');
  await expect(page.getByText('Đang tải kho…')).toBeVisible();
  firstRead.resolve();
  await expect(page.getByRole('alert')).toHaveText('Không tải được kho.');
  await page.getByRole('button', { name: 'Thử lại' }).click();
  await expect(page.getByRole('cell', { name: item.code })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Thêm kho' })).toHaveCount(0);
  await expect(page.getByRole('link', { name: 'Sửa' })).toHaveCount(0);
  await page.getByLabel('Tìm kiếm').fill(item.code);
  await expect.poll(() => requests.at(-1)?.get('search')).toBe(item.code);
  await page.getByRole('combobox', { name: 'Loại kho' }).click();
  await page.getByRole('option', { name: 'Kho phòng ban' }).click();
  await expect.poll(() => requests.at(-1)?.get('warehouseKind')).toBe('departmental');
  await page.getByRole('button', { name: department.name }).click();
  await expect.poll(() => requests.at(-1)?.get('departmentId')).toBe(department.id);
  await page.getByRole('button', { name: 'Bỏ lọc phòng ban' }).click();
  await expect.poll(() => requests.at(-1)?.get('departmentId')).toBeNull();

  await identity(page, 'Assigned');
  await page.route('**/api/v1/warehouses?*', (route) =>
    route.fulfill({ json: { items: [], page: 1, pageSize: 25, totalCount: 0 } }),
  );
  await page.goto('/inventory/warehouses');
  await expect(page.getByText('Không có kho phù hợp.')).toBeVisible();
  await expect(page.getByRole('link', { name: 'Thêm kho' })).toHaveCount(0);
});
