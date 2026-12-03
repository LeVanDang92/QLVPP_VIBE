import { APIResponse, expect, Locator, Page, test } from '@playwright/test';
import { execFileSync } from 'node:child_process';

const quotes = '/api/v1/quotations';
const prices = '/api/v1/supplier-prices';
const quoteUi = '/purchasing/quotations';
const priceUi = '/catalog/supplier-prices';
function fixture(key: string): string {
  const value = process.env['QLVPP_S54_' + key];
  if (!value) throw new Error('Missing isolated fixture configuration.');
  return value;
}
async function login(page: Page, account: 'BUYER' | 'READER' | 'ADMIN') {
  const user = fixture(account),
    first = fixture(account + '_FIRST'),
    next = fixture(account + '_NEXT');
  const submit = page.getByRole('button', { name: 'Đăng nhập', exact: true });
  await page.goto('/login');
  await page.getByLabel('Tên đăng nhập', { exact: true }).fill(user);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(first);
  await submit.click();
  await expect(page).toHaveURL(/\/change-password$/);
  await page.getByLabel('Mật khẩu hiện tại', { exact: true }).fill(first);
  await page.getByLabel('Mật khẩu mới', { exact: true }).fill(next);
  await page.getByLabel('Nhập lại mật khẩu mới', { exact: true }).fill(next);
  await page.getByRole('button', { name: 'Đổi mật khẩu', exact: true }).click();
  await expect(page.getByText('Mật khẩu đã được đổi. Vui lòng đăng nhập lại.')).toBeVisible();
  await page.getByLabel('Tên đăng nhập', { exact: true }).fill(user);
  await page.getByLabel('Mật khẩu', { exact: true }).fill(next);
  await submit.click();
  await expect(page).toHaveURL(/\/account$/);
}
const watch = (page: Page, method: string, path: string) =>
  page.waitForResponse(
    (res) => new URL(res.url()).pathname === path && res.request().method() === method,
    { timeout: 12_000 },
  );
const vnDate = (days = 0) =>
  new Intl.DateTimeFormat('sv-SE', {
    timeZone: 'Asia/Ho_Chi_Minh',
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  }).format(new Date(Date.now() + days * 86400000));
async function successful(response: Promise<APIResponse>, expected: number) {
  expect((await response).status()).toBe(expected);
}
async function pick(container: Page | Locator, kind: 'Nhà cung cấp' | 'Vật phẩm', option: RegExp) {
  await container.getByRole('button', { name: 'Chọn ' + kind, exact: true }).click();
  await container.getByRole('button', { name: option }).click();
}
interface SavedQuote {
  id: string;
  number: string;
  version: string;
  supplierId: string;
  validUntil: string;
  items: { id: string; productId: string; quantity: string; unitPrice?: string }[];
}

