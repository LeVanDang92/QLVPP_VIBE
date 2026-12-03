import { expect, test } from '@playwright/test';

const id = '018f48e3-8a35-7bf1-93ef-749b9f3a0b27';
const productId = '018f48e3-8a35-7bf1-93ef-749b9f3a0b28';
const cycleId = '018f48e3-8a35-7bf1-93ef-749b9f3a0b29';
const departmentId = '018f48e3-8a35-7bf1-93ef-749b9f3a0b30';
const actorId = '018f48e3-8a35-7bf1-93ef-749b9f3a0b31';
const orderCycle = {
  id: cycleId,
  code: '2035-11',
  deadlineAt: '2035-11-30T10:00:00Z',
  status: 'Open',
  createdAt: '2026-11-28T02:00:00Z',
  updatedAt: null,
  version: 'AAAAAAAAAAE=',
  reopenedReason: null,
};
const draft = {
  id,
  number: 'REQ-203511-000001',
  cycleId,
  cycleCode: '2035-11',
  departmentId,
  departmentName: 'Phòng mua thử',
  departmentCode: 'TEST',
  requestedBy: actorId,
  status: 'Draft',
  createdAt: '2026-11-28T02:00:00Z',
  updatedAt: null,
  version: 'AAAAAAAAAAE=',
  approvalHistory: [],
  notes: null,
  items: [
    {
      id,
      productId,
      productCode: 'PEN',
      productName: 'Bút',
      unitOfMeasureId: id,
      unitCode: 'BOX',
      unitName: 'Hộp',
      quantity: '5.750',
      reason: 'A\nZ',
      canChangeLine: true,
    },
  ],
};

test('uses the workspace width on desktop and keeps filters and tables within the phone viewport', async ({
  page,
}) => {
  await page.route('**/api/v1/auth/me', (route) =>
    route.fulfill({
      json: {
        userId: actorId,
        displayName: 'Người dùng kiểm thử',
        departmentId,
        mustChangePassword: false,
        roles: [],
        permissions: [
          { permission: 'requisitions.view', scope: 'All' },
          { permission: 'cycles.view', scope: 'All' },
          { permission: 'inventory.view', scope: 'All' },
          { permission: 'purchase-orders.view', scope: 'All' },
          { permission: 'quotations.manage', scope: 'All' },
          { permission: 'prices.view', scope: 'All' },
          { permission: 'catalog.view', scope: 'All' },
          { permission: 'suppliers.view', scope: 'All' },
        ],
      },
    }),
  );
  await page.route(
    /\/api\/v1\/(requisitions|order-cycles|stock-balances|purchase-orders|quotations|supplier-prices)(\?|$)/,
    (route) => {
      const search = new URL(route.request().url()).searchParams.get('search');
      const items = search === draft.number ? [draft] : [];
      return route.fulfill({ json: { items, totalCount: items.length, page: 1, pageSize: 25 } });
    },
  );
  const width = 2560;
  await page.setViewportSize({ width, height: 1000 });
  for (const [path, title, columns] of [
    ['/requests/cycles', 'Kỳ đặt hàng', 3],
    ['/inventory/stock-balances', 'Tồn kho vật phẩm', 2],
    ['/purchasing/purchase-orders', 'Đơn mua hàng', 4],
    ['/purchasing/quotations', 'Báo giá nhà cung cấp', 4],
    ['/catalog/supplier-prices', 'Lịch sử giá nhà cung cấp', 2],
    ['/requests/requisitions', 'Yêu cầu vật phẩm', 4],
  ] as const) {
    await page.goto(path);
    const region = page.getByRole('region', { name: title, exact: true });
    await expect(region).toBeVisible();
    const panel = (await region.boundingBox())!;
    expect(panel.width).toBeGreaterThan(2200);
    expect(panel.x).toBeLessThan(300);
    expect(width - panel.x - panel.width).toBeLessThan(32);
    const fields = region.locator('.directory-filters > mat-form-field');
    await expect(fields).toHaveCount(columns);
    const first = (await fields.first().boundingBox())!;
    for (const field of await fields.all()) {
      const box = (await field.boundingBox())!;
      expect(Math.abs(first.y - box.y)).toBeLessThan(2);
      expect(Math.abs(first.height - box.height)).toBeLessThan(2);
      expect(Math.abs(first.width - box.width)).toBeLessThan(2);
    }
    if (path === '/purchasing/purchase-orders') {
      const pickers = region.locator('.lookups .picker');
      await expect(pickers).toHaveCount(3);
      for (const picker of await pickers.all()) {
        const box = (await picker.boundingBox())!;
        expect(Math.abs(first.width - box.width)).toBeLessThan(2);
        expect(Math.abs(first.height - box.height)).toBeLessThan(2);
      }
      const filtered = page.waitForRequest((request) => {
        const url = new URL(request.url());
        return (
          url.pathname === '/api/v1/purchase-orders' &&
          url.searchParams.get('from') === '2035-11-01'
        );
      });
      await region.getByLabel('Dự kiến từ ngày', { exact: true }).fill('2035-11-01');
      await filtered;
    }
  }

  const requisitions = page.getByRole('region', { name: 'Yêu cầu vật phẩm', exact: true });
  const search = requisitions.getByRole('textbox', { name: 'Tìm theo số yêu cầu' });
  const sort = requisitions.getByRole('combobox', { name: 'Sắp xếp' });
  await expect(requisitions.getByRole('status')).toHaveText(
    'Không tìm thấy yêu cầu trong phạm vi này.',
  );
  await expect(requisitions.getByRole('navigation', { name: 'Phân trang' })).toHaveCount(0);
  expect(Math.abs((await search.boundingBox())!.y - (await sort.boundingBox())!.y)).toBeLessThan(
    12,
  );

  await page.setViewportSize({ width: 390, height: 844 });
  expect((await sort.boundingBox())!.y).toBeGreaterThan((await search.boundingBox())!.y + 100);
  await search.fill(draft.number);
  await expect(requisitions.getByRole('link', { name: draft.number })).toBeVisible();
  const table = requisitions.getByRole('region', { name: 'Danh sách yêu cầu' });
  expect(await table.evaluate((region) => region.scrollWidth > region.clientWidth)).toBe(true);
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(390);
});

