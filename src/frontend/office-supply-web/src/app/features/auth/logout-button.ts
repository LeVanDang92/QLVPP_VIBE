import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { Router } from '@angular/router';
import { finalize } from 'rxjs';
import { AuthSession } from '../../core/auth/auth-session';

@Component({
  selector: 'app-logout-button',
  imports: [MatButtonModule],
  template: `
    <button
      mat-stroked-button
      type="button"
      [disabled]="busy() || disabled()"
      (click)="logout()"
      i18n
    >
      Đăng xuất
    </button>
    @if (error()) {
      <p class="auth-error" role="alert">{{ error() }}</p>
    }
  `,
})
export class LogoutButton {
  private readonly session = inject(AuthSession);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  readonly disabled = input(false);
  readonly busy = signal(false);
  readonly error = signal('');

  logout() {
    if (this.busy() || this.disabled()) return;
    this.busy.set(true);
    this.error.set('');
    this.session
      .logout()
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.busy.set(false)),
      )
      .subscribe({
        next: () => void this.router.navigateByUrl('/login', { replaceUrl: true }),
        error: (error: unknown) => {
          if (error instanceof HttpErrorResponse && error.status === 401) {
            void this.router.navigateByUrl('/login', { replaceUrl: true });
            return;
          }

          this.error.set($localize`Không thể đăng xuất lúc này. Vui lòng thử lại.`);
        },
      });
  }
}
