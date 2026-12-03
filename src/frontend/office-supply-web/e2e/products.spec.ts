import { expect, Page, test } from '@playwright/test';

const id = '018f48e3-8a35-7bf1-93ef-749b9f3a0b27';
const categoryId = '018f48e3-8a35-7bf1-93ef-749b9f3a0b28';
const unitId = '018f48e3-8a35-7bf1-93ef-749b9f3a0b29';
const category = { id: categoryId, code: 'GIAY', name: 'Giấy', isActive: true };
const unit = { id: unitId, code: 'REAM', name: 'Ram', isActive: true };
const initial = {
  id,
  code: 'PAPER-A4',
  name: 'Giấy A4',
  categoryId,
  unitOfMeasureId: unitId,
  categoryName: 'Giấy',
  unitOfMeasureName: 'Ram',
  categoryIsActive: true,
  unitOfMeasureIsActive: true,
  description: null,
  minimumStockLevel: '10.125',
  isActive: true,
  version: 'AAAAAAAAAAE=',
  createdAt: '2026-11-27T00:00:00Z',
  updatedAt: null,
};

async function setup(page: Page, manage: boolean) {
  await page.route('**/api/v1/auth/me', (route) =>
    route.fulfill({
      json: {
        userId: 'fixture',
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
      headers: { 'Set-Cookie': 'XSRF-TOKEN=product-csrf; Path=/; SameSite=Lax' },
    }),
  );
  await page.route('**/api/v1/categories?*', (route) => {
    const query = new URL(route.request().url()).searchParams;
    const amount = Number(query.get('page'));
    const paged = query.get('isActive') === 'true' && !query.get('search');
    return route.fulfill({
      json: {
        items: paged && amount === 1 ? [] : [category],
        page: amount,
        pageSize: 25,
        totalCount: paged ? 26 : 1,
      },
    });
  });
  await page.route('**/api/v1/units?*', (route) => {
    const query = new URL(route.request().url()).searchParams;
    const items = query.get('search') === 'not-found' ? [] : [unit];
    return route.fulfill({ json: { items, page: 1, pageSize: 25, totalCount: items.length } });
  });
}

test('selects paged references and retries a verified decimal product payload', async ({
  page,
}) => {
  await setup(page, true);
  let attempts = 0;
  let key = '';
  await page.route('**/api/v1/products**', async (route) => {
    if (route.request().method() === 'GET') {
      return route.fulfill({
        json: {
          items: attempts > 1 ? [initial] : [],
          page: 1,
          pageSize: 25,
          totalCount: attempts > 1 ? 1 : 0,
        },
      });
    }

    attempts++;
    const headers = route.request().headers();
    expect(headers['x-xsrf-token']).toBe('product-csrf');
    expect(route.request().postDataJSON()).toEqual({
      code: initial.code,
      name: initial.name,
      categoryId,
      unitOfMeasureId: unitId,
      description: null,
      minimumStockLevel: '10.125',
    });
    if (attempts === 1) {
      key = headers['idempotency-key'];
      await new Promise((resolve) => setTimeout(resolve, 350));
      return route.fulfill({ status: 409, json: { code: 'DUPLICATE_VALUE' } });
    }

    expect(headers['idempotency-key']).toBe(key);
    return route.fulfill({ status: 201, json: initial });
  });
  await page.goto('/catalog/products');
  await page.getByRole('link', { name: 'Thêm vật phẩm' }).click();
  const create = page.getByRole('dialog', { name: 'Thêm vật phẩm' });
  const save = create.getByRole('button', { name: 'Lưu vật phẩm' });
  await save.click();
  await expect(page.getByText('Nhập mã vật phẩm.', { exact: true })).toBeVisible();
  await page.getByLabel('Mã vật phẩm').fill(initial.code);
  await page.getByLabel('Tên vật phẩm').fill(initial.name);
  await page.getByRole('button', { name: 'Lựa chọn sau' }).click();
  await create.getByRole('combobox', { name: 'Danh mục', exact: true }).click();
  await page.getByRole('option', { name: 'GIAY · Giấy' }).click();
  await create.getByLabel('Tìm đơn vị tính').fill('Ram');
  await create.getByRole('combobox', { name: 'Đơn vị tính', exact: true }).click();
  await page.getByRole('option', { name: 'REAM · Ram' }).click();
  const quantity = page.getByLabel('Mức tồn kho tối thiểu');
  await quantity.fill('10,1234');
  await save.click();
  await expect(page.getByText(/tối đa 15 chữ số phần nguyên/)).toBeVisible();
  expect(attempts).toBe(0);
  await quantity.fill('10,125');
  await save.click();
  await expect(save).toBeDisabled();
  await expect(page.getByRole('alert')).toHaveText('Mã vật phẩm đã được sử dụng.');
  expect(attempts).toBe(1);
  await quantity.fill('10.125');
  await save.click();
  await expect(page.getByRole('cell', { name: '10,125' })).toBeVisible();
  expect(attempts).toBe(2);
});

test('retains inactive references while comparing a stale edit and deactivating', async ({
  page,
}) => {
  await setup(page, true);
  let current = {
    ...initial,
    categoryId: 'old-category',
    categoryName: 'Giấy cũ',
    categoryIsActive: false,
  };
  let writes = 0;
  await page.route(`**/api/v1/products/${id}**`, (route) => {
    if (route.request().method() === 'GET') return route.fulfill({ json: current });
    writes++;
    if (route.request().method() === 'PUT') {
      if (writes === 1) {
        current = { ...current, name: 'Đổi bên ngoài', version: 'AAAAAAAAAAI=' };
        return route.fulfill({ status: 412, json: { code: 'CONCURRENCY_CONFLICT' } });
      }
      expect(route.request().headers()['if-match']).toBe('"AAAAAAAAAAI="');
      const edited = route.request().postDataJSON() as { name: string; categoryId: string };
      expect(edited.categoryId).toBe('old-category');
      current = { ...current, name: edited.name, version: 'AAAAAAAAAAM=' };
    } else {
      current = { ...current, isActive: false, version: 'AAAAAAAAAAQ=' };
    }

    return route.fulfill({ json: current });
  });

  await page.goto(`/catalog/products/${id}/edit`);
  const editor = page.getByRole('dialog', { name: 'Sửa vật phẩm' });
  const category = editor.getByRole('combobox', { name: 'Danh mục', exact: true });
  await expect(category).toContainText('Giấy cũ');
  await expect(category).toContainText('Ngừng hoạt động');
  await page.getByLabel('Tên vật phẩm').fill('Giấy A4 trắng');
  await page.getByRole('button', { name: 'Lưu vật phẩm' }).click();
  await expect(page.getByRole('alert')).toContainText('Vật phẩm đã thay đổi');
  await page.getByRole('button', { name: 'Tải phiên bản mới' }).click();
  await expect(page.getByText(/Đổi bên ngoài/)).toBeVisible();
  await page.getByRole('button', { name: 'Giữ nội dung đang nhập' }).click();
  await page.getByRole('button', { name: 'Lưu vật phẩm' }).click();
  await expect(page.getByText('Đã lưu vật phẩm.', { exact: true })).toBeVisible();
  await page.getByRole('button', { name: 'Ngừng hoạt động', exact: true }).click();
  await page.getByRole('button', { name: 'Hủy', exact: true }).click();
  expect(writes).toBe(2);
  await page.getByRole('button', { name: 'Ngừng hoạt động', exact: true }).click();
  await page
    .getByRole('dialog', { name: 'Ngừng hoạt động vật phẩm' })
    .getByRole('button', { name: 'Xác nhận', exact: true })
    .click();
  await expect(page.getByText('Đã ngừng hoạt động vật phẩm.', { exact: true })).toBeVisible();
  expect(writes).toBe(3);
});

test('applies read-only filters and shows recoverable loading, error and empty states', async ({
  page,
}) => {
  await setup(page, false);
  let loaded = false;
  await page.route('**/api/v1/products?*', async (route) => {
    const query = new URL(route.request().url()).searchParams;
    if (!loaded) {
      loaded = true;
      await new Promise((resolve) => setTimeout(resolve, 400));
      return route.fulfill({ status: 503 });
    }
    const items = query.get('search') === 'absent' ? [] : [initial];
    return route.fulfill({ json: { items, page: 1, pageSize: 25, totalCount: items.length } });
  });
  await page.goto('/catalog/products');
  await expect(page.getByText('Đang tải vật phẩm…')).toBeVisible();
  await expect(page.getByRole('alert')).toHaveText('Không tải được vật phẩm.');
  await page.getByRole('button', { name: 'Thử lại' }).click();
  await expect(page.getByRole('cell', { name: initial.code })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Thêm vật phẩm' })).toHaveCount(0);
  await expect(page.getByRole('link', { name: 'Sửa', exact: true })).toHaveCount(0);
  const filtered = page.waitForRequest(
    (request) => new URL(request.url()).searchParams.get('categoryId') === categoryId,
  );
  await page.getByRole('combobox', { name: 'Danh mục', exact: true }).click();
  await page.getByRole('option', { name: 'GIAY · Giấy' }).click();
  await filtered;
  await page.getByLabel('Tìm kiếm', { exact: true }).fill('absent');
  await expect(page.getByText('Không có vật phẩm phù hợp.')).toBeVisible();
});
