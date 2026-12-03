import { expect, Page, test } from '@playwright/test';

const id = '018f48e3-8a35-7bf1-93ef-749b9f3a0b27';
const initial = {
  id,
  code: 'SUP-01',
  name: 'Công ty Văn phòng phẩm',
  email: 'sales@example.test' as string | null,
  phone: '024 1234 5678' as string | null,
  address: 'Hà Nội, Việt Nam' as string | null,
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
          { permission: 'suppliers.view', scope: 'All' },
          ...(manage ? [{ permission: 'suppliers.manage', scope: 'All' }] : []),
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
  await page.route('**/api/v1/suppliers**', async (route) => {
    if (route.request().method() === 'GET') {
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
    expect(route.request().postDataJSON()).toEqual({
      code: initial.code,
      name: initial.name,
      email: initial.email,
      phone: initial.phone,
      address: initial.address,
    });
    if (requests === 1) {
      key = headers['idempotency-key'];
      await new Promise((resolve) => setTimeout(resolve, 400));
      return route.fulfill({ status: 409, json: { code: 'DUPLICATE_VALUE' } });
    }
    expect(headers['idempotency-key']).toBe(key);
    return route.fulfill({ status: 201, json: initial });
  });

  await page.goto('/suppliers');
  await expect(page.getByText('Không có nhà cung cấp phù hợp.')).toBeVisible();
  await page.getByRole('link', { name: 'Thêm nhà cung cấp' }).click();
  const save = page.getByRole('button', { name: 'Lưu nhà cung cấp' });
  await save.click();
  await expect(page.getByText('Nhập mã nhà cung cấp.', { exact: true })).toBeVisible();
  expect(requests).toBe(0);
  await page.getByLabel('Mã nhà cung cấp').fill(initial.code);
  await page.getByLabel('Tên nhà cung cấp').fill(initial.name);
  await page.getByLabel('Email', { exact: true }).fill('invalid');
  await save.click();
  await expect(page.getByText('Nhập địa chỉ email hợp lệ.', { exact: true })).toBeVisible();
  await page.getByLabel('Email', { exact: true }).fill('sales@example.test');
  await page.getByLabel('Số điện thoại').fill('024 1234 5678');
  const address = page.getByLabel('Địa chỉ');
  await address.evaluate((input: HTMLTextAreaElement) => {
    input.value = 'A'.repeat(1001);
    input.dispatchEvent(new Event('input', { bubbles: true }));
  });
  await save.click();
  await expect(page.getByText('Địa chỉ tối đa 1.000 ký tự.', { exact: true })).toBeVisible();
  expect(requests).toBe(0);
  await address.fill('Hà Nội, Việt Nam');
  await save.click();
  await expect(save).toBeDisabled();
  await expect(page.getByRole('alert')).toHaveText('Mã nhà cung cấp đã được sử dụng.');
  expect(requests).toBe(1);
  await page.getByLabel('Tên nhà cung cấp').fill(` ${initial.name} `);
  await save.click();
  await expect(page.getByRole('cell', { name: initial.code })).toBeVisible();
  await expect(page.getByRole('cell', { name: '024 1234 5678' })).toBeVisible();
  expect(requests).toBe(2);
});

