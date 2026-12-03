import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { switchMap } from 'rxjs';

export interface DirectoryItem {
  readonly id: string;
  readonly name: string;
  readonly code: string | null;
  readonly details: string | null;
  readonly isActive: boolean | null;
}

export interface DirectoryPage<T = DirectoryItem> {
  readonly items: readonly T[];
  readonly page: number;
  readonly pageSize: number;
  readonly totalCount: number;
}

export interface AuditEntry {
  readonly id: string;
  readonly actorId: string | null;
  readonly action: string;
  readonly resourceType: string;
  readonly resourceId: string | null;
  readonly occurredAt: string;
  readonly correlationId: string;
  readonly beforeJson: string | null;
  readonly afterJson: string | null;
  readonly reason: string | null;
}

export const scopes = ['Own', 'Department', 'Assigned', 'All'] as const;
export type Scope = (typeof scopes)[number];
export interface Grant {
  readonly permission: string;
  readonly scope: Scope;
}

export type EditableDirectory = 'users' | 'roles' | 'departments' | 'employees';

export interface AdministrationDetail {
  readonly id: string;
  readonly name: string;
  readonly version: string;
  readonly code: string | null;
  readonly email: string | null;
  readonly isActive: boolean | null;
  readonly departmentId: string | null;
  readonly employeeId: string | null;
  readonly roleIds: readonly string[] | null;
  readonly grants: readonly Grant[] | null;
  readonly warehouseAssignments?: readonly WarehouseAssignment[];
}

export interface WarehouseAssignment {
  readonly warehouseId: string;
  readonly warehouseCode: string;
  readonly warehouseName: string;
  readonly departmentId: string | null;
  readonly departmentName: string | null;
  readonly isActive: boolean;
}

export interface DepartmentManagers {
  readonly departmentId: string;
  readonly managerUserIds: readonly string[];
  readonly version: string;
  readonly candidates: DirectoryPage | null;
}

@Injectable({ providedIn: 'root' })
export class AdministrationApi {
  private readonly http = inject(HttpClient);

  list(directory: string, page = 1, search = '', pageSize = 25) {
    return this.http.get<DirectoryPage>(`/api/v1/${directory}`, {
      params: { page, pageSize, search, sort: 'name' },
    });
  }

  audit(page: number, search: string) {
    return this.http.get<DirectoryPage<AuditEntry>>('/api/v1/audit-logs', {
      params: { page, search },
    });
  }

  detail(directory: EditableDirectory, id: string) {
    return this.http.get<AdministrationDetail>(`/api/v1/${directory}/${id}`);
  }

  managers(id: string, search = '') {
    return this.http.get<DepartmentManagers>(`/api/v1/departments/${id}/managers`, {
      params: { search, pageSize: 100 },
    });
  }

  warehouseOptions(id: string, page: number, search: string) {
    return this.http.get<DirectoryPage<WarehouseAssignment>>(
      `/api/v1/users/${encodeURIComponent(id)}/warehouse-options`,
      {
        params: { page, pageSize: 10, search, sort: 'name' },
      },
    );
  }

  replaceWarehouseAssignments(
    id: string,
    warehouseIds: readonly string[],
    version: string,
    key: string,
  ) {
    return this.save<AdministrationDetail>(
      'POST',
      `users/${encodeURIComponent(id)}/warehouses`,
      { warehouseIds },
      version,
      key,
    );
  }

  save<T>(method: 'POST' | 'PUT', path: string, body: object, version?: string, key?: string) {
    const headers: Record<string, string> = {};
    if (version) headers['If-Match'] = `"${version}"`;
    if (key) headers['Idempotency-Key'] = key;
    return this.http
      .get<void>('/api/v1/auth/csrf')
      .pipe(switchMap(() => this.http.request<T>(method, `/api/v1/${path}`, { body, headers })));
  }
}
