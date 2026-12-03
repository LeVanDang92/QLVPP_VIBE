import { expect, test } from '@playwright/test';

test('requests email recovery and handles confirmation and reset links without retaining the token in the URL', async ({
  page,
}) => {
  const userId = '99a54bea-6974-4eec-90da-cd593fba57b3';
  const token = 'test_url-safe_token';
  await page.route('**/api/v1/auth/*', async (route) => {
    const action = route.request().url().split('/').at(-1);
    if (action === 'me') return route.fulfill({ status: 401 });
    if (action === 'forgot-password') {
      expect(route.request().postDataJSON()).toEqual({ email: 'test@example.test' });
    } else if (action === 'confirm-email') {
      expect(route.request().postDataJSON()).toEqual({ userId, token });
    } else if (action === 'reset-password') {
      expect(route.request().postDataJSON()).toEqual({
        userId,
        token,
        newPassword: 'test-Replacement-Only',
      });
    }
    return route.fulfill({ status: 204 });
  });

  await page.goto('/login');
  await page.getByRole('link', { name: 'Quên mật khẩu?' }).click();
  await page.getByLabel('Email nội bộ').fill('test@example.test');
  await page.getByRole('button', { name: 'Khôi phục mật khẩu' }).click();
  await expect(page.getByRole('status')).toContainText('Nếu email thuộc một tài khoản hợp lệ');

  await page.goto(`/confirm-email#userId=${userId}&token=${token}`);
  await expect(page).toHaveURL(/\/confirm-email$/);
  await page.getByRole('button', { name: 'Xác nhận email' }).click();
  await expect(page.getByRole('status')).toContainText('Email đã được xác nhận');

  await page.goto(`/reset-password#userId=${userId}&token=${token}`);
  await expect(page).toHaveURL(/\/reset-password$/);
  await page.getByLabel('Mật khẩu mới', { exact: true }).fill('test-Replacement-Only');
  await page.getByLabel('Nhập lại mật khẩu mới', { exact: true }).fill('test-Replacement-Only');
  await page.getByRole('button', { name: 'Đặt lại mật khẩu' }).click();
  await expect(page.getByRole('status')).toContainText('Mật khẩu đã được đặt lại');
});

test('opens the Vietnamese application shell', async ({ page }) => {
  await page.route('**/api/v1/auth/me', (route) => route.fulfill({ status: 401 }));
  await page.goto('/');

  await expect(
    page.getByRole('heading', { level: 1, name: 'Quản lý văn phòng phẩm' }),
  ).toBeVisible();
  await expect(page.locator('html')).toHaveAttribute('lang', 'vi');
});

test('completes first password change, signs in again, and logs out', async ({ page, context }) => {
  let signedIn = false;
  let mustChangePassword = true;
  const initialPassword = 'test-only-initial';
  const replacementPassword = 'test-only-replacement';

  await context.addCookies([
    { name: 'XSRF-TOKEN', value: 'test-csrf-token', url: 'http://localhost:4201' },
  ]);
  await page.route('**/api/v1/auth/*', async (route) => {
    const action = route.request().url().split('/').at(-1);
    if (action === 'me') {
      return route.fulfill(
        signedIn
          ? {
              json: {
                userId: 'test-user',
                displayName: 'Quản trị kiểm thử',
                departmentId: null,
                roles: ['SystemAdmin'],
                permissions: [{ permission: 'identity.manage', scope: 'All' }],
                mustChangePassword,
              },
            }
          : { status: 401 },
      );
    }
    if (action === 'csrf') return route.fulfill({ status: 204 });

    expect(route.request().headers()['x-xsrf-token']).toBe('test-csrf-token');
    if (action === 'login') {
      expect(route.request().postDataJSON()).toEqual({
        userName: 'test-admin',
        password: mustChangePassword ? initialPassword : replacementPassword,
      });
      signedIn = true;
    } else if (action === 'change-password') {
      expect(route.request().postDataJSON()).toEqual({
        currentPassword: initialPassword,
        newPassword: replacementPassword,
      });
      mustChangePassword = false;
      signedIn = false;
    } else if (action === 'logout') {
      signedIn = false;
    }
    return route.fulfill({ status: 204 });
  });

  await page.goto('/account');
  await expect(page).toHaveURL(/\/login$/);
  await page.getByLabel('Tên đăng nhập', { exact: true }).fill('test-admin');
  await page.getByLabel('Mật khẩu', { exact: true }).fill(initialPassword);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await expect(page).toHaveURL(/\/change-password$/);

  await page.getByLabel('Mật khẩu hiện tại', { exact: true }).fill(initialPassword);
  await page.getByLabel('Mật khẩu mới', { exact: true }).fill(replacementPassword);
  await page.getByLabel('Nhập lại mật khẩu mới', { exact: true }).fill('not-the-same-password');
  await page.getByRole('button', { name: 'Đổi mật khẩu' }).click();
  await expect(page.getByRole('alert')).toHaveText('Hai mật khẩu mới không khớp.');
  await page.getByLabel('Nhập lại mật khẩu mới', { exact: true }).fill(replacementPassword);
  await page.getByRole('button', { name: 'Đổi mật khẩu' }).click();
  await expect(page.getByRole('status')).toHaveText(
    'Mật khẩu đã được đổi. Vui lòng đăng nhập lại.',
  );

  await page.getByLabel('Tên đăng nhập', { exact: true }).fill('test-admin');
  await page.getByLabel('Mật khẩu', { exact: true }).fill(replacementPassword);
  await page.getByRole('button', { name: 'Đăng nhập' }).click();
  await expect(page).toHaveURL(/\/account$/);
  await expect(page.getByRole('banner').getByText('Quản trị kiểm thử')).toBeVisible();
  await page.getByRole('button', { name: 'Đăng xuất' }).click();
  await expect(page).toHaveURL(/\/login$/);
});

test('shows only permitted ERP destinations and supports keyboard navigation on mobile', async ({
  page,
}) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.route('**/api/v1/auth/me', (route) =>
    route.fulfill({
      json: {
        userId: 'workspace-user',
        displayName: 'Người dùng kiểm thử',
        roles: [],
        departmentId: null,
        mustChangePassword: false,
        permissions: [{ permission: 'catalog.view', scope: 'All' }],
      },
    }),
  );
  await page.route('**/api/v1/categories*', (route) =>
    route.fulfill({ json: { items: [], page: 1, pageSize: 25, totalCount: 0 } }),
  );
  await page.goto('/account');
  await expect(page.getByRole('heading', { level: 1, name: 'Tổng quan' })).toBeVisible();
  const trigger = page.getByRole('button', { name: 'Menu', exact: true });
  const drawer = page.getByRole('dialog', { name: 'Menu phân hệ' });
  await expect(drawer).toBeHidden();
  await trigger.click();
  await expect(drawer.getByRole('link', { name: 'Danh mục vật phẩm' })).toBeVisible();
  await expect(drawer.getByRole('link', { name: 'Tổng hợp nhu cầu' })).toHaveCount(0);
  await page.keyboard.press('Escape');
  await expect(drawer).toBeHidden();
  await expect(trigger).toBeFocused();
  await trigger.click();
  await drawer.getByRole('link', { name: 'Danh mục vật phẩm' }).click();
  await expect(page).toHaveURL(/\/catalog\/categories$/);
  await expect(drawer).toBeHidden();
  await expect(page.getByRole('navigation', { name: 'Vị trí hiện tại' })).toContainText(
    'Danh mục vật phẩm',
  );
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(
    true,
  );
});
