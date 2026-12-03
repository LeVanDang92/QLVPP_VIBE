import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { catchError, of, switchMap, tap, throwError } from 'rxjs';

export interface CurrentUser {
  readonly userId: string;
  readonly displayName: string;
  readonly departmentId: string | null;
  readonly roles: readonly string[];
  readonly permissions: readonly { readonly permission: string; readonly scope: string }[];
  readonly mustChangePassword: boolean;
}

@Injectable({ providedIn: 'root' })
export class AuthSession {
  private readonly http = inject(HttpClient);
  private readonly currentUser = signal<CurrentUser | null>(null);
  readonly user = this.currentUser.asReadonly();

  refresh() {
    return this.http.get<CurrentUser>('/api/v1/auth/me').pipe(
      catchError((error: unknown) =>
        error instanceof HttpErrorResponse && error.status === 401
          ? of(null)
          : throwError(() => error),
      ),
      tap((user) => this.currentUser.set(user)),
    );
  }

  login(userName: string, password: string) {
    return this.mutate('login', { userName, password });
  }

  changePassword(currentPassword: string, newPassword: string) {
    return this.mutate('change-password', { currentPassword, newPassword }).pipe(
      tap(() => this.currentUser.set(null)),
    );
  }

  logout() {
    return this.mutate('logout', {}).pipe(tap(() => this.currentUser.set(null)));
  }

  forgotPassword(email: string) {
    return this.mutate('forgot-password', { email });
  }

  confirmEmail(userId: string, token: string) {
    return this.mutate('confirm-email', { userId, token });
  }

  resetPassword(userId: string, token: string, newPassword: string) {
    return this.mutate('reset-password', { userId, token, newPassword });
  }

  private mutate(
    action:
      | 'login'
      | 'logout'
      | 'change-password'
      | 'forgot-password'
      | 'confirm-email'
      | 'reset-password',
    body: object,
  ) {
    return this.http
      .get<void>('/api/v1/auth/csrf')
      .pipe(switchMap(() => this.http.post<void>(`/api/v1/auth/${action}`, body)));
  }
}
