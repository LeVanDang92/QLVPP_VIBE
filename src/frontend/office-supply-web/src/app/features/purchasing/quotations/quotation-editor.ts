import { Component, DestroyRef, HostListener, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable } from '@angular/core/rxjs-interop';
import {
  FormArray,
  FormBuilder,
  FormControl,
  FormGroup,
  ReactiveFormsModule,
  Validators,
} from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { BehaviorSubject, catchError, combineLatest, map, of, switchMap } from 'rxjs';
import { AuthSession } from '../../../core/auth/auth-session';
import { canWriteQuotes, hasAll } from './purchasing-access';
import { PurchasingApi, Quotation, QuotationItem, QuoteInput } from './purchasing-api';
import { PurchasingPicker, Reference } from './purchasing-picker';
import {
  businessDay,
  decimalValidator,
  displayDate,
  displayDecimal,
  exactDecimal,
  httpStatus,
  PostIntent,
  purchasingError,
  refreshAccess,
} from './purchasing-values';
import { QUOTES_ROUTE, quoteStatusLabels } from './quotation-list';

type LineForm = FormGroup<{
  productId: FormControl<string>;
  quantity: FormControl<string>;
  unitPrice: FormControl<string>;
}>;

@Component({
  imports: [
    ReactiveFormsModule,
    RouterLink,
    MatButtonModule,
    MatFormFieldModule,
    MatInputModule,
    PurchasingPicker,
  ],
  templateUrl: './quotation-editor.html',
  styleUrl: './purchasing.scss',
})
export class QuotationEditor {
  private readonly fb = inject(FormBuilder).nonNullable;
  private readonly api = inject(PurchasingApi);
  private readonly auth = inject(AuthSession);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  private readonly route = inject(ActivatedRoute);
  private readonly request = new BehaviorSubject<'initial' | 'compare'>('initial');
  private readonly key = new PostIntent<QuoteInput>();
  readonly canWrite = computed(() => canWriteQuotes(this.auth.user()));
  readonly supplierLookup = computed(() => hasAll(this.auth.user(), 'suppliers.view'));
  readonly productLookup = computed(() => hasAll(this.auth.user(), 'catalog.view'));
  readonly original = signal<Quotation | null>(null);
  readonly current = signal<Quotation | null>(null);
  readonly editing = signal(false);
  readonly loading = signal(false);
  readonly saving = signal(false);
  readonly stale = signal(false);
  readonly uncertain = signal(false);
  readonly denied = signal(false);
  readonly error = signal('');
  readonly lines = new FormArray<LineForm>([]);
  readonly form = this.fb.group({
    supplierId: ['', Validators.required],
    validUntil: [businessDay(), Validators.required],
    currency: ['VND'],
    notes: ['', Validators.maxLength(1000)],
    items: this.lines,
  });
  readonly supplier = signal<Reference | null>(null);
  readonly products = new Map<LineForm, Reference>();
  readonly listRoute = QUOTES_ROUTE;
  readonly labels = quoteStatusLabels;
  readonly date = displayDate;
  readonly decimal = displayDecimal;
  readonly supplierLabel = $localize`Nhà cung cấp`;
  readonly productLabel = $localize`Vật phẩm`;

