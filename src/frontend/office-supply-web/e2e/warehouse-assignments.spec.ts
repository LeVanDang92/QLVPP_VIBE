import { expect, Page, test } from '@playwright/test';

const target = '018f48e3-8a35-7bf1-93ef-749b9f3a0b27';
const route = `/administration/users/${target}/warehouses`;
const targetApi = `/api/v1/users/${target}`;
const old = {
  warehouseId: '018f48e3-8a35-7bf1-93ef-749b9f3a0b28',
  warehouseCode: 'WH-OLD',
  warehouseName: 'Kho cũ',
  departmentId: null,
  departmentName: null,
  isActive: false,
};
const first = {
  ...old,
  warehouseId: '018f48e3-8a35-7bf1-93ef-749b9f3a0b29',
  warehouseCode: 'WH-A',
  warehouseName: 'Kho A',
  isActive: true,
};
const second = {
  ...first,
  warehouseId: '018f48e3-8a35-7bf1-93ef-749b9f3a0b30',
  warehouseCode: 'WH-B',
  warehouseName: 'Kho B',
};
const detail = {
  id: target,
  name: 'Người dùng kiểm thử',
  version: 'AAAAAAAAAAE=',
  isActive: true,
  roleIds: [],
  warehouseAssignments: [old],
};

async function identity(page: Page, administrator = true, ownAccount = false) {
  await page.route('**/api/v1/auth/me', (request) =>
    request.fulfill({
      json: {
        userId: ownAccount ? target : 'administrator',
        displayName: 'Kiểm thử',
        departmentId: null,
        roles: [],
        permissions: administrator
          ? [{ permission: 'identity.manage', scope: 'All' }]
          : [{ permission: 'inventory.view', scope: 'Assigned' }],
        mustChangePassword: false,
      },
    }),
  );
  await page.route('**/api/v1/auth/csrf', (request) =>
    request.fulfill({
      status: 204,
      headers: { 'Set-Cookie': 'XSRF-TOKEN=assignment-csrf; Path=/; SameSite=Lax' },
    }),
  );
}

test('preserves the full assignment set across bounded search and retries the same save intent', async ({
  page,
}) => {
  await identity(page);
  await page.route('**/api/v1/employees?*', (request) =>
    request.fulfill({ json: { items: [], page: 1, pageSize: 100, totalCount: 0 } }),
  );
  await page.route(`**${targetApi}`, (request) => request.fulfill({ json: detail }));
  await page.route(`**${targetApi}/warehouse-options?*`, (request) => {
    const params = new URL(request.request().url()).searchParams;
    expect(params.get('pageSize')).toBe('10');
    const pageNumber = Number(params.get('page'));
    const items = params.get('search') || pageNumber === 2 ? [second] : [first];
    return request.fulfill({ json: { items, page: pageNumber, pageSize: 10, totalCount: 11 } });
  });
  const keys: string[] = [];
  const firstSave = Promise.withResolvers<void>();
  await page.route(`**${targetApi}/warehouses`, async (request) => {
    const headers = request.request().headers();
    expect(headers['if-match']).toBe('"AAAAAAAAAAE="');
    expect(headers['x-xsrf-token']).toBe('assignment-csrf');
    keys.push(headers['idempotency-key']);
    expect(request.request().postDataJSON()).toEqual({
      warehouseIds: [old.warehouseId, first.warehouseId, second.warehouseId],
    });
    if (keys.length === 1) {
      await firstSave.promise;
      return request.fulfill({ status: 503 });
    }
    return request.fulfill({
      json: { ...detail, version: 'AAAAAAAAAAI=', warehouseAssignments: [old, first, second] },
    });
  });

  await page.goto(`/administration/users/${target}`);
  await page.getByRole('link', { name: 'Phân công kho' }).click();
  await expect(page.getByText('WH-OLD · Kho cũ')).toBeVisible();
  await expect(page.getByText(/Ngừng hoạt động/)).toBeVisible();
  await page.getByRole('button', { name: 'Thêm kho' }).click();
  await expect(page.getByRole('button', { name: 'Thêm kho' })).toBeDisabled();
  await page.getByRole('button', { name: 'Trang sau' }).click();
  await expect(page.getByText('Trang 2')).toBeVisible();
  await page.getByRole('textbox', { name: 'Tìm kiếm kho' }).fill('WH-B');
  await expect(page.getByText('Trang 1')).toBeVisible();
  await page.getByRole('button', { name: 'Thêm kho' }).click();
  const save = page.getByRole('button', { name: 'Lưu phân công' });
  await save.click();
  await expect(
    page.locator('.cdk-overlay-pane:not(.workspace-dialog)').getByRole('dialog'),
  ).toContainText('Thêm WH-A');
  await page.getByRole('button', { name: 'Hủy', exact: true }).click();
  expect(keys).toHaveLength(0);
  await save.click();
  await page
    .getByRole('dialog', { name: 'Thay đổi phân công' })
    .getByRole('button', { name: 'Xác nhận', exact: true })
    .click();
  await expect(save).toBeDisabled();
  await expect.poll(() => keys.length).toBe(1);
  firstSave.resolve();
  await expect(page.getByRole('alert')).toContainText('Vui lòng thử lại');
  await save.click();
  await page
    .getByRole('dialog', { name: 'Thay đổi phân công' })
    .getByRole('button', { name: 'Xác nhận', exact: true })
    .click();
  await expect(page.getByText('Đã lưu phân công kho.')).toBeVisible();
  expect(keys).toHaveLength(2);
  expect(keys[1]).toBe(keys[0]);
});