test('compares stale data and confirms or cancels deactivation', async ({ page }) => {
  await identity(page, true);
  let current = { ...initial };
  let writes = 0;
  await page.route(`**/api/v1/suppliers/${id}**`, (route) => {
    const method = route.request().method();
    if (method === 'GET') return route.fulfill({ json: current });
    if (method === 'PUT') {
      writes++;
      if (writes === 1) {
        current = { ...initial, name: 'Đổi bởi người khác', version: 'AAAAAAAAAAI=' };
        return route.fulfill({ status: 412, json: { code: 'CONCURRENCY_CONFLICT' } });
      }
      expect(route.request().headers()['if-match']).toBe('"AAAAAAAAAAI="');
      const edited = route.request().postDataJSON() as Pick<
        typeof initial,
        'name' | 'email' | 'phone' | 'address'
      >;
      expect(edited.email).toBeNull();
      expect(edited.phone).toBe('+84 24 1234 5678');
      expect(edited.address).toBeNull();
      current = { ...current, ...edited, version: 'AAAAAAAAAAM=' };
      return route.fulfill({ json: current });
    }
    writes++;
    expect(route.request().headers()['idempotency-key']).toBeTruthy();
    current = { ...current, isActive: false, version: 'AAAAAAAAAAQ=' };
    return route.fulfill({ json: current });
  });

  await page.goto(`/suppliers/${id}/edit`);
  await expect(page.getByLabel('Tên nhà cung cấp')).toHaveValue(initial.name);
  await page.getByLabel('Tên nhà cung cấp').fill('Công ty đã cập nhật');
  await page.getByLabel('Email', { exact: true }).fill('');
  await page.getByLabel('Số điện thoại').fill('+84 24 1234 5678');
  await page.getByLabel('Địa chỉ').fill('');
  await page.getByRole('button', { name: 'Lưu nhà cung cấp' }).click();
  await expect(page.getByRole('alert')).toContainText('Nhà cung cấp đã thay đổi');
  await page.getByRole('button', { name: 'Tải phiên bản mới' }).click();
  await expect(page.getByText('SUP-01 · Đổi bởi người khác')).toBeVisible();
  await page.getByRole('button', { name: 'Giữ nội dung đang nhập' }).click();
  await page.getByRole('button', { name: 'Lưu nhà cung cấp' }).click();
  await expect(page.getByRole('status')).toHaveText('Đã lưu nhà cung cấp.');
  await page.getByRole('button', { name: 'Ngừng hoạt động', exact: true }).click();
  await page.getByRole('button', { name: 'Hủy', exact: true }).click();
  expect(writes).toBe(2);
  await page.getByRole('button', { name: 'Ngừng hoạt động', exact: true }).click();
  await page
    .getByRole('dialog', { name: 'Ngừng hoạt động nhà cung cấp' })
    .getByRole('button', { name: 'Xác nhận', exact: true })
    .click();
  await expect(page.getByRole('status')).toHaveText('Đã ngừng hoạt động nhà cung cấp.');
  expect(writes).toBe(3);
});

test('read-only user can filter and sees loading, error and retry states', async ({ page }) => {
  await identity(page, false);
  let failed = false;
  await page.route('**/api/v1/suppliers?*', async (route) => {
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
  await page.goto('/suppliers');
  await expect(page.getByText('Đang tải nhà cung cấp…')).toBeVisible();
  await expect(page.getByRole('alert')).toHaveText('Không tải được nhà cung cấp.');
  await page.getByRole('button', { name: 'Thử lại' }).click();
  await expect(page.getByRole('cell', { name: initial.code })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Thêm nhà cung cấp' })).toHaveCount(0);
  await expect(page.getByRole('link', { name: 'Sửa', exact: true })).toHaveCount(0);
  await page.getByRole('combobox', { name: 'Trạng thái' }).click();
  await page.getByRole('option', { name: 'Ngừng hoạt động' }).click();
  await expect(page.getByText('Không có nhà cung cấp phù hợp.')).toBeVisible();
  await expect(page.getByRole('listbox', { includeHidden: true })).toHaveCount(0);
  await page.getByRole('combobox', { name: 'Trạng thái' }).click();
  await page.getByRole('option', { name: 'Tất cả' }).click();
  await expect(page.getByRole('cell', { name: initial.code })).toBeVisible();
  await page.getByLabel('Tìm kiếm').fill('absent');
  await expect(page.getByText('Không có nhà cung cấp phù hợp.')).toBeVisible();
});

test('saves a supplier without any contact details', async ({ page }) => {
  await identity(page, true);
  const minimal = { ...initial, email: null, phone: null, address: null };
  let saved = false;
  await page.route('**/api/v1/suppliers**', (route) => {
    if (route.request().method() === 'GET') {
      return route.fulfill({
        json: { items: saved ? [minimal] : [], page: 1, pageSize: 25, totalCount: saved ? 1 : 0 },
      });
    }
    expect(route.request().postDataJSON()).toEqual({
      code: initial.code,
      name: initial.name,
      email: null,
      phone: null,
      address: null,
    });
    saved = true;
    return route.fulfill({ status: 201, json: minimal });
  });
  await page.goto('/suppliers/new');
  await page.getByLabel('Mã nhà cung cấp').fill(initial.code);
  await page.getByLabel('Tên nhà cung cấp').fill(initial.name);
  await page.getByRole('button', { name: 'Lưu nhà cung cấp' }).click();
  await expect(page.getByRole('cell', { name: initial.code })).toBeVisible();
  await expect(page.getByRole('cell', { name: '—', exact: true })).toHaveCount(2);
});