test('confirms cancellation, handles dependency and stale conflicts, and shows read-only history', async ({
  page,
}) => {
  let current = { ...draft, status: 'Draft' };
  let requests = 0;
  let key: string | undefined;
  await page.route('**/api/v1/auth/me', (route) =>
    route.fulfill({
      json: {
        userId: actorId,
        departmentId,
        roles: [],
        mustChangePassword: false,
        permissions: [
          { permission: 'requisitions.view', scope: 'Own' },
          { permission: 'requisitions.cancel', scope: 'Own' },
        ],
      },
    }),
  );
  await page.route('**/api/v1/auth/csrf', (route) =>
    route.fulfill({ status: 204, headers: { 'Set-Cookie': 'XSRF-TOKEN=cancel-fixture; Path=/' } }),
  );
  await page.route(`**/api/v1/requisitions/${id}`, (route) => route.fulfill({ json: current }));
  await page.route(`**/api/v1/requisitions/${id}/cancel`, (route) => {
    const request = route.request();
    const headers = request.headers();
    expect(headers['if-match']).toBe(`"${current.version}"`);
    expect(headers['x-xsrf-token']).toBe('cancel-fixture');
    expect(request.postDataJSON()).toEqual({ reason: 'Không cần nữa' });
    requests++;
    if (requests === 1)
      return route.fulfill({ status: 409, json: { code: 'REQUISITION_DOWNSTREAM_BLOCKED' } });
    if (requests === 2) {
      current = { ...current, version: 'AAAAAAAAAAI=' };
      return route.fulfill({ status: 412, json: { code: 'CONCURRENCY_CONFLICT' } });
    }
    if (requests === 3) {
      key = headers['idempotency-key'];
      return route.abort();
    }
    expect(key).toBeTruthy();
    expect(headers['idempotency-key']).toBe(key);
    return route.fulfill({
      json: (current = {
        ...current,
        status: 'Cancelled',
        version: 'AAAAAAAAAAM=',
        approvalHistory: [
          {
            actorId,
            fromStatus: 'Draft',
            toStatus: 'Cancelled',
            reason: 'Không cần nữa',
            occurredAt: '2026-11-30T03:05:00Z',
          },
        ],
      }),
    });
  });
  await page.goto(`/requests/requisitions/${id}`);
  const cancel = page.getByRole('button', { name: 'Hủy yêu cầu', exact: true });
  const dialog = page.locator('.cdk-overlay-pane:not(.workspace-dialog)').getByRole('dialog');
  const reason = dialog.getByRole('textbox', { name: 'Lý do hủy' });
  const confirm = dialog.getByRole('button', { name: 'Xác nhận hủy' });
  await cancel.press('Enter');
  await expect(dialog).toHaveAccessibleName(/Hủy yêu cầu/);
  await page.keyboard.press('Escape');
  await expect(dialog).not.toBeVisible();
  await expect(cancel).toBeFocused();
  expect(requests).toBe(0);
  await cancel.click();
  await expect(dialog.getByText(draft.number)).toBeVisible();
  await reason.fill('  ');
  await confirm.click();
  await expect(dialog.getByRole('alert')).toHaveText('Vui lòng nhập lý do.');
  expect(requests).toBe(0);
  await reason.fill('  Không cần nữa  ');
  await confirm.click();
  await expect(dialog.getByRole('alert')).toHaveText(/giữ hàng, mua hàng hoặc xuất kho/);
  await confirm.click();
  await expect(page.getByRole('alert')).toHaveText(/kiểm tra nội dung mới/);
  expect(requests).toBe(2);
  await cancel.click();
  await reason.fill('Không cần nữa');
  await confirm.click();
  await expect(dialog.getByRole('alert')).toBeVisible();
  await confirm.click();
  await expect(page.locator('dl').getByText('Đã hủy', { exact: true })).toBeVisible();
  await expect(page.locator('dl').getByText('Không cần nữa', { exact: true })).toBeVisible();
  await expect(page.getByRole('region', { name: 'Lịch sử phê duyệt' })).toBeVisible();
  await expect(cancel).toHaveCount(0);
});

