import { expect, Page, test } from '@playwright/test';

const id = '018f48e3-8a35-7bf1-93ef-749b9f3a0b27';
const initial = {
  id,
  code: 'PAPER',
  name: 'Giấy',
  isActive: true,
  createdAt: '2026-11-27T00:00:00Z',
  updatedAt: null as string | null,
  version: 'AAAAAAAAAAE=',
};

async function identity(page: Page, manage: boolean) {
  await page.route('**/api/v1/auth/me', (route) =>
    route.fulfill({
      json: {
        userId: 'test-user',
        displayName: 'Kiểm thử',
        departmentId: null,
        roles: [],
        permissions: [
          { permission: 'catalog.view', scope: 'All' },
          ...(manage ? [{ permission: 'catalog.manage', scope: 'All' }] : []),
        ],
        mustChangePassword: false,
      },
    }),
  );
  await page.route('**/api/v1/auth/csrf', (route) =>
    route.fulfill({
      status: 204,
      headers: { 'Set-Cookie': 'XSRF-TOKEN=catalog-csrf; Path=/; SameSite=Lax' },
    }),
  );
}

test('validates, retries creation with the same key, and refreshes the list', async ({ page }) => {
  await identity(page, true);
  let requests = 0;
  let key = '';
  await page.route('**/api/v1/categories**', async (route) => {
    if (route.request().method() === 'GET') {
      if (new URL(route.request().url()).pathname.endsWith('/' + id)) {
        return route.fulfill({ json: initial });
      }
      return route.fulfill({
        json: {
          items: requests > 1 ? [initial] : [],
          page: 1,
          pageSize: 25,
          totalCount: requests > 1 ? 1 : 0,
        },
      });
    }
    requests++;
    const headers = route.request().headers();
    expect(headers['x-xsrf-token']).toBe('catalog-csrf');
    expect(route.request().postDataJSON()).toEqual({ code: 'PAPER', name: 'Giấy' });
    if (requests === 1) {
      key = headers['idempotency-key'];
      await new Promise((resolve) => setTimeout(resolve, 400));
      return route.fulfill({ status: 409, json: { code: 'DUPLICATE_VALUE' } });
    }
    expect(headers['idempotency-key']).toBe(key);
    return route.fulfill({ status: 201, json: initial });
  });

  await page.goto('/catalog/categories');
  await expect(page.getByText('Không có danh mục phù hợp.')).toBeVisible();
  const search = page.getByRole('textbox', { name: 'Tìm kiếm' });
  const filtered = page.waitForResponse(
    (response) => new URL(response.url()).searchParams.get('search') === 'PAPER',
  );
  await search.fill('PAPER');
  await filtered;
  await page.getByRole('link', { name: 'Thêm danh mục' }).click();
  const create = page.getByRole('dialog', { name: 'Thêm danh mục vật phẩm' });
  await expect(create).toBeVisible();
  const save = create.getByRole('button', { name: 'Lưu danh mục' });
  await save.click();
  await expect(page.getByText('Nhập mã danh mục.', { exact: true })).toBeVisible();
  expect(requests).toBe(0);
  await page.getByLabel('Mã danh mục').fill('PAPER');
  await page.getByLabel('Tên danh mục').fill('Giấy');
  await save.click();
  await expect(save).toBeDisabled();
  await expect(page.getByRole('alert')).toHaveText('Mã danh mục đã được sử dụng.');
  expect(requests).toBe(1);
  await save.click();
  await expect(page.getByRole('cell', { name: 'PAPER' })).toBeVisible();
  await expect(create).toHaveCount(0);
  await expect(search).toHaveValue('PAPER');
  await page.getByRole('link', { name: 'Xem', exact: true }).click();
  const detail = page.getByRole('dialog', { name: 'Chi tiết danh mục vật phẩm' });
  await expect(detail.getByText('Giấy', { exact: true })).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(detail).toHaveCount(0);
  await expect(search).toHaveValue('PAPER');
  expect(requests).toBe(2);
});

