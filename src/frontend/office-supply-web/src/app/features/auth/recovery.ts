import { Location } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { AuthSession } from '../../core/auth/auth-session';

@Component({
  imports: [MatButtonModule, MatFormFieldModule, MatInputModule, ReactiveFormsModule, RouterLink],
  template: `
    <section class="auth-panel" aria-labelledby="recovery-title">
      <h2 id="recovery-title">{{ title }}</h2>
      @if (done()) {
        @switch (page) {
          @case ('forgot-password') {
            <p role="status" i18n>
              Nếu email thuộc một tài khoản hợp lệ, bạn sẽ nhận được hướng dẫn xác nhận email hoặc
              đặt lại mật khẩu.
            </p>
          }
          @case ('confirm-email') {
            <p role="status" i18n>Email đã được xác nhận. Bạn có thể yêu cầu đặt lại mật khẩu.</p>
            <a mat-button routerLink="/forgot-password" i18n>Yêu cầu đặt lại mật khẩu</a>
          }
          @default {
            <p role="status" i18n>Mật khẩu đã được đặt lại. Vui lòng đăng nhập lại.</p>
          }
        }
      } @else if (page !== 'forgot-password' && !hasLink) {
        <p role="alert" class="auth-error" i18n>Liên kết không hợp lệ hoặc đã hết hạn.</p>
        <a mat-button routerLink="/forgot-password" i18n>Yêu cầu liên kết mới</a>
      } @else {
        <form [formGroup]="form" (ngSubmit)="submit()">
          @if (page === 'forgot-password') {
            <mat-form-field appearance="outline">
              <mat-label i18n>Email nội bộ</mat-label>
              <input matInput type="email" autocomplete="email" formControlName="email" />
              <mat-error i18n>Nhập địa chỉ email hợp lệ.</mat-error>
            </mat-form-field>
          }
          @if (page === 'reset-password') {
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
          }
          @if (error()) {
            <p role="alert" class="auth-error">{{ error() }}</p>
          }
          <button mat-flat-button type="submit" [disabled]="busy()">{{ title }}</button>
        </form>
      }
      <a mat-button routerLink="/login" i18n>Quay lại đăng nhập</a>
    </section>
  `,
})
export class Recovery {
  private readonly session = inject(AuthSession);
  private readonly destroy = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute).snapshot;
  private readonly params = new URLSearchParams(this.route.fragment ?? '');
  private readonly userId = this.params.get('userId') ?? '';
  private readonly token = this.params.get('token') ?? '';
  readonly page = this.route.routeConfig?.path ?? 'forgot-password';
  readonly hasLink =
    /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(this.userId) &&
    this.token.length > 0 &&
    this.token.length <= 4096;
  readonly title =
    this.page === 'forgot-password'
      ? $localize`Khôi phục mật khẩu`
      : this.page === 'confirm-email'
        ? $localize`Xác nhận email`
        : $localize`Đặt lại mật khẩu`;
  readonly busy = signal(false);
  readonly done = signal(false);
  readonly error = signal('');
  readonly form = inject(NonNullableFormBuilder).group({
    email: ['', [Validators.required, Validators.email, Validators.maxLength(256)]],
    newPassword: ['', [Validators.required, Validators.minLength(12), Validators.maxLength(256)]],
    confirmation: ['', [Validators.required, Validators.maxLength(256)]],
  });

  constructor() {
    const location = inject(Location);
    if (this.route.fragment) {
      location.replaceState('/' + this.page);
    }
  }

  submit() {
    if (this.busy() || this.done() || (this.page !== 'forgot-password' && !this.hasLink)) return;
    const { email, newPassword, confirmation } = this.form.controls;
    this.error.set('');
    if (this.page === 'forgot-password' && email.invalid) {
      email.markAsTouched();
      return;
    }

    if (this.page === 'reset-password') {
      if (newPassword.invalid || confirmation.invalid) {
        this.form.markAllAsTouched();
        return;
      }
      if (newPassword.value !== confirmation.value) {
        this.error.set($localize`Hai mật khẩu mới không khớp.`);
        return;
      }
    }

    const request =
      this.page === 'forgot-password'
        ? this.session.forgotPassword(email.value.trim())
        : this.page === 'confirm-email'
          ? this.session.confirmEmail(this.userId, this.token)
          : this.session.resetPassword(this.userId, this.token, newPassword.value);
    this.busy.set(true);
    request
      .pipe(
        takeUntilDestroyed(this.destroy),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: () => {
          this.form.reset();
          this.done.set(true);
        },
        error: (error: unknown) => {
          if (error instanceof HttpErrorResponse && error.status === 429) {
            this.error.set($localize`Quá nhiều lần thử. Vui lòng đợi rồi thử lại.`);
          } else if (
            error instanceof HttpErrorResponse &&
            error.status === 400 &&
            this.page !== 'forgot-password'
          ) {
            this.error.set($localize`Liên kết không hợp lệ hoặc đã hết hạn.`);
          } else {
            this.error.set($localize`Không thể xử lý yêu cầu. Vui lòng thử lại.`);
          }
        },
      });
  }
}
