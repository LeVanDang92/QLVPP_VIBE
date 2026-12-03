import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { finalize } from 'rxjs';
import { AuthSession } from '../../core/auth/auth-session';

@Component({
  imports: [ReactiveFormsModule, MatButtonModule, MatFormFieldModule, MatInputModule, RouterLink],
  template: `
    <section class="auth-panel" aria-labelledby="login-title">
      <h2 id="login-title" i18n>Đăng nhập</h2>
      @if (passwordChanged) {
        <p role="status" i18n>Mật khẩu đã được đổi. Vui lòng đăng nhập lại.</p>
      }
      <form [formGroup]="form" (ngSubmit)="submit()">
        <mat-form-field appearance="outline">
          <mat-label i18n>Tên đăng nhập</mat-label>
          <input matInput autocomplete="username" formControlName="userName" />
          <mat-error i18n>Nhập tên đăng nhập hợp lệ.</mat-error>
        </mat-form-field>
        <mat-form-field appearance="outline">
          <mat-label i18n>Mật khẩu</mat-label>
          <input
            matInput
            type="password"
            autocomplete="current-password"
            formControlName="password"
          />
          <mat-error i18n>Nhập mật khẩu.</mat-error>
        </mat-form-field>
        @if (error()) {
          <p class="auth-error" role="alert">{{ error() }}</p>
        }
        <div class="auth-actions">
          <button mat-flat-button type="submit" [disabled]="busy()" i18n>Đăng nhập</button>
          <a mat-button routerLink="/forgot-password" i18n>Quên mật khẩu?</a>
        </div>
      </form>
    </section>
  `,
})
export class Login {
  private readonly session = inject(AuthSession);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  readonly passwordChanged =
    inject(ActivatedRoute).snapshot.queryParamMap.get('passwordChanged') === '1';
  readonly busy = signal(false);
  readonly error = signal('');
  readonly form = inject(NonNullableFormBuilder).group({
    userName: ['', [Validators.required, Validators.maxLength(256)]],
    password: ['', [Validators.required, Validators.maxLength(256)]],
  });

  submit() {
    if (this.busy() || this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const { userName, password } = this.form.getRawValue();
    if (!userName.trim()) {
      this.error.set($localize`Nhập tên đăng nhập hợp lệ.`);
      return;
    }

    this.busy.set(true);
    this.error.set('');
    this.session
      .login(userName.trim(), password)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: () => {
          this.form.reset();
          void this.router.navigateByUrl('/account', { replaceUrl: true });
        },
        error: (error: unknown) => {
          const status = error instanceof HttpErrorResponse ? error.status : 0;
          if (status === 401) {
            this.error.set($localize`Tên đăng nhập hoặc mật khẩu không đúng.`);
          } else if (status === 429) {
            this.error.set($localize`Quá nhiều lần thử. Vui lòng đợi rồi thử lại.`);
          } else {
            this.error.set($localize`Không thể đăng nhập lúc này. Vui lòng thử lại.`);
          }
        },
      });
  }
}