test('compares stale data and confirms or cancels deactivation', async ({ page }) => {
  await identity(page, true);
  let current = { ...initial };
  let writes = 0;
  await page.route(`**/api/v1/categories/${id}**`, (route) => {
    const method = route.request().method();
    if (method === 'GET') return route.fulfill({ json: current });
    if (method === 'PUT') {
      writes++;
      if (writes === 1) {
        current = { ...initial, name: 'Đổi bởi người khác', version: 'AAAAAAAAAAI=' };
        return route.fulfill({ status: 412, json: { code: 'CONCURRENCY_CONFLICT' } });
      }
      expect(route.request().headers()['if-match']).toBe('"AAAAAAAAAAI="');
      const edited = route.request().postDataJSON() as { name: string };
      current = { ...current, name: edited.name, version: 'AAAAAAAAAAM=' };
      return route.fulfill({ json: current });
    }
    writes++;
    expect(route.request().headers()['idempotency-key']).toBeTruthy();
    current = { ...current, isActive: false, version: 'AAAAAAAAAAQ=' };
    return route.fulfill({ json: current });
  });

  await page.goto(`/catalog/categories/${id}/edit`);
  await expect(page.getByLabel('Tên danh mục')).toHaveValue('Giấy');
  await page.getByLabel('Tên danh mục').fill('Giấy A4');
  await page.getByRole('button', { name: 'Lưu danh mục' }).click();
  await expect(page.getByRole('alert')).toContainText('Danh mục đã thay đổi');
  await page.getByRole('button', { name: 'Tải phiên bản mới' }).click();
  await expect(page.getByText('PAPER · Đổi bởi người khác')).toBeVisible();
  await page.getByRole('button', { name: 'Giữ nội dung đang nhập' }).click();
  await page.getByRole('button', { name: 'Lưu danh mục' }).click();
  await expect(page.getByRole('status')).toHaveText('Đã lưu danh mục.');
  await page.getByRole('button', { name: 'Ngừng hoạt động', exact: true }).click();
  await page.getByRole('button', { name: 'Hủy', exact: true }).click();
  await expect(page.getByRole('dialog', { name: 'Ngừng hoạt động danh mục' })).toHaveCount(0);
  expect(writes).toBe(2);
  await page.getByRole('button', { name: 'Ngừng hoạt động', exact: true }).click();
  await page
    .getByRole('dialog', { name: 'Ngừng hoạt động danh mục' })
    .getByRole('button', { name: 'Xác nhận', exact: true })
    .click();
  await expect(page.getByRole('status')).toHaveText('Đã ngừng hoạt động danh mục.');
  expect(writes).toBe(3);
});

test('read-only user can filter and sees loading, error and retry states', async ({ page }) => {
  await identity(page, false);
  let failed = false;
  await page.route('**/api/v1/categories?*', async (route) => {
    const params = new URL(route.request().url()).searchParams;
    if (!failed) {
      failed = true;
      await new Promise((resolve) => setTimeout(resolve, 400));
      return route.fulfill({ status: 503 });
    }
    const rows =
      params.get('search') === 'absent' || params.get('isActive') === 'false' ? [] : [initial];
    return route.fulfill({ json: { items: rows, page: 1, pageSize: 25, totalCount: rows.length } });
  });
  await page.goto('/catalog/categories');
  await expect(page.getByText('Đang tải danh mục…')).toBeVisible();
  await expect(page.getByRole('alert')).toHaveText('Không tải được danh mục.');
  await page.getByRole('button', { name: 'Thử lại' }).click();
  await expect(page.getByRole('cell', { name: 'PAPER' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Thêm danh mục' })).toHaveCount(0);
  await expect(page.getByRole('link', { name: 'Sửa', exact: true })).toHaveCount(0);
  await page.getByRole('combobox', { name: 'Trạng thái' }).click();
  await page.getByRole('option', { name: 'Ngừng hoạt động' }).click();
  await expect(page.getByText('Không có danh mục phù hợp.')).toBeVisible();
  await expect(page.getByRole('listbox', { includeHidden: true })).toHaveCount(0);
  await page.getByRole('combobox', { name: 'Trạng thái' }).click();
  await page.getByRole('option', { name: 'Tất cả' }).click();
  await expect(page.getByRole('cell', { name: 'PAPER' })).toBeVisible();
  await page.getByLabel('Tìm kiếm').fill('absent');
  await expect(page.getByText('Không có danh mục phù hợp.')).toBeVisible();
});