test('shows the latest return reason and the current deadline to an authorized reader', async ({
  page,
}) => {
  await page.route('**/api/v1/auth/me', (route) =>
    route.fulfill({
      json: {
        userId: actorId,
        departmentId,
        roles: [],
        mustChangePassword: false,
        permissions: [
          { permission: 'requisitions.view', scope: 'Own' },
          { permission: 'cycles.view', scope: 'All' },
        ],
      },
    }),
  );
  await page.route(`**/api/v1/order-cycles/${cycleId}`, (route) =>
    route.fulfill({ json: { ...orderCycle, status: 'Closed' } }),
  );
  await page.route(`**/api/v1/requisitions/${id}`, (route) =>
    route.fulfill({
      json: {
        ...draft,
        status: 'Returned',
        approvalHistory: [
          {
            actorId: productId,
            fromStatus: 'PendingApproval',
            toStatus: 'Returned',
            reason: 'Lý do lần đầu',
            occurredAt: '2026-11-28T03:00:00Z',
          },
          {
            actorId: productId,
            fromStatus: 'PendingApproval',
            toStatus: 'Returned',
            reason: 'Bổ sung số lượng',
            occurredAt: '2026-11-29T03:00:00Z',
          },
        ],
      },
    }),
  );
  await page.goto(`/requests/requisitions/${id}`);
  const detail = page.locator('dl');
  await expect(detail.getByText('Trả về chỉnh sửa', { exact: true })).toBeVisible();
  await expect(detail.getByText('Bổ sung số lượng', { exact: true })).toBeVisible();
  await expect(detail.getByText('Lý do lần đầu', { exact: true })).toHaveCount(0);
  await expect(detail.getByText('30/11/2035 17:00:00')).toBeVisible();
  await expect(
    page.getByRole('region', { name: 'Lịch sử phê duyệt' }).getByRole('listitem'),
  ).toHaveCount(2);
  await expect(page.getByRole('button', { name: 'Chỉnh sửa yêu cầu' })).toHaveCount(0);
});

