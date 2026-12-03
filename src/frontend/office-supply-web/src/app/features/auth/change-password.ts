import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { Router, RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { AuthSession } from '../../core/auth/auth-session';
import { LogoutButton } from './logout-button';

@Component({
  imports: [
    ReactiveFormsModule,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    RouterLink,
    LogoutButton,
  ],
  template: `
    <section class="auth-panel" aria-labelledby="password-title">
      <h2 id="password-title" i18n>Đổi mật khẩu</h2>
      @if (session.user()?.mustChangePassword) {
        <p i18n>Bạn cần đổi mật khẩu trước khi sử dụng tài khoản.</p>
      }
      <form [formGroup]="form" (ngSubmit)="submit()">
        <mat-form-field appearance="outline">
          <mat-label i18n>Mật khẩu hiện tại</mat-label>
          <input
            matInput
            type="password"
            autocomplete="current-password"
            formControlName="currentPassword"
          />
          <mat-error i18n>Nhập mật khẩu hiện tại.</mat-error>
        </mat-form-field>
        <mat-form-field appearance="outline">
          <mat-label i18n>Mật khẩu mới</mat-label>
          <input
            matInput
            type="password"
            autocomplete="new-password"
            formControlName="newPassword"
          />
          <mat-error i18n>Mật khẩu mới phải có từ 12 đến 256 ký tự.</mat-error>
        </mat-form-field>
        <mat-form-field appearance="outline">
          <mat-label i18n>Nhập lại mật khẩu mới</mat-label>
          <input
            matInput
            type="password"
            autocomplete="new-password"
            formControlName="confirmation"
          />
          <mat-error i18n>Nhập lại mật khẩu mới.</mat-error>
        </mat-form-field>
        @if (error()) {
          <p class="auth-error" role="alert">{{ error() }}</p>
        }
        <div class="auth-actions">
          <button mat-flat-button type="submit" [disabled]="busy()" i18n>Đổi mật khẩu</button>
          @if (!session.user()?.mustChangePassword) {
            <a mat-button routerLink="/account" i18n>Quay lại</a>
          } @else {
            <app-logout-button [disabled]="busy()" />
          }
        </div>
      </form>
    </section>
  `,
})
export class ChangePassword {
  readonly session = inject(AuthSession);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly form = inject(NonNullableFormBuilder).group({
    currentPassword: ['', [Validators.required, Validators.maxLength(256)]],
    newPassword: ['', [Validators.required, Validators.minLength(12), Validators.maxLength(256)]],
    confirmation: ['', [Validators.required, Validators.maxLength(256)]],
  });

  submit() {
    if (this.busy() || this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const { currentPassword, newPassword, confirmation } = this.form.getRawValue();
    if (newPassword !== confirmation) {
      this.error.set($localize`Hai mật khẩu mới không khớp.`);
      return;
    }

    this.busy.set(true);
    this.error.set('');
    this.session
      .changePassword(currentPassword, newPassword)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: () => {
          this.form.reset();
          void this.router.navigate(['/login'], {
            replaceUrl: true,
            queryParams: { passwordChanged: '1' },
          });
        },
        error: (error: unknown) => {
          if (error instanceof HttpErrorResponse && error.status === 401) {
            void this.router.navigateByUrl('/login', { replaceUrl: true });
            return;
          }

          this.error.set(
            $localize`Không thể đổi mật khẩu. Kiểm tra mật khẩu hiện tại rồi thử lại.`,
          );
        },
      });
  }
}
