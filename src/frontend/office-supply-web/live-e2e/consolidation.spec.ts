import { expect, Page, test } from '@playwright/test';
import { execFileSync } from 'node:child_process';
import { readFileSync } from 'node:fs';

type Account = 'BUYER' | 'ADMIN';

function credential(key: string): string {
  const value = process.env['QLVPP_S48_' + key];
  if (!value) throw new Error('Missing isolated browser fixture configuration.');
  return value;
}

async function signIn(page: Page, account: Account) {
  const user = credential(account);
  const temporary = credential(account + '_FIRST');
  const password = credential(account + '_NEXT');
  const login = page.getByRole('button', { name: 'Đăng nhập', exact: true });
  await page.goto('/login');
  await page.getByLabel('Tên đăng nhập', { exact: true }).fill(user);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(temporary);
  await login.click();
  await expect(page).toHaveURL(/\/change-password$/);
  await page.getByLabel('Mật khẩu hiện tại', { exact: true }).fill(temporary);
  await page.getByLabel('Mật khẩu mới', { exact: true }).fill(password);
  await page.getByLabel('Nhập lại mật khẩu mới', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Đổi mật khẩu', exact: true }).click();
  await expect(page.getByText('Mật khẩu đã được đổi. Vui lòng đăng nhập lại.')).toBeVisible();
  await page.getByLabel('Tên đăng nhập', { exact: true }).fill(user);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
  await login.click();
  await expect(page).toHaveURL(/\/account$/);
}

test('a request is created, approved, reserved and released through the real SQL-backed API', async ({
  browser,
  page,
}) => {
  await signIn(page, 'BUYER');
  const requests = '/api/v1/requisitions';
  const postResponse = (actor: Page, path: string) =>
    actor.waitForResponse(
      (response) =>
        response.request().method() === 'POST' && new URL(response.url()).pathname === path,
    );
  await page.getByRole('link', { name: 'Yêu cầu vật phẩm' }).click();
  await page.getByRole('link', { name: 'Tạo yêu cầu' }).click();
  await page.getByRole('button', { name: 'Chọn kỳ đặt hàng' }).click();
  await page.getByRole('textbox', { name: 'Tìm kỳ đang mở' }).fill('2098-09');
  await page.getByRole('button', { name: /2098-09/ }).click();
  await page.getByRole('button', { name: 'Thêm vật phẩm' }).click();
  await page.getByRole('textbox', { name: 'Tìm vật phẩm' }).fill('S48-P00');
  await page.getByRole('button', { name: /S48-P00/ }).click();
  await page.getByRole('textbox', { name: 'Số lượng' }).fill('10');
  const creating = postResponse(page, requests);
  await page.getByRole('button', { name: 'Lưu bản nháp' }).click();
  const created = await creating;
  expect(created.status()).toBe(201);
  const draft = (await created.json()) as {
    id: string;
    number: string;
    status: string;
    items: { id: string }[];
  };
  expect(draft.status).toBe('Draft');
  expect(draft.items).toHaveLength(1);
  const reviewerContext = await browser.newContext({
    baseURL: credential('LIVE_URL'),
    ignoreHTTPSErrors: true,
  });
  try {
    const reviewer = await reviewerContext.newPage();
    await signIn(reviewer, 'ADMIN');
    await page.getByRole('button', { name: 'Gửi duyệt', exact: true }).click();
    const submitting = postResponse(page, requests + '/' + draft.id + '/submit');
    await page
      .locator('.cdk-overlay-pane:not(.workspace-dialog)')
      .getByRole('dialog')
      .getByRole('button', { name: 'Xác nhận gửi duyệt' })
      .click();
    const submitted = await submitting;
    expect(submitted.status()).toBe(200);
    expect((await submitted.json()).status).toBe('PendingApproval');
    await reviewer.getByRole('link', { name: 'Yêu cầu vật phẩm' }).click();
    await reviewer.getByRole('link', { name: 'Chờ tôi phê duyệt' }).click();
    await reviewer.getByRole('link', { name: draft.number }).click();
    await reviewer.getByRole('button', { name: 'Phê duyệt', exact: true }).click();
    const approving = postResponse(reviewer, requests + '/' + draft.id + '/approve');
    await reviewer
      .locator('.cdk-overlay-pane:not(.workspace-dialog)')
      .getByRole('dialog')
      .getByRole('button', { name: 'Xác nhận quyết định' })
      .click();
    const approved = await approving;
    expect(approved.status()).toBe(200);
    expect((await approved.json()).status).toBe('Approved');
    await expect(reviewer.getByRole('link', { name: 'Tổng hợp nhu cầu' })).toHaveCount(0);
    await reviewer.goto('/purchasing/consolidation');
    await expect(reviewer).toHaveURL(/\/account$/);
    expect((await reviewer.request.get('/api/v1/consolidations/shortages')).status()).toBe(403);
  } finally {
    await reviewerContext.close();
  }
  await page.goto('/account');
  const api = '/api/v1/consolidations';
  const grid = page.getByRole('table', { name: 'Nhu cầu đã duyệt' });
  const detail = page.getByRole('region', { name: /Giữ hàng cho/ });
  const history = page.getByRole('table', { name: 'Lịch sử giữ hàng' });
  const reserve = detail.getByRole('button', { name: 'Giữ hàng', exact: true });
  const dialog = page.locator('.cdk-overlay-pane:not(.workspace-dialog)').getByRole('dialog');
  await page.getByRole('link', { name: 'Tổng hợp nhu cầu' }).click();
  await expect(grid.locator('tbody tr')).toHaveCount(25);
  await page.getByRole('button', { name: 'Trang sau', exact: true }).click();
  await expect(grid.locator('tbody tr')).toHaveCount(3);
  await select('Kỳ đặt hàng', '2098-08');
  await expect(grid.locator('tbody tr')).toHaveCount(25);
  await select('Phòng ban', 'S48-DEPT');
  await select('Vật phẩm', 'S48-P01');
  await expect(grid.locator('tbody tr')).toHaveCount(1);
  await grid.getByRole('button', { name: 'Xem giữ hàng' }).click();
  await expect(detail.getByText(/0,000 · Kho trung tâm/)).toBeVisible();
  await expect(reserve).toBeDisabled();
  await select('Vật phẩm', 'S48-P00');
  await select('Kỳ đặt hàng', '2098-09');
  await grid.getByRole('button', { name: 'Xem giữ hàng' }).click();
  await expect(detail.getByText(/10,000 · Kho trung tâm/)).toBeVisible();
  await reserve.click();
  await dialog.getByLabel(/Số lượng giữ/).fill('2,375');

  const postKeys: string[] = [];
  let finishDeclinedResponse: (() => void) | undefined;
  const delayDeclinedResponse = new Promise<void>((resolve) => {
    finishDeclinedResponse = resolve;
  });
  let failRefresh = false;
  await page.route(
    (url) => url.pathname === api + '/reservations',
    async (route) => {
      if (route.request().method() !== 'POST') return route.continue();
      postKeys.push(route.request().headers()['idempotency-key']);
      const response = await route.fetch();
      expect(response.status()).toBe(201);
      expect(response.headers()['etag']).toMatch(/^"[A-Za-z0-9+/]{11}="$/);
      if (postKeys.length === 1) {
        await delayDeclinedResponse;
        await route.fulfill({ status: 503, contentType: 'application/json', body: '{}' });
      } else {
        failRefresh = true;
        await route.fulfill({ response });
      }
    },
  );
  await page.route(
    (url) => url.pathname === api + '/shortages' && url.searchParams.has('requisitionId'),
    async (route) => {
      if (!failRefresh) return route.continue();
      failRefresh = false;
      return route.fulfill({ status: 503, contentType: 'application/json', body: '{}' });
    },
  );
  await dialog.getByRole('button', { name: 'Xác nhận giữ' }).click();
  const pending = dialog.getByRole('button', { name: 'Xác nhận giữ' });
  await expect(pending).toBeDisabled();
  await pending.dispatchEvent('click');
  finishDeclinedResponse?.();
  await expect(dialog.getByRole('alert')).toContainText('Chưa xác nhận được kết quả');
  await dialog.getByRole('button', { name: 'Thử lại cùng yêu cầu' }).click();
  await expect(page.getByText('Đã giữ hàng.', { exact: true })).toBeVisible();
  await expect(page.getByRole('alert')).toContainText('Không tải được chi tiết');
  expect(postKeys).toHaveLength(2);
  expect(postKeys[0]).toBe(postKeys[1]);
  await page.unrouteAll({ behavior: 'wait' });
  await page.getByRole('button', { name: 'Tải lại dữ liệu', exact: true }).click();
  await expect(history.locator('tbody tr')).toHaveCount(1);
  await expect(detail.getByText(/7,625 · Kho trung tâm/)).toBeVisible();
  await expect(grid.getByRole('cell', { name: '2,375', exact: true })).toBeVisible();
  await expect(grid.getByRole('cell', { name: '7,625', exact: true })).toBeVisible();
  reconcileWhileHeld();

  await history.getByRole('button', { name: 'Nhả giữ', exact: true }).click();
  await dialog.getByRole('button', { name: 'Xác nhận nhả' }).click();
  await expect(dialog.getByRole('alert')).toContainText('Nhập lý do');
  await dialog.getByLabel('Lý do nhả hàng').fill('Nhả lượng đã giữ để kiểm thử');
  await dialog.getByRole('button', { name: 'Xác nhận nhả' }).click();
  await expect(page.getByText('Đã nhả giữ hàng.', { exact: true })).toBeVisible();
  await expect(history.getByText('Hết lượng giữ')).toBeVisible();
  await expect(detail.getByText(/10,000 · Kho trung tâm/)).toBeVisible();

  await reserve.click();
  await dialog.getByLabel(/Số lượng giữ/).fill('1,125');
  await dialog.getByRole('button', { name: 'Xác nhận giữ' }).click();
  await expect(history.locator('tbody tr')).toHaveCount(2);
  const historyPath = api + '/requisition-items/' + draft.items[0].id + '/reservations';
  const fetched = await page.request.get(historyPath);
  expect(fetched.status()).toBe(200);
  const body = (await fetched.json()) as {
    items: { id: string; activeHeld: string; version: string; warehouse: { id: string } }[];
  };
  const active = body.items.find((row) => row.activeHeld === '1.125');
  expect(active).toBeDefined();
  if (!active) throw new Error('Missing held reservation in persisted history.');
  await history.getByRole('button', { name: 'Nhả giữ', exact: true }).click();
  const csrf = await page.request.get('/api/v1/auth/csrf');
  const header = csrf
    .headersArray()
    .find(
      (entry) => entry.name.toLowerCase() === 'set-cookie' && entry.value.startsWith('XSRF-TOKEN='),
    );
  const token = header?.value.split(';')[0].slice('XSRF-TOKEN='.length);
  if (!token) throw new Error('Missing CSRF fixture token.');
  for (const [requisitionItemId, quantity, code] of [
    [draft.items[0].id, '10.001', 'ALLOCATION_EXCEEDED'],
    [credential('ITEM_ID'), '9', 'INSUFFICIENT_STOCK'],
  ]) {
    const refused = await page.request.post(api + '/reservations', {
      headers: {
        'X-XSRF-TOKEN': decodeURIComponent(token),
        'Idempotency-Key': crypto.randomUUID(),
      },
      data: { requisitionItemId, warehouseId: active.warehouse.id, quantity },
    });
    expect(refused.status()).toBe(409);
    expect((await refused.json()).code).toBe(code);
  }
  const other = await page.request.post(api + '/reservations/' + active.id + '/release', {
    headers: {
      'X-XSRF-TOKEN': decodeURIComponent(token),
      'Idempotency-Key': crypto.randomUUID(),
      'If-Match': `"${active.version}"`,
    },
    data: { reason: 'Phiên thứ hai nhả trước' },
  });
  expect(other.status()).toBe(200);
  const released = (await other.json()) as { version: string; activeHeld: string };
  expect(released.version).not.toBe(active.version);
  expect(other.headers()['etag']).toBe('"' + released.version + '"');
  expect(released.activeHeld).toBe('0.000');
  await dialog.getByLabel('Lý do nhả hàng').fill('Yêu cầu với phiên bản cũ');
  await dialog.getByRole('button', { name: 'Xác nhận nhả' }).click();
  await expect(dialog.getByRole('alert')).toContainText('Phiên bản đã đổi');
  await dialog.getByRole('button', { name: 'Tải lại dữ liệu' }).click();
  await expect(history.getByText('Hết lượng giữ')).toHaveCount(2);
  await expect(detail.getByText(/10,000 · Kho trung tâm/)).toBeVisible();

  const inventory = await page.context().newPage();
  try {
    await inventory.goto('/inventory/stock-balances');
    await expect(inventory.getByRole('heading', { name: 'Tồn kho vật phẩm' })).toBeVisible();
    const balance = inventory.getByRole('row').filter({ hasText: 'S48-P00' });
    await expect(balance.getByRole('cell', { name: '10,000', exact: true })).toHaveCount(2);
    await expect(balance.getByRole('cell', { name: '0,000', exact: true })).toBeVisible();
    await inventory
      .getByRole('main')
      .getByRole('link', { name: 'Lịch sử biến động tồn kho' })
      .click();
    const movement = inventory.getByRole('row').filter({ hasText: 'S48-P00' });
    await expect(movement).toHaveCount(1);
    await expect(movement.getByText('Nhập kho', { exact: true })).toBeVisible();
  } finally {
    await inventory.close();
  }

  revokePurchasingRole();
  await page.getByRole('button', { name: 'Tải lại dữ liệu', exact: true }).click();
  await expect(page).toHaveURL(/\/login(?:\?|$)/);
  await expect(grid.locator('tbody tr')).toHaveCount(0);
  const denied = await page.request.get(api + '/shortages');
  expect(denied.status()).toBe(401);

  async function select(label: string, code: string) {
    await page.getByRole('button', { name: label, exact: true }).click();
    await page.getByRole('searchbox', { name: label, exact: true }).fill(code);
    await page.getByRole('button', { name: new RegExp(code) }).click();
  }
});

function revokePurchasingRole() {
  const buyer = credential('BUYER');
  if (!/^s48-buyer-[a-f0-9]{32}$/.test(buyer)) {
    throw new Error('Unexpected fixture user.');
  }
  runFixtureSql(`SET XACT_ABORT ON; BEGIN TRANSACTION;
    DECLARE @userId uniqueidentifier = (SELECT Id FROM [identity].Users WHERE NormalizedUserName=N'${buyer.toUpperCase()}');
    DELETE FROM [identity].UserRoles
    WHERE UserId=@userId AND RoleId=(SELECT Id FROM [identity].Roles WHERE NormalizedName=N'PURCHASINGSTAFF');
    IF @@ROWCOUNT <> 1 THROW 51000, 'Expected exactly one fixture role.', 1;
    UPDATE [identity].Users SET PermissionVersion=PermissionVersion+1 WHERE Id=@userId;
    COMMIT;`);
}

function reconcileWhileHeld() {
  const script = readFileSync('live-e2e/reconcile-inventory.sql', 'utf8');
  expect(
    runFixtureSql(`SET NOCOUNT ON; SET TRANSACTION ISOLATION LEVEL SERIALIZABLE; BEGIN TRANSACTION;
    IF (SELECT COUNT(*) FROM inventory.StockBalances WHERE OnHand=10 AND Reserved=2.375)=0
        THROW 51000, 'Expected committed nonzero held quantity.', 1;
    ${script}
    COMMIT;`).trim(),
  ).toBe('0');
}

function runFixtureSql(sql: string) {
  const server = credential('LOCALDB');
  const catalog = credential('CATALOG');
  if (
    !/^\(localdb\)\\QLVPP_S48_[a-f0-9]{8}$/.test(server) ||
    !/^QLVPP_S48_[a-f0-9]{10}_Browser$/.test(catalog)
  ) {
    throw new Error('Unexpected isolated browser fixture catalog.');
  }
  return execFileSync(
    'sqlcmd',
    ['-S', server, '-d', catalog, '-E', '-I', '-b', '-h', '-1', '-W', '-Q', sql],
    {
      encoding: 'utf8',
    },
  );
}