test('reopens a returned request, edits the existing draft and confirms resubmission', async ({
  page,
}) => {
  const returnEntry = {
    actorId: productId,
    fromStatus: 'PendingApproval',
    toStatus: 'Returned',
    reason: 'Sửa số lượng',
    occurredAt: '2026-11-29T03:00:00Z',
  };
  let current = {
    ...draft,
    status: 'Returned',
    assignedApproverId: productId as string | null,
    submittedAt: returnEntry.occurredAt as string | null,
    approvalHistory: [returnEntry],
  };
  let editKey: string | undefined;
  let resubmitKey: string | undefined;
  await page.route('**/api/v1/auth/me', (route) =>
    route.fulfill({
      json: {
        userId: actorId,
        departmentId,
        roles: [],
        mustChangePassword: false,
        permissions: [
          { permission: 'requisitions.view', scope: 'Own' },
          { permission: 'requisitions.edit', scope: 'Own' },
          { permission: 'requisitions.submit', scope: 'Own' },
          { permission: 'cycles.view', scope: 'All' },
        ],
      },
    }),
  );
  await page.route('**/api/v1/auth/csrf', (route) =>
    route.fulfill({
      status: 204,
      headers: { 'Set-Cookie': 'XSRF-TOKEN=correction-fixture; Path=/' },
    }),
  );
  await page.route(`**/api/v1/order-cycles/${cycleId}`, (route) =>
    route.fulfill({ json: orderCycle }),
  );
  await page.route(`**/api/v1/requisitions/${id}`, (route) => {
    if (route.request().method() === 'PUT') {
      expect(route.request().headers()['if-match']).toBe('"AAAAAAAAAAI="');
      expect(route.request().postDataJSON().items[0].quantity).toBe('8.125');
      current = {
        ...current,
        items: [{ ...draft.items[0], quantity: '8.125' }],
        version: 'AAAAAAAAAAM=',
      };
    }
    return route.fulfill({ json: current });
  });
  await page.route(`**/api/v1/requisitions/${id}/edit-returned`, (route) => {
    const headers = route.request().headers();
    expect(headers['if-match']).toBe('"AAAAAAAAAAE="');
    expect(headers['x-xsrf-token']).toBe('correction-fixture');
    if (!editKey) {
      editKey = headers['idempotency-key'];
      return route.abort();
    }
    expect(headers['idempotency-key']).toBe(editKey);
    current = {
      ...current,
      status: 'Draft',
      assignedApproverId: null,
      submittedAt: null,
      version: 'AAAAAAAAAAI=',
      approvalHistory: [
        returnEntry,
        {
          actorId,
          fromStatus: 'Returned',
          toStatus: 'Draft',
          occurredAt: '2026-11-29T04:00:00Z',
          reason: 'Mở để sửa',
        },
      ],
    };
    return route.fulfill({ json: current });
  });
  await page.route(`**/api/v1/requisitions/${id}/submit`, (route) => {
    const headers = route.request().headers();
    expect(headers['if-match']).toBe('"AAAAAAAAAAM="');
    resubmitKey = headers['idempotency-key'];
    current = {
      ...current,
      status: 'PendingApproval',
      version: 'AAAAAAAAAAQ=',
      assignedApproverId: productId,
      submittedAt: '2026-11-29T04:01:00Z',
    };
    return route.fulfill({ json: current });
  });

  await page.goto(`/requests/requisitions/${id}`);
  await page.getByRole('button', { name: 'Chỉnh sửa yêu cầu', exact: true }).click();
  const dialog = page.locator('.cdk-overlay-pane:not(.workspace-dialog)').getByRole('dialog');
  await dialog.getByRole('textbox', { name: /Lý do/ }).fill('Mở để sửa');
  await dialog.getByRole('button', { name: 'Mở bản nháp' }).click();
  await expect(dialog.getByRole('alert')).toBeVisible();
  await dialog.getByRole('button', { name: 'Mở bản nháp' }).click();
  await expect(page).toHaveURL(/\/edit$/);
  await page.getByRole('textbox', { name: 'Số lượng' }).fill('8,125');
  await page.getByRole('button', { name: 'Lưu bản nháp' }).click();
  await expect(page.locator('dl').getByText('Sửa số lượng')).toBeVisible();
  await page.getByRole('button', { name: 'Gửi duyệt lại', exact: true }).click();
  await dialog.getByRole('button', { name: 'Xác nhận gửi duyệt lại' }).click();
  await expect(page.getByText('Chờ phê duyệt', { exact: true })).toBeVisible();
  await expect(page.getByText('8,125')).toBeVisible();
  expect(resubmitKey).toBeTruthy();
  expect(resubmitKey).not.toBe(editKey);
});