  constructor() {
    combineLatest([
      this.route.paramMap.pipe(map((params) => params.get('id'))),
      toObservable(this.canWrite),
      this.request,
    ])
      .pipe(
        switchMap(([id, allowed, mode]) => {
          this.editing.set(!!id);
          this.loading.set(allowed && !!id);
          if (!allowed || !id) {
            if (!allowed) this.clearSensitive();
            return of(null);
          }
          if (mode === 'initial') this.clearSensitive();
          this.error.set('');
          return this.api.quote(id).pipe(
            map((quote) => ({ quote, mode })),
            catchError((failure: unknown) => {
              this.readError(failure);
              return of(null);
            }),
          );
        }),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        this.loading.set(false);
        if (result?.mode === 'compare') this.current.set(result.quote);
        if (result?.mode === 'initial') this.loadForm(result.quote);
      });
  }

  setSupplier(reference: Reference | null) {
    this.supplier.set(reference);
    this.form.controls.supplierId.setValue(reference?.id ?? '');
    this.form.markAsDirty();
  }

  addLine(item?: QuotationItem) {
    const line = this.fb.group({
      productId: [item?.productId ?? '', Validators.required],
      quantity: [item?.quantity ?? '', decimalValidator(3)],
      unitPrice: [item?.unitPrice ?? '', decimalValidator(4)],
    });
    if (item)
      this.products.set(line, {
        id: item.productId,
        code: item.productCode,
        name: item.productName,
      });
    this.lines.push(line);
    if (!item) this.form.markAsDirty();
  }

  pickProduct(index: number, item: Reference | null) {
    const line = this.lines.at(index);
    if (item) this.products.set(line, item);
    else this.products.delete(line);
    line.controls.productId.setValue(item?.id ?? '');
    this.form.markAsDirty();
  }

  removeLine(index: number) {
    this.products.delete(this.lines.at(index));
    this.lines.removeAt(index);
    this.form.markAsDirty();
  }

  reload() {
    this.request.next(this.stale() ? 'compare' : 'initial');
  }

  useCurrent() {
    const current = this.current();
    if (current) this.loadForm(current);
  }

  save() {
    if (this.saving() || this.stale() || !this.canWrite() || this.denied()) return;
    const original = this.original();
    if (this.editing() && original?.status !== 'Draft') return;
    this.form.markAllAsTouched();
    const input = this.form.getRawValue();
    if (this.form.invalid) {
      this.error.set(
        $localize`Hãy chọn nhà cung cấp, ngày và vật phẩm, rồi nhập số lượng và đơn giá đúng định dạng.`,
      );
      return;
    }
    if (new Set(input.items.map((item) => item.productId)).size !== input.items.length) {
      this.error.set($localize`Mỗi vật phẩm chỉ được xuất hiện một lần.`);
      return;
    }
    if ([...this.products.values()].some((item) => item.unitOfMeasureIsActive === false)) {
      this.error.set($localize`Vật phẩm được chọn phải có đơn vị cơ sở đang hoạt động.`);
      return;
    }

    const body: QuoteInput = {
      ...input,
      notes: input.notes.trim() || null,
      items: input.items.map((item) => ({
        productId: item.productId,
        quantity: exactDecimal(item.quantity, 3) ?? '',
        unitPrice: exactDecimal(item.unitPrice, 4) ?? '',
      })),
    };
    const intent = this.key.prepare(body);
    const response = original
      ? this.api.editQuote(original.id, original.version, intent.body)
      : this.api.createQuote(intent.body, intent.key);
    this.saving.set(true);
    this.error.set('');
    response.pipe(takeUntilDestroyed(this.destroy)).subscribe({
      next: (saved) => {
        this.saving.set(false);
        this.uncertain.set(false);
        this.form.markAsPristine();
        this.key.clear();
        void this.router.navigate([this.listRoute, saved.id]);
      },
      error: (failure: unknown) => {
        this.saving.set(false);
        const status = httpStatus(failure);
        this.stale.set(status === 412 || status === 428);
        this.uncertain.set(status === 0 || status >= 500);
        this.readError(failure, true);
      },
    });
  }

  canLeave() {
    return (
      !this.form.dirty || window.confirm($localize`Bạn có thay đổi chưa lưu. Rời khỏi biểu mẫu?`)
    );
  }

  @HostListener('window:beforeunload', ['$event'])
  protect(event: BeforeUnloadEvent) {
    if (this.form.dirty) event.preventDefault();
  }

  private loadForm(quote: Quotation) {
    this.clearSensitive();
    this.denied.set(false);
    this.original.set(quote);
    if (quote.status !== 'Draft') return;
    this.supplier.set({ id: quote.supplierId, code: quote.supplierCode, name: quote.supplierName });
    this.form.patchValue({
      supplierId: quote.supplierId,
      validUntil: quote.validUntil,
      currency: quote.currency,
      notes: quote.notes ?? '',
    });
    for (const item of quote.items) this.addLine(item);
    this.form.markAsPristine();
  }

  private clearSensitive() {
    this.key.clear();
    this.stale.set(false);
    this.uncertain.set(false);
    this.original.set(null);
    this.current.set(null);
    this.products.clear();
    this.lines.clear();
    this.supplier.set(null);
    this.form.reset({ supplierId: '', validUntil: businessDay(), currency: 'VND', notes: '' });
  }

  private readError(error: unknown, mutation = false) {
    const status = httpStatus(error);
    if ([401, 403, 404].includes(status)) {
      this.clearSensitive();
      this.denied.set(true);
      refreshAccess(this.auth);
      if (status === 401) void this.router.navigate(['/login']);
    }
    this.error.set(purchasingError(error, mutation));
  }
}
