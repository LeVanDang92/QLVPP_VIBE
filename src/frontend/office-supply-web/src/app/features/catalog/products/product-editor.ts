import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  DestroyRef,
  TemplateRef,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  AbstractControl,
  NonNullableFormBuilder,
  ReactiveFormsModule,
  Validators,
} from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog, MatDialogModule } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Observable, finalize } from 'rxjs';
import { AuthSession } from '../../../core/auth/auth-session';
import { categoryAccess } from '../categories/category-access';
import { Product, ProductApi, ProductInput } from './product-api';
import { ProductReference, ProductReferencePicker } from './product-reference-picker';
import { canonicalStockQuantity, displayStockQuantity } from './stock-quantity';

@Component({
  imports: [
    RouterLink,
    ReactiveFormsModule,
    MatButtonModule,
    MatDialogModule,
    MatFormFieldModule,
    MatInputModule,
    ProductReferencePicker,
  ],
  templateUrl: './product-editor.html',
  styles: [
    `
      form {
        display: grid;
        gap: 0.75rem;
        max-width: 36rem;
      }
      .actions {
        display: flex;
        flex-wrap: wrap;
        gap: 0.75rem;
      }
    `,
  ],
})
export class ProductEditor {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly api = inject(ProductApi);
  private readonly auth = inject(AuthSession);
  private readonly destroy = inject(DestroyRef);
  private readonly dialog = inject(MatDialog);
  private readonly forms = inject(NonNullableFormBuilder);
  private readonly confirmation = viewChild.required<TemplateRef<unknown>>('confirm');
  private readonly id = this.route.snapshot.paramMap.get('id') ?? '';
  private createIntent?: { payload: string; key: string };
  private deactivateKey?: string;

  readonly isNew = this.route.snapshot.data['mode'] === 'new';
  readonly editing = this.route.snapshot.data['mode'] !== 'detail';
  readonly title = this.isNew
    ? $localize`Thêm vật phẩm`
    : this.editing
      ? $localize`Chỉnh sửa vật phẩm`
      : $localize`Chi tiết vật phẩm`;
  readonly entry = signal<Product | null>(null);
  readonly newer = signal<Product | null>(null);
  readonly loading = signal(!this.isNew);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  readonly stale = signal(false);
  readonly canManage = computed(() => categoryAccess(this.auth.user(), 'catalog.manage'));
  readonly displayQuantity = displayStockQuantity;
  readonly form = this.forms.group({
    code: ['', [Validators.required, Validators.maxLength(50)]],
    name: ['', [Validators.required, Validators.maxLength(200)]],
    category: this.forms.control<ProductReference | null>(null, Validators.required),
    unit: this.forms.control<ProductReference | null>(null, Validators.required),
    description: ['', Validators.maxLength(1000)],
    minimumStockLevel: [
      '0',
      (control: AbstractControl<string>) =>
        canonicalStockQuantity(control.value) === null ? { quantity: true } : null,
    ],
  });

  constructor() {
    if (!this.isNew) this.load();
  }

  load() {
    this.run(this.api.get(this.id), (item) => this.setEntry(item), this.loading);
  }

  save() {
    if (this.busy() || this.stale() || !this.canManage()) return;
    this.form.markAllAsTouched();
    const form = this.form.getRawValue();
    const code = form.code.trim();
    const name = form.name.trim();
    const minimumStockLevel = canonicalStockQuantity(form.minimumStockLevel);
    if (
      this.form.invalid ||
      !code ||
      !name ||
      !form.category ||
      !form.unit ||
      minimumStockLevel === null
    ) {
      this.error.set($localize`Kiểm tra thông tin bắt buộc và mức tồn kho tối thiểu.`);
      return;
    }
    const body: ProductInput = {
      code,
      name,
      categoryId: form.category.id,
      unitOfMeasureId: form.unit.id,
      description: form.description.trim() || null,
      minimumStockLevel,
    };

    if (this.isNew) {
      const payload = JSON.stringify(body);
      if (this.createIntent?.payload !== payload) {
        this.createIntent = { payload, key: crypto.randomUUID() };
      }
      this.run(this.api.create(body, this.createIntent.key), () => {
        this.createIntent = undefined;
        void this.router.navigate(['/catalog/products'], { state: { productSaved: true } });
      });
    } else {
      const item = this.entry();
      if (item)
        this.run(this.api.update(item, body), (updated) => {
          this.setEntry(updated);
          this.notice.set($localize`Đã lưu vật phẩm.`);
        });
    }
  }