test('blocks writes until assignments load and compares a stale replacement before permitting removal', async ({
  page,
}) => {
  await identity(page);
  const initialRead = Promise.withResolvers<void>();
  let gets = 0;
  let posts = 0;
  await page.route(`**${targetApi}`, async (request) => {
    gets++;
    if (gets === 1) {
      await initialRead.promise;
      return request.fulfill({ status: 503 });
    }
    return request.fulfill({
      json:
        gets === 2
          ? detail
          : { ...detail, version: 'AAAAAAAAAAI=', warehouseAssignments: [second] },
    });
  });
  await page.route(`**${targetApi}/warehouse-options?*`, (request) =>
    request.fulfill({ json: { items: [], page: 1, pageSize: 10, totalCount: 0 } }),
  );
  await page.route(`**${targetApi}/warehouses`, (request) => {
    expect(request.request().postDataJSON()).toEqual({ warehouseIds: [] });
    posts++;
    if (posts === 1) return request.fulfill({ status: 412 });
    expect(request.request().headers()['if-match']).toBe('"AAAAAAAAAAI="');
    return request.fulfill({
      json: { ...detail, version: 'AAAAAAAAAAM=', warehouseAssignments: [] },
    });
  });
  await page.goto(route);
  await expect(page.getByText('Đang tải phân công kho…')).toBeVisible();
  const save = page.getByRole('button', { name: 'Lưu phân công' });
  await expect(save).toHaveCount(0);
  initialRead.resolve();
  await page.getByRole('button', { name: 'Tải lại phân công' }).click();
  await page.getByRole('button', { name: 'Bỏ phân công' }).click();
  await save.click();
  await page
    .getByRole('dialog', { name: 'Thay đổi phân công' })
    .getByRole('button', { name: 'Xác nhận', exact: true })
    .click();
  await expect(save).toBeDisabled();
  await page.getByRole('button', { name: 'Tải phiên bản mới' }).click();
  await expect(page.getByText('WH-B · Kho B')).toBeVisible();
  await page.getByRole('button', { name: 'Dùng phân công hiện tại' }).click();
  await page.getByRole('button', { name: 'Bỏ phân công' }).click();
  await save.click();
  await page
    .getByRole('dialog', { name: 'Thay đổi phân công' })
    .getByRole('button', { name: 'Xác nhận', exact: true })
    .click();
  await expect(page.getByText('Đã lưu phân công kho.')).toBeVisible();
  await expect(page.getByText('Chưa được phân công kho.')).toBeVisible();
});

test('protects the user-management route and follows login after a self-assignment revokes the session', async ({
  page,
}) => {
  await identity(page, false);
  await page.goto(route);
  await expect(page).toHaveURL(/\/account$/);
  await expect(page.getByRole('link', { name: 'Phân công kho' })).toHaveCount(0);
  await identity(page, true, true);
  let expired = false;
  await page.route('**/api/v1/auth/me', (request) =>
    expired ? request.fulfill({ status: 401 }) : request.fallback(),
  );
  await page.route(`**${targetApi}`, (request) => request.fulfill({ json: detail }));
  await page.route(`**${targetApi}/warehouse-options?*`, (request) =>
    request.fulfill({ json: { items: [], page: 1, pageSize: 10, totalCount: 0 } }),
  );
  await page.route(`**${targetApi}/warehouses`, (request) => {
    expired = true;
    return request.fulfill({ json: { ...detail, warehouseAssignments: [] } });
  });
  await page.goto(route);
  await page.getByRole('button', { name: 'Bỏ phân công' }).click();
  await page.getByRole('button', { name: 'Lưu phân công' }).click();
  await page
    .getByRole('dialog', { name: 'Thay đổi phân công' })
    .getByRole('button', { name: 'Xác nhận', exact: true })
    .click();
  await expect(page).toHaveURL(/\/login$/);
});
