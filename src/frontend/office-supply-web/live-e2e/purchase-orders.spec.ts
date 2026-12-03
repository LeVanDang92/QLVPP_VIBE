import { expect, Page, test } from '@playwright/test';
import { execFileSync } from 'node:child_process';
import { readFile } from 'node:fs/promises';
import type {
  OrderInput,
  PurchaseOrder,
} from '../src/app/features/purchasing/orders/purchase-order-api';
import type { DemandLine } from '../src/app/features/purchasing/consolidation/consolidation-api';

const orders = '/api/v1/purchase-orders';
const ui = '/purchasing/purchase-orders';
const consolidation = '/purchasing/consolidation';
const shortages = '/api/v1/consolidations/shortages';
const reservations = '/api/v1/consolidations/reservations';

function fixture(key: string) {
  const value = process.env['QLVPP_S59_' + key];
  if (!value) throw new Error('Missing local test fixture configuration.');
  return value;
}

async function signIn(page: Page, account: 'BUYER' | 'BUYER2' | 'WAREHOUSE' | 'READER' | 'ADMIN') {
  const first = fixture(account + '_FIRST');
  const next = fixture(account + '_NEXT');
  const submit = page.getByRole('button', { name: 'Đăng nhập', exact: true });
  const enter = async (password: string) => {
    await page.getByLabel('Tên đăng nhập', { exact: true }).fill(fixture(account));
    await page.getByLabel('Mật khẩu', { exact: true }).fill(password);
    await submit.click();
  };
  await page.goto('/login');
  await enter(first);
  await expect(page).toHaveURL(/\/change-password$/);
  await page.getByLabel('Mật khẩu hiện tại', { exact: true }).fill(first);
  await page.getByLabel('Mật khẩu mới', { exact: true }).fill(next);
  await page.getByLabel('Nhập lại mật khẩu mới', { exact: true }).fill(next);
  await page.getByRole('button', { name: 'Đổi mật khẩu', exact: true }).click();
  await expect(submit).toBeVisible();
  await enter(next);
  await expect(page).toHaveURL(/\/account$/);
}

const watch = (page: Page, method: string, path: string) =>
  page.waitForResponse(
    (response) =>
      response.request().method() === method && new URL(response.url()).pathname === path,
  );

async function read<T>(page: Page, path: string) {
  const response = await page.request.get(path);
  expect(response.status()).toBe(200);
  return (await response.json()) as T;
}

async function post(page: Page, path: string, data?: object, version?: string) {
  const csrf = await page.request.get('/api/v1/auth/csrf');
  expect(csrf.status()).toBe(204);
  const xsrf = (await page.context().cookies()).find(({ name }) => name === 'XSRF-TOKEN');
  expect(xsrf).toBeDefined();
  return page.request.post(path, {
    data,
    headers: {
      'X-XSRF-TOKEN': xsrf?.value ?? '',
      'Idempotency-Key': crypto.randomUUID(),
      ...(version ? { 'If-Match': `"${version}"` } : {}),
    },
  });
}

function demandRow(page: Page, request: string, product: string) {
  return page.getByRole('row').filter({ hasText: request }).filter({ hasText: product });
}

async function selectSupplier(page: Page, group: number, option: string) {
  const panel = page
    .locator('.group-panel')
    .filter({ has: page.getByRole('heading', { name: 'Nhóm ' + group, exact: true }) });
  await panel.getByRole('button', { name: 'Chọn Nhà cung cấp', exact: true }).click();
  await panel.getByRole('button', { name: new RegExp(option) }).click();
}

async function selectQuote(page: Page, group: number, number: string) {
  const panel = page
    .locator('.group-panel')
    .filter({ has: page.getByRole('heading', { name: 'Nhóm ' + group, exact: true }) });
  const picker = panel.locator('app-purchase-order-source');
  const toggle = picker.getByRole('button', { name: 'Chọn nguồn giá' });
  if ((await toggle.getAttribute('aria-expanded')) !== 'true') await toggle.click();
  await picker.getByRole('button', { name: new RegExp('^' + number) }).click();
  await picker.getByRole('button', { name: new RegExp('^Dùng ' + number) }).click();
}

