import { expect, test } from '@playwright/test';

const id = '018f48e3-8a35-7bf1-93ef-749b9f3a0b27';
const cycle = {
  id,
  code: '2026-11',
  deadlineAt: '2026-11-30T10:00:00.1234567Z',
  status: 'Open',
  reopenedReason: null,
  createdAt: '2026-11-01T12:30:00Z',
  updatedAt: null,
  version: 'AAAAAAAAAAE=',
};

for (const timeZoneId of ['America/Los_Angeles', 'Asia/Tokyo']) {
  test.describe(timeZoneId, () => {
    test.use({ timezoneId: timeZoneId });

    test('lists and opens a permitted cycle using Vietnam time', async ({ page }) => {
      await page.route('**/api/v1/auth/me', (route) =>
        route.fulfill({
          json: {
            userId: id,
            displayName: 'Kiểm thử',
            departmentId: null,
            roles: [],
            permissions: [{ permission: 'cycles.view', scope: 'All' }],
            mustChangePassword: false,
          },
        }),
      );
      await page.route('**/api/v1/order-cycles?*', (route) =>
        route.fulfill({
          json: {
            items: [cycle],
            totalCount: 1,
            page: 1,
            pageSize: 25,
          },
        }),
      );
      await page.route(`**/api/v1/order-cycles/${id}`, (route) => route.fulfill({ json: cycle }));
      await page.goto('/requests/cycles');
      await expect(page.getByText('30/11/2026 17:00:00.1234567')).toBeVisible();
      await page.getByRole('link', { name: '2026-11' }).click();
      const detail = page.getByRole('dialog', { name: 'Chi tiết kỳ đặt hàng' });
      await expect(detail.getByRole('heading', { name: 'Chi tiết kỳ đặt hàng' })).toBeVisible();
      await expect(detail.getByText('30/11/2026 17:00:00.1234567')).toBeVisible();
    });
  });
}