  confirmDeactivate() {
    if (this.busy() || this.stale() || !this.canManage()) return;
    this.dialog
      .open(this.confirmation(), { ariaLabelledBy: 'deactivate-title' })
      .afterClosed()
      .pipe(takeUntilDestroyed(this.destroy))
      .subscribe((confirmed) => {
        const item = this.entry();
        if (confirmed !== true || !item?.isActive || this.busy()) return;
        this.deactivateKey ??= crypto.randomUUID();
        this.run(this.api.deactivate(item, this.deactivateKey), (updated) => {
          this.setEntry(updated);
          this.notice.set($localize`Đã ngừng hoạt động vật phẩm.`);
        });
      });
  }

  compare() {
    this.run(this.api.get(this.id), (item) => this.newer.set(item));
  }

  useLatest(keepInputs: boolean) {
    const item = this.newer();
    if (!item) return;
    this.setEntry(item, keepInputs);
    this.error.set('');
  }

  private setEntry(item: Product, keepInputs = false) {
    this.entry.set(item);
    this.newer.set(null);
    this.stale.set(false);
    this.deactivateKey = undefined;
    const category = {
      id: item.categoryId,
      name: item.categoryName,
      isActive: item.categoryIsActive,
    };
    const unit = {
      id: item.unitOfMeasureId,
      name: item.unitOfMeasureName,
      isActive: item.unitOfMeasureIsActive,
    };
    if (!keepInputs) {
      this.form.reset({
        code: item.code,
        name: item.name,
        category,
        unit,
        description: item.description ?? '',
        minimumStockLevel: displayStockQuantity(item.minimumStockLevel),
      });
    } else {
      if (this.form.controls.category.value?.id === category.id)
        this.form.controls.category.setValue(category);
      if (this.form.controls.unit.value?.id === unit.id) this.form.controls.unit.setValue(unit);
    }
  }

  private run(
    request: Observable<Product>,
    complete: (item: Product) => void,
    pending = this.busy,
  ) {
    this.error.set('');
    this.notice.set('');
    pending.set(true);
    request
      .pipe(
        finalize(() => pending.set(false)),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe({
        next: complete,
        error: (error: unknown) => {
          if (error instanceof HttpErrorResponse) {
            if (error.status === 401) void this.router.navigateByUrl('/login');
            if (error.status === 412) this.stale.set(true);
            this.error.set(this.message(error));
          } else {
            this.error.set($localize`Không hoàn tất được thao tác. Vui lòng thử lại.`);
          }
        },
      });
  }

  private message(error: HttpErrorResponse) {
    if (error.status === 409 && error.error?.code === 'DUPLICATE_VALUE')
      return $localize`Mã vật phẩm đã được sử dụng.`;
    if (error.status === 409) return $localize`Yêu cầu xung đột với thao tác trước đó.`;
    if (error.status === 412)
      return $localize`Vật phẩm đã thay đổi. Hãy tải và so sánh phiên bản mới.`;
    if (error.status === 400) {
      switch (error.error?.code) {
        case 'INVALID_CATEGORY':
        case 'INACTIVE_CATEGORY':
          return $localize`Chọn một danh mục còn hoạt động.`;
        case 'INVALID_UNIT_OF_MEASURE':
        case 'INACTIVE_UNIT_OF_MEASURE':
          return $localize`Chọn một đơn vị tính còn hoạt động.`;
        case 'INVALID_MINIMUM_STOCK_LEVEL':
          return $localize`Mức tồn kho tối thiểu phải không âm và có tối đa ba chữ số thập phân.`;
        default:
          return $localize`Kiểm tra mã, tên, mô tả và các giá trị vật phẩm.`;
      }
    }
    if (error.status === 403) return $localize`Bạn không có quyền thực hiện thao tác này.`;
    if (error.status === 404) return $localize`Không tìm thấy vật phẩm.`;
    return $localize`Không hoàn tất được thao tác. Vui lòng thử lại.`;
  }
}