test('shows assigned pending work, confirms a reasoned decision and refreshes the queue', async ({
  page,
}) => {
  const submission = {
    actorId,
    fromStatus: 'Draft',
    toStatus: 'PendingApproval',
    reason: null as string | null,
    occurredAt: '2026-11-28T03:00:00Z',
  };
  let current = {
    ...draft,
    assignedApproverId: productId,
    submittedAt: submission.occurredAt,
    status: 'PendingApproval',
    approvalHistory: [submission],
  };
  let calls = 0;
  let retryKey: string | undefined;
  await page.route('**/api/v1/auth/me', (route) =>
    route.fulfill({
      json: {
        userId: productId,
        departmentId,
        displayName: 'Manager',
        roles: [],
        mustChangePassword: false,
        permissions: [
          { permission: 'requisitions.view', scope: 'Department' },
          { permission: 'requisitions.approve', scope: 'Assigned' },
          { permission: 'requisitions.approve', scope: 'Department' },
        ],
      },
    }),
  );
  await page.route('**/api/v1/auth/csrf', (route) =>
    route.fulfill({
      status: 204,
      headers: { 'Set-Cookie': 'XSRF-TOKEN=decision-fixture; Path=/' },
    }),
  );
  await page.route('**/api/v1/requisitions?*', (route) => {
    const query = new URL(route.request().url()).searchParams;
    expect(query.get('assignedToMe')).toBe('true');
    expect(query.get('mine')).toBe('false');
    const items = current.status === 'PendingApproval' ? [current] : [];
    return route.fulfill({ json: { items, page: 1, pageSize: 25, totalCount: items.length } });
  });
  await page.route(`**/api/v1/requisitions/${id}`, (route) => route.fulfill({ json: current }));
  await page.route(`**/api/v1/requisitions/${id}/reject`, (route) => {
    const request = route.request();
    const headers = request.headers();
    expect(headers['if-match']).toBe(`"${current.version}"`);
    expect(headers['x-xsrf-token']).toBe('decision-fixture');
    expect(request.postDataJSON()).toEqual({ reason: 'Không phù hợp' });
    calls++;
    if (calls === 1) {
      current = { ...current, version: 'AAAAAAAAAAI=' };
      return route.fulfill({ status: 412, json: { code: 'CONCURRENCY_CONFLICT' } });
    }
    if (calls === 2) {
      retryKey = headers['idempotency-key'];
      return route.abort();
    }
    expect(retryKey).toBeTruthy();
    expect(headers['idempotency-key']).toBe(retryKey);
    current = {
      ...current,
      status: 'Rejected',
      version: 'AAAAAAAAAAM=',
      approvalHistory: [
        submission,
        {
          actorId: productId,
          fromStatus: 'PendingApproval',
          toStatus: 'Rejected',
          reason: 'Không phù hợp',
          occurredAt: '2026-11-28T04:00:00Z',
        },
      ],
    };
    return route.fulfill({ json: current });
  });
  await page.goto('/requests/requisitions/approval-queue');
  await expect(page.getByRole('heading', { name: 'Chờ tôi phê duyệt' })).toBeVisible();
  await page.getByRole('link', { name: draft.number }).click();
  await page.getByRole('button', { name: 'Từ chối', exact: true }).click();
  const dialog = page.locator('.cdk-overlay-pane:not(.workspace-dialog)').getByRole('dialog');
  const confirm = dialog.getByRole('button', { name: 'Xác nhận quyết định' });
  const reason = dialog.getByRole('textbox', { name: /Lý do/ });
  await reason.fill('  ');
  await confirm.click();
  await expect(dialog.getByRole('alert')).toHaveText('Vui lòng nhập lý do.');
  expect(calls).toBe(0);
  await reason.fill('  Không phù hợp  ');
  await confirm.click();
  await expect(dialog).toHaveCount(0);
  await expect(page.getByRole('alert')).toHaveText(/kiểm tra nội dung mới/);
  expect(calls).toBe(1);
  await page.getByRole('button', { name: 'Từ chối', exact: true }).click();
  await reason.fill('Không phù hợp');
  await confirm.click();
  await expect(dialog.getByRole('alert')).toBeVisible();
  await confirm.click();
  const history = page.getByRole('region', { name: 'Lịch sử phê duyệt' });
  await expect(history.getByText('Không phù hợp')).toBeVisible();
  await expect(history.getByRole('listitem')).toHaveCount(2);
  await expect(page.getByRole('button', { name: 'Phê duyệt', exact: true })).toHaveCount(0);
  await page.getByRole('link', { name: 'Chờ tôi phê duyệt' }).click();
  await expect(page.getByText('Không tìm thấy yêu cầu trong phạm vi này.')).toBeVisible();
});