test('real quotation and supplier-price workflow, stale comparison, replay and scoped access', async ({
  page,
  browser,
}) => {
  await login(page, 'BUYER');
  await page
    .getByRole('navigation', { name: 'Phân hệ' })
    .getByRole('link', { name: 'Báo giá', exact: true })
    .click();
  await expect(page.getByRole('heading', { name: 'Báo giá nhà cung cấp' })).toBeVisible();
  await expect(page.getByText('Trang 1 · 25 báo giá')).toBeVisible();
  // A fresh database may place all seeded records on page 1. Creating one makes pagination observable.
  await page.getByRole('link', { name: 'Tạo báo giá' }).click();
  const editor = page.getByRole('dialog', { name: 'Thêm báo giá' });
  const detail = page.getByRole('dialog', { name: 'Chi tiết báo giá' });
  await pick(editor, 'Nhà cung cấp', /S54-SUP/);
  await page.getByLabel('Hiệu lực đến hết ngày').fill(vnDate(20));
  await page.getByRole('button', { name: 'Thêm dòng vật phẩm' }).click();
  await pick(editor, 'Vật phẩm', /S54-PROD/);
  await page.getByLabel('Số lượng').fill('1,345');
  await page.getByLabel('Đơn giá').fill('100,0001');
  const create = watch(page, 'POST', quotes);
  await page.getByRole('button', { name: 'Lưu bản nháp' }).click();
  const created = await create;
  expect(created.status()).toBe(201);
  const draft: SavedQuote = await created.json();
  expect(draft.validUntil).toBe(vnDate(20));
  expect(draft.items[0].quantity).toBe('1.345');
  expect(draft.items[0].unitPrice).toBe('100.0001');
  await expect(page.getByRole('heading', { name: new RegExp(draft.number) })).toBeVisible();

  await detail.getByRole('link', { name: 'Sửa bản nháp', exact: true }).click();
  await page.getByLabel('Số lượng').fill('2,345');
  page.once('dialog', (prompt) => prompt.dismiss());
  await page.getByRole('link', { name: '← Quay lại' }).click();
  await expect(page).toHaveURL(/\/edit$/);
  await successful(page.request.get('/api/v1/auth/csrf'), 204);
  const csrf = (await page.context().cookies()).find(
    (cookie) => cookie.name === 'XSRF-TOKEN',
  )?.value;
  expect(csrf).toBeTruthy();
  await successful(
    page.request.put(quotes + '/' + draft.id, {
      data: {
        supplierId: draft.supplierId,
        currency: 'VND',
        validUntil: draft.validUntil,
        notes: 'Concurrent change',
        items: [{ productId: draft.items[0].productId, quantity: '1.345', unitPrice: '100.0001' }],
      },
      headers: {
        'X-XSRF-TOKEN': decodeURIComponent(csrf ?? ''),
        'If-Match': '"' + draft.version + '"',
      },
    }),
    200,
  );
  const oldPut = watch(page, 'PUT', quotes + '/' + draft.id);
  await page.getByRole('button', { name: 'Lưu bản nháp' }).click();
  expect((await oldPut).status()).toBe(412);
  await page.getByRole('button', { name: 'Tải và so sánh' }).click();
  await expect(page.getByText('Concurrent change')).toBeVisible();
  await page.getByRole('button', { name: 'Dùng phiên bản hiện tại và bỏ chỉnh sửa cũ' }).click();
  await page.getByLabel('Số lượng').fill('2,345');
  const updated = watch(page, 'PUT', quotes + '/' + draft.id);
  await page.getByRole('button', { name: 'Lưu bản nháp' }).click();
  const saved: SavedQuote = await (await updated).json();
  expect(saved.items[0].id).toBe(draft.items[0].id);
  expect(saved.items[0].quantity).toBe('2.345');

  await page.getByRole('button', { name: 'Gửi duyệt', exact: true }).click();
  const submit = watch(page, 'POST', quotes + '/' + draft.id + '/submit');
  await page
    .locator('.cdk-overlay-pane:not(.workspace-dialog)')
    .getByRole('dialog')
    .getByRole('button', { name: 'Gửi duyệt', exact: true })
    .click();
  expect((await submit).status()).toBe(200);
  await expect(detail.getByText('Đã gửi duyệt', { exact: true })).toBeVisible();
  await expect(detail.getByRole('link', { name: 'Sửa bản nháp', exact: true })).toHaveCount(0);
  await page.getByRole('button', { name: 'Chấp nhận', exact: true }).click();
  const accept = watch(page, 'POST', quotes + '/' + draft.id + '/accept');
  await page
    .locator('.cdk-overlay-pane:not(.workspace-dialog)')
    .getByRole('dialog')
    .getByRole('button', { name: 'Chấp nhận', exact: true })
    .click();
  expect((await accept).status()).toBe(200);
  await expect(detail.getByText('Đã chấp nhận', { exact: true })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Chấp nhận', exact: true })).toHaveCount(0);

  await page.goto(quoteUi);
  await expect(page.getByText('Trang 1 · 26 báo giá')).toBeVisible();
  await page.getByRole('button', { name: 'Trang sau', exact: true }).click();
  await expect(page.getByText('Trang 2 · 26 báo giá')).toBeVisible();
  await page.getByRole('table').getByRole('link').first().click();
  await expect(page.getByRole('dialog', { name: 'Chi tiết báo giá' })).toBeVisible();
  await page.getByRole('button', { name: 'Đóng hộp thoại' }).click();
  await expect(page.getByRole('dialog', { name: 'Chi tiết báo giá' })).toHaveCount(0);
  await expect(page.getByText('Trang 2 · 26 báo giá')).toBeVisible();
  await page.getByRole('combobox', { name: /Trạng thái/ }).selectOption('Accepted');
  await page.getByRole('searchbox', { name: 'Số báo giá hoặc nhà cung cấp' }).fill(draft.number);
  await expect(page.getByRole('link', { name: draft.number })).toBeVisible();
  await expect(page.getByText('Trang 1 · 1 báo giá')).toBeVisible();

  const nextDraftResponse = await page.request.post(quotes, {
    data: {
      supplierId: draft.supplierId,
      currency: 'VND',
      validUntil: draft.validUntil,
      notes: null,
      items: [{ productId: draft.items[0].productId, quantity: '1', unitPrice: '100.0001' }],
    },
    headers: {
      'X-XSRF-TOKEN': decodeURIComponent(csrf ?? ''),
      'Idempotency-Key': crypto.randomUUID(),
    },
  });
  expect(nextDraftResponse.status()).toBe(201);
  const nextDraft: SavedQuote = await nextDraftResponse.json();
  await page.goto(quoteUi + '/' + nextDraft.id);
  await page.getByRole('button', { name: 'Gửi duyệt', exact: true }).click();
  await page
    .locator('.cdk-overlay-pane:not(.workspace-dialog)')
    .getByRole('dialog')
    .getByRole('button', { name: 'Gửi duyệt', exact: true })
    .click();
  await page.getByRole('button', { name: 'Từ chối', exact: true }).click();
  const rejection = page.locator('.cdk-overlay-pane:not(.workspace-dialog)').getByRole('dialog');
  await expect(rejection.getByRole('button', { name: 'Từ chối', exact: true })).toBeDisabled();
  await rejection.getByLabel('Lý do').fill('Supplier did not meet the purchasing criteria');
  await rejection.getByRole('button', { name: 'Từ chối', exact: true }).click();
  await expect(detail.getByText('Đã từ chối', { exact: true })).toBeVisible();

  await page.goto(quoteUi);
  await page.getByRole('searchbox', { name: 'Số báo giá hoặc nhà cung cấp' }).fill('QTN-FIXTURE-1');
  await page.getByRole('link', { name: 'QTN-FIXTURE-1', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Gửi duyệt', exact: true })).toBeDisabled();
  await page.getByRole('button', { name: 'Hủy báo giá', exact: true }).click();
  const cancellation = page.locator('.cdk-overlay-pane:not(.workspace-dialog)').getByRole('dialog');
  await expect(
    cancellation.getByRole('button', { name: 'Hủy báo giá', exact: true }),
  ).toBeDisabled();
  await cancellation.getByLabel('Lý do').fill('Unused draft');
  await cancellation.getByRole('button', { name: 'Hủy báo giá', exact: true }).click();
  await expect(detail.getByText('Đã hủy', { exact: true })).toBeVisible();
  await page.getByRole('button', { name: 'Đóng hộp thoại' }).click();

  await page
    .getByRole('navigation', { name: 'Phân hệ' })
    .getByRole('link', { name: 'Lịch sử giá', exact: true })
    .click();
  await expect(page.getByText('Không có kỳ giá phù hợp.')).toBeVisible();
  await pick(page, 'Nhà cung cấp', /S54-SUP/);
  await pick(page, 'Vật phẩm', /S54-PROD/);
  await page.getByRole('button', { name: 'Tạo kỳ giá', exact: true }).click();
  const dialog = page.locator('.cdk-overlay-pane:not(.workspace-dialog)').getByRole('dialog');
  await dialog.getByRole('button', { name: 'Lưu kỳ giá', exact: true }).click();
  await expect(dialog.getByRole('alert')).toContainText('lý do');
  await dialog.getByLabel('Đơn giá').fill('88,1234');
  await dialog.getByLabel('Lý do').fill('Initial effective price');
  const priceKeys: string[] = [];
  let rejectRefresh = false;
  await page.route('**/api/v1/supplier-prices**', async (route) => {
    const request = route.request();
    if (request.method() === 'POST') {
      priceKeys.push(request.headers()['idempotency-key']);
      const response = await route.fetch();
      if (priceKeys.length === 1) {
        expect(response.status()).toBe(201);
        await route.abort();
      } else {
        if (priceKeys.length === 2) rejectRefresh = true;
        await route.fulfill({ response });
      }
    } else if (rejectRefresh) {
      rejectRefresh = false;
      await route.abort();
    } else await route.continue();
  });
  await dialog.getByRole('button', { name: 'Lưu kỳ giá', exact: true }).dblclick();
  await expect(dialog.getByRole('alert')).toContainText('Chưa xác nhận');
  await dialog.getByRole('button', { name: 'Thử lại thao tác', exact: true }).click();
  await expect(page.getByRole('button', { name: 'Tải lại lịch sử giá' })).toBeVisible();
  await page.getByRole('button', { name: 'Tải lại lịch sử giá' }).click();
  await expect(page.getByRole('cell', { name: '88,1234', exact: true })).toBeVisible();
  expect(priceKeys).toHaveLength(2);
  expect(priceKeys[0]).toBe(priceKeys[1]);

  await page.getByRole('button', { name: 'Tạo kỳ giá', exact: true }).click();
  await dialog.getByLabel('Ngày hiệu lực').fill(vnDate(2));
  await dialog.getByRole('button', { name: 'Chọn báo giá đã chấp nhận' }).click();
  await dialog.getByRole('button', { name: new RegExp(draft.number) }).click();
  await expect(dialog.getByLabel('Đơn giá')).toHaveValue('100.0001');
  await dialog.getByLabel('Lý do').fill('Reference accepted quotation');
  const futurePrice = watch(page, 'POST', prices);
  await dialog.getByRole('button', { name: 'Lưu kỳ giá', exact: true }).click();
  expect((await futurePrice).status()).toBe(201);
  await expect(page.getByRole('row').filter({ hasText: '100,0001' })).toContainText(
    'Chưa đến hiệu lực',
  );
  await expect(page.getByRole('row').filter({ hasText: '88,1234' })).toContainText('Đang hiệu lực');
  await page.getByLabel('Ngày áp dụng').fill(vnDate(2));
  await expect(page.getByRole('cell', { name: '100,0001', exact: true })).toBeVisible();
  await expect(page.getByRole('cell', { name: '88,1234', exact: true })).toHaveCount(0);
  await page.getByLabel('Ngày áp dụng').fill(vnDate(-1));
  await expect(page.getByText('Không có kỳ giá phù hợp.')).toBeVisible();
  await page.getByRole('button', { name: 'Xem toàn bộ lịch sử' }).click();
  await expect(page.getByRole('cell', { name: '88,1234', exact: true })).toBeVisible();
  await page.getByRole('button', { name: 'Tạo kỳ giá', exact: true }).click();
  await dialog.getByLabel('Đơn giá').fill('111.00');
  await dialog.getByLabel('Lý do').fill('Conflicting start date');
  const conflict = watch(page, 'POST', prices);
  await dialog.getByRole('button', { name: 'Lưu kỳ giá', exact: true }).click();
  expect((await conflict).status()).toBe(409);
  await expect(dialog.getByRole('alert')).toContainText('sau mốc bắt đầu cuối cùng');
  await dialog.getByRole('button', { name: 'Đóng', exact: true }).click();

  const reader = await browser.newPage({ baseURL: fixture('LIVE_URL'), ignoreHTTPSErrors: true });
  await login(reader, 'READER');
  await reader.goto(priceUi);
  await expect(reader.getByRole('cell', { name: '88,1234', exact: true })).toBeVisible();
  await expect(reader.getByRole('button', { name: 'Tạo kỳ giá' })).toHaveCount(0);
  const authorized = await reader.request.get(prices);
  expect(authorized.status()).toBe(200);
  expect(await authorized.text()).not.toContain('quotationItemId');
  await reader.goto(quoteUi);
  await expect(reader).toHaveURL(/\/account$/);
  await reader.close();

  const admin = await browser.newPage({ baseURL: fixture('LIVE_URL'), ignoreHTTPSErrors: true });
  await login(admin, 'ADMIN');
  await admin.goto(priceUi);
  await expect(admin).toHaveURL(/\/account$/);
  expect((await admin.request.get(prices)).status()).toBe(403);
  await admin.close();

  const catalog = fixture('CATALOG'),
    server = fixture('SERVER');
  expect(catalog).toMatch(/^QLVPP_S54_[a-f0-9]{10}_Browser$/);
  expect(server).toMatch(/^\(localdb\)\\QLVPP_S54_[a-f0-9]{8}$/);
  execFileSync('sqlcmd', [
    '-S',
    server,
    '-d',
    catalog,
    '-E',
    '-b',
    '-Q',
    "DELETE rp FROM [identity].RolePermissions rp JOIN [identity].Roles r ON r.Id=rp.RoleId JOIN [identity].Permissions p ON p.Id=rp.PermissionId WHERE r.NormalizedName=N'PURCHASINGSTAFF' AND p.[Key]=N'prices.view';",
  ]);
  await page.getByLabel('Ngày áp dụng').fill(vnDate());
  await expect(page.getByRole('cell', { name: '88,1234', exact: true })).toHaveCount(0);
  await expect(
    page.getByText('Bạn không có quyền xem lịch sử và đơn giá hiện hành.'),
  ).toBeVisible();
  expect((await page.request.get(prices)).status()).toBe(403);
  await page.getByRole('button', { name: 'Tạo kỳ giá', exact: true }).click();
  await expect(dialog.getByRole('button', { name: 'Chọn báo giá đã chấp nhận' })).toHaveCount(0);
  await dialog.getByRole('button', { name: 'Đóng', exact: true }).click();
  const redacted = await page.request.get(quotes + '/' + draft.id);
  expect(redacted.status()).toBe(200);
  expect(await redacted.text()).not.toContain('unitPrice');
});