function localDatabase() {
  const server = fixture('SERVER');
  const catalog = fixture('CATALOG');
  if (
    !/^\(localdb\)\\QLVPP_S59_[a-f0-9]{8}$/.test(server) ||
    !/^QLVPP_S59_[a-f0-9]{10}_Browser$/.test(catalog)
  )
    throw new Error('Unexpected test database.');
  return ['-S', server, '-d', catalog, '-E', '-b'];
}

function vnDate(days: number) {
  const date = new Date(Date.now() + days * 86_400_000);
  return new Intl.DateTimeFormat('sv-SE', {
    timeZone: 'Asia/Ho_Chi_Minh',
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  }).format(date);
}

test('purchases across departments, handles stale and retry paths, and preserves coverage and scope', async ({
  page,
  browser,
}) => {
  const secondary = await browser.newContext({
    ignoreHTTPSErrors: true,
    baseURL: fixture('LIVE_URL'),
  });
  const other = await secondary.newPage();
  const scoped = await browser.newContext({
    ignoreHTTPSErrors: true,
    baseURL: fixture('LIVE_URL'),
  });
  const warehouse = await scoped.newPage();
  const adminContext = await browser.newContext({
    ignoreHTTPSErrors: true,
    baseURL: fixture('LIVE_URL'),
  });
  const admin = await adminContext.newPage();
  let original: PurchaseOrder;
  let edited: PurchaseOrder;
  let demandA: DemandLine;
  let requestNumber: string;
  let quotationNumber: string;
  try {
    await signIn(page, 'BUYER');
    await signIn(admin, 'ADMIN');
    await test.step('create, submit and approve a real requisition', async () => {
      await page.getByRole('link', { name: 'Yêu cầu vật phẩm' }).click();
      await page.getByRole('link', { name: 'Tạo yêu cầu' }).click();
      await page.getByRole('button', { name: 'Chọn kỳ đặt hàng' }).click();
      await page.getByRole('textbox', { name: 'Tìm kỳ đang mở' }).fill('2099-01');
      await page.getByRole('button', { name: /2099-01/ }).click();
      await page.getByRole('button', { name: 'Thêm vật phẩm' }).click();
      await page.getByRole('textbox', { name: 'Tìm vật phẩm' }).fill('S59-PROD-A');
      await page.getByRole('button', { name: /S59-PROD-A/ }).click();
      await page.getByRole('textbox', { name: 'Số lượng' }).fill('9');
      const creating = watch(page, 'POST', '/api/v1/requisitions');
      await page.getByRole('button', { name: 'Lưu bản nháp' }).click();
      const created = await creating;
      expect(created.status()).toBe(201);
      const draft = (await created.json()) as { id: string; number: string; status: string };
      expect(draft.status).toBe('Draft');
      requestNumber = draft.number;
      await page.getByRole('button', { name: 'Gửi duyệt', exact: true }).click();
      const submitting = watch(page, 'POST', '/api/v1/requisitions/' + draft.id + '/submit');
      await page
        .locator('.cdk-overlay-pane:not(.workspace-dialog)')
        .getByRole('dialog')
        .getByRole('button', { name: 'Xác nhận gửi duyệt' })
        .click();
      const submitted = await submitting;
      expect(submitted.status()).toBe(200);
      expect(await submitted.json()).toMatchObject({ status: 'PendingApproval' });

      await admin.getByRole('link', { name: 'Yêu cầu vật phẩm' }).click();
      await admin.getByRole('link', { name: 'Chờ tôi phê duyệt' }).click();
      await admin.getByRole('link', { name: requestNumber }).click();
      await admin.getByRole('button', { name: 'Phê duyệt', exact: true }).click();
      const approving = watch(admin, 'POST', '/api/v1/requisitions/' + draft.id + '/approve');
      await admin
        .locator('.cdk-overlay-pane:not(.workspace-dialog)')
        .getByRole('dialog')
        .getByRole('button', { name: 'Xác nhận quyết định' })
        .click();
      const approved = await approving;
      expect(approved.status()).toBe(200);
      expect(await approved.json()).toMatchObject({ status: 'Approved' });
    });
    await page.goto(consolidation);
    await test.step('reserve, verify shortage and release through the real API', async () => {
      const data = await read<{ items: DemandLine[] }>(page, shortages);
      demandA = data.items.find((row) => row.requisitionNumber === requestNumber)!;
      expect(demandA.shortage).toBe('9.000');
      await demandRow(page, requestNumber, 'S59-PROD-A')
        .getByRole('button', { name: 'Xem giữ hàng' })
        .click();
      await page.getByRole('button', { name: 'Giữ hàng', exact: true }).click();
      let dialog = page.locator('.cdk-overlay-pane:not(.workspace-dialog)').getByRole('dialog');
      await dialog.getByRole('textbox').fill('0,125');
      const reserve = watch(page, 'POST', reservations);
      await dialog
        .getByRole('button', { name: /Giữ hàng|Xác nhận/ })
        .last()
        .click();
      const result = await reserve;
      expect(result.status()).toBe(201);
      const held = (await result.json()) as { id: string; version: string };
      const whileHeld = await read<{ items: DemandLine[] }>(page, shortages);
      expect(
        whileHeld.items.find((row) => row.requisitionItemId === demandA.requisitionItemId),
      ).toMatchObject({ shortage: '8.875' });
      await page.getByRole('button', { name: 'Nhả giữ', exact: true }).click();
      dialog = page.locator('.cdk-overlay-pane:not(.workspace-dialog)').getByRole('dialog');
      await dialog.getByRole('textbox').fill('Kiểm tra nhả trước khi mua');
      const release = watch(page, 'POST', `${reservations}/${held.id}/release`);
      await dialog
        .getByRole('button', { name: /Nhả|Xác nhận/ })
        .last()
        .click();
      expect((await release).status()).toBe(200);
      await expect(
        page.locator('.cdk-overlay-pane:not(.workspace-dialog)').getByRole('dialog'),
      ).toHaveCount(0);
    });

    await test.step('create, submit and accept a quotation, then verify the effective supplier price', async () => {
      const quotations = '/api/v1/quotations';
      await page.goto('/purchasing/quotations');
      await page.getByRole('link', { name: 'Tạo báo giá' }).click();
      const editor = page.getByRole('dialog', { name: 'Thêm báo giá' });
      await editor.getByRole('button', { name: 'Chọn Nhà cung cấp', exact: true }).click();
      await editor.getByRole('button', { name: /S59-SUP-A/ }).click();
      await page.getByLabel('Hiệu lực đến hết ngày').fill(vnDate(20));
      await editor.getByRole('button', { name: 'Thêm dòng vật phẩm' }).click();
      await editor.getByRole('button', { name: 'Chọn Vật phẩm', exact: true }).click();
      await page.getByRole('button', { name: /S59-PROD-A/ }).click();
      await page.getByLabel('Số lượng').fill('1');
      await page.getByLabel('Đơn giá').fill('100,0001');
      const creating = watch(page, 'POST', quotations);
      await page.getByRole('button', { name: 'Lưu bản nháp' }).click();
      const created = await creating;
      expect(created.status()).toBe(201);
      const draft = (await created.json()) as {
        id: string;
        number: string;
        supplierId: string;
        items: { productId: string }[];
      };
      quotationNumber = draft.number;
      const priceQuery = new URLSearchParams({
        supplierId: draft.supplierId,
        productId: draft.items[0].productId,
        currency: 'VND',
        asOf: vnDate(0),
      });
      const priceUrl = '/api/v1/supplier-prices?' + priceQuery;
      const baseline = await read<{ items: { unitPrice: string }[] }>(page, priceUrl);
      expect(baseline.items).toHaveLength(1);
      expect(baseline.items[0].unitPrice).toBe('100.0001');
      for (const [action, label, status] of [
        ['submit', 'Gửi duyệt', 'Submitted'],
        ['accept', 'Chấp nhận', 'Accepted'],
      ]) {
        await page.getByRole('button', { name: label, exact: true }).click();
        const transitioning = watch(page, 'POST', quotations + '/' + draft.id + '/' + action);
        await page
          .locator('.cdk-overlay-pane:not(.workspace-dialog)')
          .getByRole('dialog')
          .getByRole('button', { name: label, exact: true })
          .click();
        const transitioned = await transitioning;
        expect(transitioned.status()).toBe(200);
        expect(await transitioned.json()).toMatchObject({ status });
      }
      expect(await read(page, priceUrl)).toEqual(baseline);
      await page.goto(consolidation);
    });

    await test.step('select two departments and replay a lost create response without a duplicate', async () => {
      await demandRow(page, requestNumber, 'S59-PROD-A').getByRole('checkbox').check();
      await demandRow(page, 'S59-REQ-B', 'S59-PROD-A').getByRole('checkbox').check();
      await page.getByRole('link', { name: 'Lập đơn mua' }).click();
      const draftDialog = page.getByRole('dialog', { name: 'Thêm đơn mua hàng' });
      await expect(draftDialog.getByRole('heading', { name: 'Lập đơn mua' })).toBeVisible();
      await expect(draftDialog.getByText('S59 Department A')).toBeVisible();
      await expect(draftDialog.getByText('S59 Department B')).toBeVisible();
      await page.getByLabel('Lượng phân bổ').nth(0).fill('1,234');
      await page.getByLabel('Lượng phân bổ').nth(1).fill('1,001');
      await page.getByLabel('Ngày dự kiến').fill('2042-03-06');
      await selectSupplier(page, 1, 'S59-SUP-A');
      await selectQuote(page, 1, quotationNumber);
      const keys: string[] = [];
      let firstId: string | undefined;
      await page.route('**/api/v1/purchase-orders', async (route) => {
        if (route.request().method() !== 'POST') return route.continue();
        keys.push(route.request().headers()['idempotency-key']);
        if (keys.length !== 1) return route.continue();
        const result = await route.fetch();
        expect(result.status()).toBe(201);
        firstId = ((await result.json()) as PurchaseOrder).id;
        await route.abort();
      });
      await page.getByRole('button', { name: 'Lưu nháp', exact: true }).dblclick();
      await expect(
        page.getByRole('alert').filter({ hasText: 'Chưa xác nhận được kết quả' }),
      ).toBeVisible();
      const retry = watch(page, 'POST', orders);
      await page.getByRole('button', { name: 'Lưu nháp', exact: true }).click();
      const replay = await retry;
      expect(replay.status()).toBe(201);
      original = (await replay.json()) as PurchaseOrder;
      expect(keys).toEqual([keys[0], keys[0]]);
      expect(original.id).toBe(firstId);
      expect(original.expectedDate).toBe('2042-03-06');
      expect(original.items).toHaveLength(1);
      expect(original.items[0].quantity).toBe('2.235');
      expect(original.items[0].allocations).toHaveLength(2);
      expect((await read<{ totalCount: number }>(page, orders)).totalCount).toBe(1);
      expect(
        (await read<{ items: DemandLine[] }>(page, shortages)).items.find(
          (row) => row.requisitionItemId === demandA.requisitionItemId,
        )?.openPurchase,
      ).toBe('0.000');
      await page.unroute('**/api/v1/purchase-orders');
      await page.getByRole('link', { name: 'Mở đơn đã lưu' }).click();
      await expect(page.getByRole('heading', { name: original.number })).toBeVisible();
    });

    await test.step('keep allocation identity and reject a stale edit from a second browser', async () => {
      await signIn(other, 'BUYER2');
      await other.goto(`${ui}/${original.id}/edit`);
      await expect(other.getByLabel('Ghi chú')).toBeVisible();
      await other.getByLabel('Ghi chú').fill('Phiên thứ hai');
      await page.getByRole('link', { name: 'Sửa nháp' }).click();
      await page.getByLabel('Ghi chú').fill('Phiên đã lưu');
      const update = watch(page, 'PUT', `${orders}/${original.id}`);
      await page.getByRole('button', { name: 'Lưu nháp', exact: true }).click();
      const accepted = await update;
      expect(accepted.status()).toBe(200);
      edited = (await accepted.json()) as PurchaseOrder;
      expect(edited.items[0].id).toBe(original.items[0].id);
      expect(edited.items[0].allocations?.map((row) => row.id)).toEqual(
        original.items[0].allocations?.map((row) => row.id),
      );
      const stale = watch(other, 'PUT', `${orders}/${original.id}`);
      await other.getByRole('button', { name: 'Lưu nháp', exact: true }).click();
      expect((await stale).status()).toBe(412);
      await expect(other.getByRole('heading', { name: 'So sánh với bản đang lưu' })).toBeVisible();
      await expect(other.getByLabel('Ghi chú')).toHaveValue('Phiên thứ hai');
      await expect(other.getByText('Phiên đã lưu')).toBeVisible();
      await expect(page).toHaveURL(`${consolidation}/purchase-orders/${original.id}`);
    });

    await test.step('confirm, retry the failed read only, then verify warehouse price scope and cancel', async () => {
      let confirmSent = false;
      await page.route(`**${orders}/${original.id}`, async (route) => {
        if (confirmSent && route.request().method() === 'GET') {
          confirmSent = false;
          await route.abort();
        } else await route.continue();
      });
      const button = page.getByRole('button', { name: 'Xác nhận đơn mua', exact: true });
      await button.click();
      const confirm = watch(page, 'POST', `${orders}/${original.id}/confirm`);
      confirmSent = true;
      await page
        .locator('.cdk-overlay-pane:not(.workspace-dialog)')
        .getByRole('dialog')
        .getByRole('button', { name: 'Xác nhận đơn mua', exact: true })
        .click();
      expect((await confirm).status()).toBe(200);
      await expect(page.getByText('Đã xác nhận đơn mua.', { exact: true })).toBeVisible();
      await page.getByRole('button', { name: 'Tải lại chi tiết', exact: true }).click();
      await expect(page.getByText('Đã xác nhận', { exact: true })).toBeVisible();
      const after = await read<{ items: DemandLine[] }>(page, shortages);
      expect(
        after.items.find((row) => row.requisitionItemId === demandA.requisitionItemId),
      ).toMatchObject({ openPurchase: '1.234', shortage: '7.766' });
      const reconciliation = execFileSync(
        'sqlcmd',
        [...localDatabase(), '-W', '-h', '-1', '-i', 'live-e2e/reconcile-purchasing.sql'],
        { encoding: 'utf8' },
      );
      expect(reconciliation.split(/\r?\n/)[0].trim()).toBe('0');
      const exportPath = `${orders}/${original.id}/vendor-list`;
      const exportButton = page.getByRole('button', { name: 'Tải danh sách NCC (CSV)' });
      const downloadEvent = page.waitForEvent('download');
      await exportButton.click();
      const download = await downloadEvent;
      expect(download.suggestedFilename()).toBe(original.number + '.csv');
      const csv = await readFile(await download.path());
      expect([...csv.subarray(0, 3)]).toEqual([239, 187, 191]);
      expect(csv.toString('utf8')).toContain('"S59-SUP-A","S59 Supplier A"');
      expect(csv.toString('utf8')).toContain(
        '"S59-PROD-A","S59 Paper","PCS",2.235,100.0001,VND,224.0000,224.0000',
      );
      expect(csv.toString('utf8')).not.toContain(requestNumber);
      expect(csv.toString('utf8')).not.toMatch(/S59-REQ-|Allocation|S59 Supplier B/);
      const staleExport = await secondary.newPage();
      await staleExport.goto(`${ui}/${original.id}`);
      const staleButton = staleExport.getByRole('button', { name: 'Tải danh sách NCC (CSV)' });
      await expect(staleButton).toBeVisible();
      await signIn(warehouse, 'WAREHOUSE');
      await warehouse.goto(`${ui}/${original.id}`);
      await expect(warehouse.getByRole('heading', { name: original.number })).toBeVisible();
      const warehouseOrder = await read<PurchaseOrder>(warehouse, `${orders}/${original.id}`);
      expect(warehouseOrder.totalAmount).toBeUndefined();
      expect(warehouseOrder.items[0].unitPrice).toBeUndefined();
      expect(warehouseOrder.items[0].allocations).toBeUndefined();
      await expect(warehouse.getByRole('button', { name: 'Hủy đơn mua' })).toHaveCount(0);
      await expect(warehouse.getByText(/100,0001/)).toHaveCount(0);
      await expect(warehouse.getByRole('button', { name: 'Tải danh sách NCC (CSV)' })).toHaveCount(
        0,
      );
      expect((await warehouse.request.get(exportPath)).status()).toBe(403);
      const readOnlyContext = await browser.newContext({
        ignoreHTTPSErrors: true,
        baseURL: fixture('LIVE_URL'),
      });
      try {
        const reader = await readOnlyContext.newPage();
        await signIn(reader, 'READER');
        await reader.goto(ui);
        await expect(reader.getByRole('heading', { name: 'Đơn mua hàng' })).toBeVisible();
        await reader.getByLabel('Tìm số đơn hoặc nhà cung cấp').fill(original.number);
        await reader.getByRole('link', { name: original.number }).click();
        await expect(reader.getByText(/Đơn giá đã lưu 100,0001/)).toBeVisible();
        await expect(reader.getByRole('button', { name: 'Hủy đơn mua' })).toHaveCount(0);
        await expect(reader.getByRole('button', { name: 'Tải danh sách NCC (CSV)' })).toHaveCount(
          0,
        );
      } finally {
        await readOnlyContext.close();
      }
      await admin.goto(ui);
      await expect(admin).toHaveURL(/\/account$/);
      expect((await admin.request.get(orders)).status()).toBe(403);
      await page.getByRole('button', { name: 'Hủy đơn mua', exact: true }).click();
      await page
        .locator('.cdk-overlay-pane:not(.workspace-dialog)')
        .getByRole('dialog')
        .getByLabel('Lý do hủy')
        .fill('Hủy sau đối chiếu');
      const cancel = watch(page, 'POST', `${orders}/${original.id}/cancel`);
      await page
        .locator('.cdk-overlay-pane:not(.workspace-dialog)')
        .getByRole('dialog')
        .getByRole('button', { name: 'Hủy đơn mua', exact: true })
        .click();
      const reversed = await cancel;
      expect(reversed.status()).toBe(200);
      const history = (await reversed.json()) as PurchaseOrder;
      expect(history.status).toBe('Cancelled');
      await expect(exportButton).toHaveCount(0);
      let rejectedDownloads = 0;
      staleExport.on('download', () => rejectedDownloads++);
      const refused = watch(staleExport, 'GET', exportPath);
      await staleButton.click();
      expect((await refused).status()).toBe(409);
      await expect(staleExport.getByRole('alert')).toContainText(
        'Trạng thái hiện tại không cho phép xuất',
      );
      expect(rejectedDownloads).toBe(0);
      await staleExport.close();
      expect(history.orderedAt).not.toBeNull();
      expect(history.items[0].unitPrice).toBe(edited.items[0].unitPrice);
      expect(
        history.items[0].allocations?.every((row) => row.quantity === row.cancelledQuantity),
      ).toBe(true);
      expect(
        (await read<{ items: DemandLine[] }>(page, shortages)).items.find(
          (row) => row.requisitionItemId === demandA.requisitionItemId,
        )?.openPurchase,
      ).toBe('0.000');
      const reopened = await read<{ items: DemandLine[] }>(page, shortages);
      expect(
        reopened.items.find((row) => row.requisitionItemId === demandA.requisitionItemId),
      ).toMatchObject({ shortage: '9.000' });
    });

    await test.step('keep the successful group and correct only the failed first-purchase source', async () => {
      await page.goto(consolidation);
      await demandRow(page, requestNumber, 'S59-PROD-A').getByRole('checkbox').check();
      await demandRow(page, 'S59-REQ-B', 'S59-PROD-B').getByRole('checkbox').check();
      await page.getByRole('link', { name: 'Lập đơn mua' }).click();
      await page.getByRole('button', { name: 'Thêm nhóm nhà cung cấp' }).click();
      await selectSupplier(page, 1, 'S59-SUP-A');
      await selectSupplier(page, 2, 'S59-SUP-B');
      await page
        .getByRole('combobox', { name: 'Nhóm mua của dòng' })
        .nth(1)
        .selectOption({ label: 'S59 Supplier B' });
      await selectQuote(page, 1, quotationNumber);
      const source = page.locator('.group-panel').nth(1).locator('app-purchase-order-source');
      await source.getByRole('button', { name: 'Chọn nguồn giá' }).click();
      await source.getByRole('button', { name: /Dùng giá hiệu lực/ }).click();
      await page.getByRole('button', { name: 'Lưu nháp', exact: true }).click();
      await expect(page.getByText(/Lần mua đầu cần dòng báo giá/)).toBeVisible();
      await expect(page.getByRole('link', { name: 'Mở đơn đã lưu' })).toHaveCount(1);
      await selectQuote(page, 2, 'QTN-S59-B');
      await page.getByRole('button', { name: 'Lưu nháp', exact: true }).click();
      await expect(page.getByRole('link', { name: 'Mở đơn đã lưu' })).toHaveCount(2);
      expect((await read<{ totalCount: number }>(page, orders)).totalCount).toBe(3);
    });

    await test.step('reject excessive allocation, incompatible quotation, stale effective price and competing hold', async () => {
      const history = await read<PurchaseOrder>(page, `${orders}/${original.id}`);
      const item = history.items[0];
      const body: OrderInput = {
        supplierId: history.supplierId,
        warehouseId: history.warehouseId,
        currency: 'VND',
        expectedDate: null,
        notes: null,
        items: [
          {
            productId: item.productId,
            quantity: '9.001',
            priceId: null,
            quotationItemId: item.quotationItemId ?? null,
            allocations: [{ requisitionItemId: demandA.requisitionItemId, quantity: '9.001' }],
          },
        ],
      };
      expect((await post(page, orders, body)).status()).toBe(409);
      const invalid = {
        ...body,
        items: [
          {
            ...body.items[0],
            quantity: '1.000',
            quotationItemId: crypto.randomUUID(),
            allocations: [{ requisitionItemId: demandA.requisitionItemId, quantity: '1.000' }],
          },
        ],
      };
      expect((await post(page, orders, invalid)).status()).toBe(409);
      const first = {
        ...body,
        items: [
          {
            ...body.items[0],
            quantity: '9.000',
            allocations: [{ requisitionItemId: demandA.requisitionItemId, quantity: '9.000' }],
          },
        ],
      };
      const staged = await post(page, orders, first);
      expect(staged.status()).toBe(201);
      const waiting = (await staged.json()) as PurchaseOrder;
      const hold = await post(other, reservations, {
        requisitionItemId: demandA.requisitionItemId,
        warehouseId: history.warehouseId,
        quantity: '0.001',
      });
      expect(hold.status()).toBe(201);
      const reservation = (await hold.json()) as { id: string; version: string };
      const blocked = await post(
        page,
        `${orders}/${waiting.id}/confirm`,
        undefined,
        waiting.version,
      );
      expect(blocked.status()).toBe(409);
      expect(await blocked.json()).toMatchObject({ code: 'ALLOCATION_EXCEEDED' });
      expect(
        (
          await post(
            other,
            `${reservations}/${reservation.id}/release`,
            { reason: 'Dọn giữ hàng kiểm thử' },
            reservation.version,
          )
        ).status(),
      ).toBe(200);
      const priced = await post(page, orders, {
        ...first,
        items: [{ ...first.items[0], quotationItemId: null }],
      });
      expect(priced.status()).toBe(201);
      const pricedDraft = (await priced.json()) as PurchaseOrder;
      const date = new Intl.DateTimeFormat('sv-SE', {
        timeZone: 'Asia/Ho_Chi_Minh',
        year: 'numeric',
        month: '2-digit',
        day: '2-digit',
      }).format(new Date());
      const change = await post(other, '/api/v1/supplier-prices', {
        supplierId: history.supplierId,
        productId: item.productId,
        currency: 'VND',
        unitPrice: '150.5678',
        effectiveFrom: date,
        reason: 'Đổi kỳ giá trước xác nhận',
      });
      expect(change.status()).toBe(201);
      const outdated = await post(
        page,
        `${orders}/${pricedDraft.id}/confirm`,
        undefined,
        pricedDraft.version,
      );
      expect(outdated.status()).toBe(409);
      expect(await outdated.json()).toMatchObject({ code: 'PO_PRICE_PREVIEW_CHANGED' });
    });

    await test.step('clear a warehouse order after the assigned scope is revoked', async () => {
      execFileSync('sqlcmd', [
        ...localDatabase(),
        '-Q',
        "DELETE FROM [identity].UserWarehouseAssignments WHERE UserId=(SELECT Id FROM [identity].Users WHERE NormalizedUserName=N'S59-WAREHOUSE');",
      ]);
      await warehouse.getByRole('button', { name: 'Tải lại chi tiết', exact: true }).click();
      await expect(warehouse.getByRole('alert')).toBeVisible();
      await expect(warehouse.getByRole('heading', { name: original.number })).toHaveCount(0);
    });
  } finally {
    await Promise.all([secondary.close(), scoped.close(), adminContext.close()]);
  }
});