test('selects a cycle and item, submits exact decimal strings and handles a stale edit', async ({
  page,
}) => {
  const grants = [
    { permission: 'requisitions.view', scope: 'Own' },
    { permission: 'requisitions.create', scope: 'Own' },
    { permission: 'requisitions.edit', scope: 'Own' },
    { permission: 'cycles.view', scope: 'All' },
  ];
  await page.route('**/api/v1/auth/me', (route) =>
    route.fulfill({
      json: {
        userId: actorId,
        departmentId,
        displayName: 'Test',
        roles: [],
        permissions: grants,
        mustChangePassword: false,
      },
    }),
  );
  await page.route('**/api/v1/auth/csrf', (route) =>
    route.fulfill({
      status: 204,
      headers: { 'Set-Cookie': 'XSRF-TOKEN=req-test; Path=/; SameSite=Lax' },
    }),
  );
  await page.route('**/api/v1/departments?*', (route) =>
    route.fulfill({ json: { items: [{ id: departmentId, name: 'Phòng mua thử' }] } }),
  );
  await page.route('**/api/v1/order-cycles?*', (route) =>
    route.fulfill({ json: { items: [orderCycle], page: 1, pageSize: 25, totalCount: 1 } }),
  );
  await page.route(`**/api/v1/order-cycles/${cycleId}`, (route) =>
    route.fulfill({ json: orderCycle }),
  );
  await page.route('**/api/v1/products?*', (route) => {
    expect(new URL(route.request().url()).searchParams.get('isActive')).toBe('true');
    return route.fulfill({
      json: {
        items: [
          {
            id: productId,
            code: 'PEN',
            name: 'Bút',
            isActive: true,
            unitOfMeasureIsActive: true,
            unitOfMeasureName: 'Hộp',
          },
        ],
        page: 1,
        pageSize: 25,
        totalCount: 1,
      },
    });
  });
  let current = draft;
  let created = 0;
  await page.route(/\/api\/v1\/requisitions(?:[/?]|$)/, async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    if (request.method() === 'GET') {
      if (url.pathname.endsWith(id)) return route.fulfill({ json: current });
      expect(url.searchParams.get('mine')).toBe('true');
      return route.fulfill({ json: { items: [], page: 1, pageSize: 25, totalCount: 0 } });
    }
    const body = request.postDataJSON();
    if (request.method() === 'POST') {
      created++;
      expect(request.headers()['idempotency-key']).toBeTruthy();
      expect(body).toEqual({
        cycleId,
        departmentId,
        notes: null,
        items: [
          { productId, quantity: '2.500', reason: 'Z' },
          { productId, quantity: '3.250', reason: 'A' },
        ],
      });
      return route.fulfill({ status: 201, json: draft });
    }
    expect(request.headers()['if-match']).toBe('"AAAAAAAAAAE="');
    expect(body.items[0].quantity).toBe('6.000');
    current = { ...draft, version: 'AAAAAAAAAAI=', notes: 'Đã thay đổi bên máy chủ' };
    return route.fulfill({ status: 412, json: { code: 'CONCURRENCY_CONFLICT' } });
  });

  await page.goto('/requests/requisitions');
  await page.getByRole('link', { name: 'Tạo yêu cầu' }).click();
  await expect(page.getByText('Phòng mua thử')).toBeVisible();
  await page.getByRole('button', { name: 'Chọn kỳ đặt hàng' }).click();
  await page.getByRole('button', { name: /2035-11/ }).click();
  await page.getByRole('button', { name: 'Thêm vật phẩm' }).click();
  await page.getByRole('button', { name: /PEN.*Hộp/ }).click();
  const invalidLine = page.getByRole('group', { name: /PEN.*Hộp/ });
  await invalidLine.getByRole('textbox', { name: 'Số lượng' }).fill('0,0001');
  await page.getByRole('button', { name: 'Lưu bản nháp' }).click();
  await expect(page.getByRole('alert')).toHaveText(/số lượng dương/);
  await invalidLine.getByRole('button', { name: 'Xóa dòng' }).press('Enter');
  await expect(page.getByText('Chưa có vật phẩm.')).toBeVisible();
  for (const [index, [quantity, reason]] of [
    ['2,500', 'Z'],
    ['3,250', 'A'],
  ].entries()) {
    await page.getByRole('button', { name: 'Thêm vật phẩm' }).click();
    await page.getByRole('button', { name: /PEN.*Hộp/ }).click();
    const line = page.getByRole('group', { name: /PEN.*Hộp/ }).nth(index);
    await line.getByRole('textbox', { name: 'Số lượng' }).fill(quantity);
    await line.getByRole('textbox', { name: 'Lý do' }).fill(reason);
  }
  await page.getByRole('button', { name: 'Lưu bản nháp' }).click();
  await expect(page.getByRole('heading', { name: draft.number })).toBeVisible();
  await expect(page.getByText('5,750')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Gửi duyệt', exact: true })).toHaveCount(0);
  await page.getByRole('link', { name: 'Sửa bản nháp' }).click();
  await page.getByLabel('Số lượng').fill('6');
  const pendingConfirmation = page.waitForEvent('dialog');
  const leaving = page.getByRole('link', { name: 'Về danh sách' }).click();
  const confirmation = await pendingConfirmation;
  expect(confirmation.message()).toContain('thay đổi chưa lưu');
  await confirmation.dismiss();
  await leaving;
  await expect(page.getByLabel('Số lượng')).toHaveValue('6');
  await page.getByRole('button', { name: 'Lưu bản nháp' }).click();
  await expect(page.getByRole('alert')).toHaveText(/Bản nháp đã thay đổi/);
  await page.getByRole('button', { name: 'Đối chiếu phiên bản mới' }).click();
  await expect(page.getByText(/Đã thay đổi bên máy chủ/)).toBeVisible();
  await expect(page.getByLabel('Số lượng')).toHaveValue('6');
  expect(created).toBe(1);
});

