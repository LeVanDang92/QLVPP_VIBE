import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { AuthSession } from '../../../core/auth/auth-session';
import { canViewCycles } from './cycle-access';
import { CycleApi, CycleMutationKey, OrderCycle, cycleError, cycleLabels } from './cycle-api';
import { formatVietnamDeadline, fromVietnamFields, toVietnamFields } from './cycle-deadline';

@Component({
  imports: [ReactiveFormsModule, RouterLink, MatButtonModule, MatFormFieldModule, MatInputModule],
  templateUrl: './cycle-editor.html',
  styles: [
    `
      .cycle-form {
        display: grid;
        grid-template-columns: repeat(auto-fit, minmax(min(100%, 13rem), 1fr));
        gap: 8px 12px;
        max-width: 54rem;
      }
      .cycle-form > div {
        grid-column: 1 / -1;
      }
    `,
  ],
})
export class CycleEditor {
  private readonly api = inject(CycleApi);
  private readonly auth = inject(AuthSession);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  private readonly key = new CycleMutationKey();
  readonly id = inject(ActivatedRoute).snapshot.paramMap.get('id');
  readonly item = signal<OrderCycle | null>(null);
  readonly latest = signal<OrderCycle | null>(null);
  readonly stale = signal(false);
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly labels = cycleLabels;
  readonly format = formatVietnamDeadline;
  readonly form = new FormGroup({
    code: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.pattern(/^(?!0000)[0-9]{4}-(0[1-9]|1[0-2])$/)],
    }),
    date: new FormControl('', { nonNullable: true, validators: Validators.required }),
    time: new FormControl('', { nonNullable: true, validators: Validators.required }),
  });

  constructor() {
    if (this.id) this.load();
  }

  canLeave() {
    return (
      !this.form.dirty ||
      window.confirm($localize`Bạn có muốn rời màn hình và bỏ thay đổi chưa lưu?`)
    );
  }

  load(compare = false) {
    if (!this.id || this.loading()) return;
    this.loading.set(true);
    this.api
      .find(this.id)
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: (item) => {
          this.loading.set(false);
          this.error.set('');
          if (compare) {
            this.latest.set(item);
            return;
          }
          this.item.set(item);
          this.form.reset({ code: item.code, ...toVietnamFields(item.deadlineAt) });
        },
        error: (error: unknown) => {
          this.loading.set(false);
          this.fail(error);
        },
      });
  }

  useLatestVersion() {
    const item = this.latest();
    if (item?.status !== 'Draft') return;
    this.item.set(item);
    this.stale.set(false);
    this.latest.set(null);
    this.error.set('');
  }

  save() {
    if (this.busy() || this.stale() || (this.id && this.item()?.status !== 'Draft')) return;
    this.form.markAllAsTouched();
    const { code, date, time } = this.form.getRawValue();
    const deadlineAt = fromVietnamFields(date, time);
    if (this.form.invalid || !deadlineAt) {
      this.error.set($localize`Nhập mã kỳ YYYY-MM và hạn gửi hợp lệ theo giờ Việt Nam.`);
      return;
    }
    const body = { code, deadlineAt };
    this.error.set('');
    this.busy.set(true);
    this.api
      .save(body, this.item() ?? undefined, this.id ? undefined : this.key.for(body))
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe({
        next: (item) => {
          this.busy.set(false);
          this.form.markAsPristine();
          if (canViewCycles(this.auth.user()))
            void this.router.navigate(['/requests/cycles', item.id]);
          else void this.router.navigateByUrl('/account');
        },
        error: (error: unknown) => {
          this.busy.set(false);
          if (error instanceof HttpErrorResponse && error.status === 412) this.stale.set(true);
          this.fail(error);
        },
      });
  }

  private fail(error: unknown) {
    this.error.set(cycleError(error));
    if (error instanceof HttpErrorResponse && error.status === 401) {
      this.form.markAsPristine();
      void this.router.navigateByUrl('/login');
    }
  }
}
