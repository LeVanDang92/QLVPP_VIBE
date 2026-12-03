import { CurrentUser } from '../../core/auth/auth-session';

export const directories = [
  { key: 'users', label: $localize`Người dùng`, permission: 'identity.manage' },
  { key: 'roles', label: $localize`Vai trò`, permission: 'identity.manage' },
  { key: 'permissions', label: $localize`Danh mục quyền`, permission: 'identity.manage' },
  { key: 'departments', label: $localize`Phòng ban`, permission: 'organization.manage' },
  { key: 'employees', label: $localize`Nhân viên`, permission: 'organization.manage' },
  { key: 'audit-logs', label: $localize`Nhật ký kiểm toán`, permission: 'audit.view' },
] as const;

export function authorizedDirectories(user: CurrentUser | null) {
  return directories.filter(({ permission }) =>
    user?.permissions.some(
      (grant) =>
        grant.permission === permission &&
        (grant.scope === 'All' ||
          (permission === 'organization.manage' && grant.scope === 'Department')),
    ),
  );
}