test('retries list failures and keeps broader viewers read only', async ({ page }) => {
  await page.route('**/api/v1/auth/me', (route) =>
    route.fulfill({
      json: {
        userId: actorId,
        departmentId,
        displayName: 'Test',
        roles: [],
        permissions: [
          { permission: 'requisitions.view', scope: 'All' },
          { permission: 'cycles.view', scope: 'All' },
        ],
        mustChangePassword: false,
      },
    }),
  );
  await page.route('**/api/v1/order-cycles?*', (route) =>
    route.fulfill({ json: { items: [orderCycle], page: 1, pageSize: 25, totalCount: 1 } }),
  );
  let failed = false;
  let filtered = false;
  await page.route('**/api/v1/requisitions?*', (route) => {
    const query = new URL(route.request().url()).searchParams;
    expect(query.get('mine')).toBe('false');
    if (!failed) {
      failed = true;
      return route.fulfill({ status: 503 });
    }
    filtered ||= query.get('cycleId') === cycleId && query.get('search') === 'REQ';
    const items = filtered ? [draft] : [];
    return route.fulfill({ json: { items, page: 1, pageSize: 25, totalCount: items.length } });
  });
  await page.route(`**/api/v1/requisitions/${id}`, (route) => route.fulfill({ json: draft }));
  await page.goto('/requests/requisitions');
  await expect(page.getByRole('alert')).toBeVisible();
  await page.getByRole('button', { name: 'Thử lại' }).click();
  await expect(page.getByText('Không tìm thấy yêu cầu trong phạm vi này.')).toBeVisible();
  await expect(page.getByRole('link', { name: 'Tạo yêu cầu' })).toHaveCount(0);
  await page.getByRole('textbox', { name: 'Tìm theo số yêu cầu' }).fill('REQ');
  await page.getByRole('button', { name: 'Lọc theo kỳ đặt hàng' }).click();
  await page.getByRole('button', { name: /2035-11/ }).click();
  await page.getByRole('link', { name: draft.number }).click();
  await expect(page.getByRole('heading', { name: draft.number })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Sửa bản nháp' })).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Gửi duyệt', exact: true })).toHaveCount(0);
  expect(filtered).toBe(true);
});