test('creates, edits, opens, extends, closes and reopens a cycle', async ({ page }) => {
  let current = { ...cycle, status: 'Draft', version: 'AAAAAAAAAAE=' };
  const actions: string[] = [];
  let createAttempts = 0;
  let createKey: string | undefined;
  let version = 1;
  let reopenReplayAfterClose = false;
  await page.route('**/api/v1/auth/me', (route) =>
    route.fulfill({
      json: {
        userId: id,
        displayName: 'Purchasing',
        departmentId: null,
        roles: [],
        permissions: [
          { permission: 'cycles.view', scope: 'All' },
          { permission: 'cycles.manage', scope: 'All' },
        ],
        mustChangePassword: false,
      },
    }),
  );
  await page.route('**/api/v1/auth/csrf', (route) =>
    route.fulfill({
      status: 204,
      headers: { 'Set-Cookie': 'XSRF-TOKEN=cycle-test; Path=/; SameSite=Lax' },
    }),
  );
  await page.route(/\/api\/v1\/order-cycles(?:[/?]|$)/, async (route) => {
    const request = route.request();
    const path = new URL(request.url()).pathname;
    if (request.method() === 'GET') {
      return route.fulfill({
        json: path.endsWith(id) ? current : { items: [], totalCount: 0, page: 1, pageSize: 25 },
      });
    }
    const headers = request.headers();
    const body = request.postDataJSON() as { code?: string; deadlineAt?: string; reason?: string };
    if (path.endsWith('order-cycles')) {
      expect(body.deadlineAt).toBe('2026-11-30T10:00:00.1234567Z');
      if (++createAttempts === 1) {
        createKey = headers['idempotency-key'];
        expect(createKey).toBeTruthy();
        return route.fulfill({ status: 503 });
      }
      expect(headers['idempotency-key']).toBe(createKey);
      return route.fulfill({ status: 201, json: current });
    }
    expect(headers['if-match']).toBe(`"${current.version}"`);
    if (request.method() === 'PUT') {
      expect(body).toEqual({ code: '2026-12', deadlineAt: '2026-11-30T10:00:00.1234567Z' });
      current = { ...current, code: '2026-12', version: String(++version) };
      return route.fulfill({ json: current });
    }
    expect(headers['idempotency-key']).toBeTruthy();
    const action = path.split('/').at(-1) ?? '';
    actions.push(action);
    if (action === 'extend-deadline')
      expect(body).toEqual({ deadlineAt: '2026-12-02T10:00:00Z', reason: 'Gia hạn thử' });
    if (action === 'reopen')
      expect(body).toEqual({ deadlineAt: '2026-12-04T10:00:00Z', reason: 'Mở lại thử' });
    current = {
      ...current,
      status: action === 'close' ? 'Closed' : 'Open',
      deadlineAt: body.deadlineAt ?? current.deadlineAt,
      version: String(++version),
    };
    if (action === 'reopen' && reopenReplayAfterClose) {
      const replay = current;
      current = { ...current, status: 'Closed', version: String(++version) };
      return route.fulfill({ json: replay });
    }
    return route.fulfill({ json: current });
  });

  await page.goto('/requests/cycles');
  await page.getByRole('link', { name: 'Tạo kỳ đặt hàng' }).click();
  await page.getByLabel('Mã kỳ (YYYY-MM)').fill('2026-11');
  await page.getByLabel('Ngày hạn gửi (giờ Việt Nam)').fill('2026-11-30');
  await page.getByLabel('Giờ hạn gửi (giờ Việt Nam)').fill('17:00:00.1234567');
  await page.getByRole('button', { name: 'Lưu kỳ đặt hàng' }).click();
  await expect(page.getByRole('alert')).toBeVisible();
  await page.getByRole('button', { name: 'Lưu kỳ đặt hàng' }).click();
  await expect(page.getByRole('heading', { name: 'Chi tiết kỳ đặt hàng' })).toBeVisible();
  await page.getByRole('link', { name: 'Sửa bản nháp' }).click();
  await expect(page.getByLabel('Giờ hạn gửi (giờ Việt Nam)')).toHaveValue('17:00:00.1234567');
  await page.getByLabel('Mã kỳ (YYYY-MM)').fill('2026-12');
  await page.getByRole('button', { name: 'Lưu kỳ đặt hàng' }).click();
  await expect(page.getByText('2026-12', { exact: true })).toBeVisible();
  await clickAction('Mở kỳ');
  await clickAction('Gia hạn', '2026-12-02', 'Gia hạn thử');
  await clickAction('Đóng kỳ');
  await clickAction('Mở lại kỳ', '2026-12-04', 'Mở lại thử');
  await expect(page.getByText('04/12/2026 17:00:00')).toBeVisible();
  expect(actions).toEqual(['open', 'extend-deadline', 'close', 'reopen']);

  await clickAction('Đóng kỳ');
  reopenReplayAfterClose = true;
  await clickAction('Mở lại kỳ', '2026-12-04', 'Mở lại thử');
  await expect(page.getByRole('button', { name: 'Mở lại kỳ', exact: true })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Gia hạn', exact: true })).toHaveCount(0);

  async function clickAction(label: string, date?: string, reason?: string) {
    await page.getByRole('button', { name: label, exact: true }).click();
    const dialog = page.locator('.cdk-overlay-pane:not(.workspace-dialog)').getByRole('dialog');
    if (date && reason) {
      const deadlineDate = dialog.getByLabel('Ngày hạn mới (giờ Việt Nam)');
      await expect(deadlineDate).toBeFocused();
      await deadlineDate.fill(date);
      await dialog.getByLabel('Giờ hạn mới (giờ Việt Nam)').fill('17:00');
      await dialog.getByLabel('Lý do').fill(reason);
    }
    await dialog.getByRole('button', { name: 'Xác nhận' }).click();
    await expect(dialog).not.toBeVisible();
  }
});
