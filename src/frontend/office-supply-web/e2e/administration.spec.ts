import { expect, test } from '@playwright/test';

test('shows the scoped directory and handles denied administration routes', async ({ page }) => {
  await page.route('**/api/v1/auth/me', (route) =>
    route.fulfill({
      json: {
        userId: 'scoped-user',
        displayName: 'Người dùng kiểm thử',
        departmentId: 'scope-department',
        roles: ['ScopedRole'],
        permissions: [
          { permission: 'organization.manage', scope: 'Department' },
          { permission: 'identity.manage', scope: 'Own' },
          { permission: 'finance.view', scope: 'All' },
        ],
        mustChangePassword: false,
      },
    }),
  );
  await page.route('**/api/v1/departments?*', (route) => {
    const params = new URL(route.request().url()).searchParams;
    const index = Number(params.get('page'));
    const search = params.get('search');
    return route.fulfill({
      json: {
        page: index,
        pageSize: 25,
        totalCount: search ? 1 : 26,
        items: [
          {
            id: 'fixture-' + index,
            name: search ? 'Kết quả ' + search : 'Phòng ban trang ' + index,
            code: 'D-01',
            details: null,
            isActive: true,
          },
        ],
      },
    });
  });
  await page.route('**/api/v1/users?*', (route) => route.fulfill({ status: 403 }));

  await page.goto('/account');
  await expect(page.getByRole('link', { name: 'Người dùng' })).toHaveCount(0);
  await page.getByRole('link', { name: 'Phòng ban' }).click();
  await expect(page.getByRole('cell', { name: 'Phòng ban trang 1' })).toBeVisible();
  await page.getByRole('button', { name: 'Trang sau' }).click();
  await expect(page.getByRole('cell', { name: 'Phòng ban trang 2' })).toBeVisible();
  await page.getByLabel('Tìm kiếm').fill('Kho');
  await page.getByRole('button', { name: 'Tìm', exact: true }).click();
  await expect(page.getByRole('cell', { name: 'Kết quả Kho' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Trang sau' })).toBeDisabled();

  await page.goto('/administration/users');
  await expect(page.getByRole('alert')).toHaveText('Bạn không có quyền xem mục quản trị này.');
});

test('submits a department with an idempotency key and opens the audit log', async ({ page }) => {
  await page.route('**/api/v1/auth/me', (route) =>
    route.fulfill({
      json: {
        userId: 'admin',
        displayName: 'Quản trị viên',
        departmentId: null,
        roles: ['SystemAdmin'],
        permissions: [
          { permission: 'organization.manage', scope: 'All' },
          { permission: 'audit.view', scope: 'All' },
        ],
        mustChangePassword: false,
      },
    }),
  );
  await page.route('**/api/v1/auth/csrf', (route) =>
    route.fulfill({
      status: 204,
      headers: { 'Set-Cookie': 'XSRF-TOKEN=test-csrf; Path=/; SameSite=Lax' },
    }),
  );
  const department = {
    id: 'department-1',
    name: 'Phòng Tài vụ',
    code: 'FIN',
    isActive: true,
    details: null,
    version: 'version',
    email: null,
    departmentId: null,
    employeeId: null,
    roleIds: null,
    grants: null,
  };
  await page.route('**/api/v1/departments**', (route) => {
    const request = route.request();
    if (request.method() === 'POST') {
      expect(request.headers()['idempotency-key']).toMatch(/^[a-f0-9-]{36}$/);
      expect(request.headers()['x-xsrf-token']).toBe('test-csrf');
      expect(request.postDataJSON()).toEqual({ name: department.name, code: department.code });
      return route.fulfill({ status: 201, json: department });
    }
    return route.fulfill({ json: { items: [department], page: 1, pageSize: 25, totalCount: 1 } });
  });
  await page.route('**/api/v1/audit-logs?*', (route) =>
    route.fulfill({
      json: {
        page: 1,
        pageSize: 25,
        totalCount: 1,
        items: [
          {
            id: 'audit-1',
            actorId: 'admin',
            action: 'department.create',
            resourceType: 'Department',
            resourceId: department.id,
            occurredAt: '2026-11-27T08:00:00Z',
            correlationId: 'trace-1',
            beforeJson: null,
            afterJson: '{"Code":"FIN"}',
            reason: null,
          },
        ],
      },
    }),
  );

  await page.goto('/administration/departments');
  await page.getByRole('link', { name: 'Thêm mới' }).click();
  await page.getByLabel('Tên', { exact: false }).fill(department.name);
  await page.getByLabel('Mã', { exact: false }).fill(department.code);
  await page.getByRole('button', { name: 'Lưu thông tin' }).click();
  await expect(page.getByRole('cell', { name: department.name })).toBeVisible();
  await page.getByRole('main').getByRole('link', { name: 'Nhật ký kiểm toán' }).click();
  await expect(page.getByRole('cell', { name: 'department.create' })).toBeVisible();
  await page.getByRole('button', { name: /27\/11\/2026/ }).click();
  const log = page.getByRole('dialog', { name: 'Chi tiết nhật ký kiểm toán' });
  await expect(log.getByText('trace-1', { exact: true })).toBeVisible();
});