test('reviews the saved quantities, retries the same submit intent and shows the read-only result', async ({
  page,
}) => {
  let current = {
    ...draft,
    submittedAt: null as string | null,
    assignedApproverId: null as string | null,
  };
  let calls = 0;
  let originalKey: string | undefined;
  await mockSubmitAuth();
  await page.route(`**/api/v1/requisitions/${id}`, (route) => route.fulfill({ json: current }));
  await page.route(`**/api/v1/requisitions/${id}/submit`, (route) => {
    const request = route.request();
    const headers = request.headers();
    expect(headers['if-match']).toBe(`"${current.version}"`);
    expect(headers['x-xsrf-token']).toBe('submit-fixture');
    expect(request.postDataJSON()).toEqual({ reason: 'Hàng tháng' });
    calls++;
    if (calls === 1) {
      current = {
        ...current,
        version: 'AAAAAAAAAAI=',
        items: [{ ...draft.items[0], quantity: '6.250' }],
      };
      return route.fulfill({ status: 412, json: { code: 'CONCURRENCY_CONFLICT' } });
    }
    if (calls === 2) {
      originalKey = headers['idempotency-key'];
      expect(originalKey).toBeTruthy();
      return route.abort();
    }
    expect(headers['idempotency-key']).toBe(originalKey);
    current = {
      ...current,
      status: 'PendingApproval',
      assignedApproverId: productId,
      submittedAt: '2026-11-28T03:00:00Z',
      version: 'AAAAAAAAAAM=',
    };
    return route.fulfill({ json: current });
  });
  await page.goto(`/requests/requisitions/${id}`);
  await page.getByRole('button', { name: 'Gửi duyệt', exact: true }).click();
  const dialog = page.locator('.cdk-overlay-pane:not(.workspace-dialog)').getByRole('dialog');
  await expect(dialog.getByText(draft.number)).toBeVisible();
  await expect(dialog.getByText(/30\/11\/2035 17:00:00/)).toBeVisible();
  await dialog.getByRole('button', { name: 'Quay lại' }).click();
  await expect(dialog).toHaveCount(0);
  expect(calls).toBe(0);
  await page.getByRole('button', { name: 'Gửi duyệt', exact: true }).click();
  await dialog.getByRole('textbox', { name: /Ghi chú gửi duyệt/ }).fill('  Hàng tháng  ');
  await dialog.getByRole('button', { name: 'Xác nhận gửi duyệt' }).click();
  await expect(dialog).toHaveCount(0);
  await expect(page.getByRole('alert')).toHaveText(/kiểm tra nội dung mới/);
  await expect(page.getByText('6,250')).toBeVisible();
  expect(calls).toBe(1);
  await page.getByRole('button', { name: 'Gửi duyệt', exact: true }).click();
  await dialog.getByRole('textbox', { name: /Ghi chú gửi duyệt/ }).fill('Hàng tháng');
  await dialog.getByRole('button', { name: 'Xác nhận gửi duyệt' }).click();
  await expect(dialog.getByRole('alert')).toBeVisible();
  await dialog.getByRole('button', { name: 'Xác nhận gửi duyệt' }).click();
  await expect(page.getByText('Đã gửi yêu cầu phê duyệt thành công.')).toBeVisible();
  await expect(page.getByText('Chờ phê duyệt', { exact: true })).toBeVisible();
  await expect(page.getByText('28/11/2026 10:00:00')).toBeVisible();
  await expect(page.getByText('6,250')).toBeVisible();
  await expect(page.getByRole('link', { name: 'Sửa bản nháp' })).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Gửi duyệt', exact: true })).toHaveCount(0);
  expect(calls).toBe(3);

  async function mockSubmitAuth() {
    await page.route('**/api/v1/auth/me', (route) =>
      route.fulfill({
        json: {
          userId: actorId,
          departmentId,
          displayName: 'Test',
          roles: [],
          permissions: [
            { permission: 'requisitions.view', scope: 'Own' },
            { permission: 'requisitions.edit', scope: 'Own' },
            { permission: 'requisitions.submit', scope: 'Own' },
            { permission: 'cycles.view', scope: 'All' },
          ],
          mustChangePassword: false,
        },
      }),
    );
    await page.route('**/api/v1/auth/csrf', (route) =>
      route.fulfill({
        status: 204,
        headers: { 'Set-Cookie': 'XSRF-TOKEN=submit-fixture; Path=/; SameSite=Lax' },
      }),
    );
    await page.route(`**/api/v1/order-cycles/${cycleId}`, (route) =>
      route.fulfill({ json: orderCycle }),
    );
  }
});
