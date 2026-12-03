import { DOCUMENT } from '@angular/common';
import {
  AfterViewInit,
  Component,
  DestroyRef,
  inject,
  TemplateRef,
  viewChild,
  ViewContainerRef,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog, MatDialogModule } from '@angular/material/dialog';
import { ActivatedRoute, Router, RouterOutlet } from '@angular/router';
import { filter } from 'rxjs';

@Component({
  imports: [MatButtonModule, MatDialogModule, RouterOutlet],
  template: `
    <ng-template #body>
      <div class="workspace-dialog-bar">
        <button mat-button type="button" (click)="close()" i18n>Đóng hộp thoại</button>
      </div>
      <mat-dialog-content class="workspace-dialog-body">
        <router-outlet />
      </mat-dialog-content>
    </ng-template>
  `,
})
export class WorkspaceDialog implements AfterViewInit {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly dialog = inject(MatDialog);
  private readonly destroy = inject(DestroyRef);
  private readonly document = inject(DOCUMENT);
  private readonly viewContainer = inject(ViewContainerRef);
  private readonly body = viewChild.required<TemplateRef<unknown>>('body');

  ngAfterViewInit() {
    const ref = this.dialog.open(this.body(), {
      ariaLabel: this.route.snapshot.data['workspaceDialog'],
      autoFocus: 'dialog',
      closeOnNavigation: false,
      disableClose: true,
      panelClass: 'workspace-dialog',
      viewContainerRef: this.viewContainer,
      width: '1080px',
      maxWidth: 'calc(100vw - 24px)',
      maxHeight: 'calc(100dvh - 24px)',
    });
    ref
      .keydownEvents()
      .pipe(
        filter((event) => event.key === 'Escape' && !event.defaultPrevented),
        takeUntilDestroyed(this.destroy),
      )
      .subscribe((event) => {
        event.preventDefault();
        this.close();
      });
    this.destroy.onDestroy(() => ref.close());
    ref.afterClosed().subscribe(() => {
      if (!this.dialog.openDialogs.length && this.document.activeElement === this.document.body) {
        this.document.getElementById('workspace-content')?.focus({ preventScroll: true });
      }
    });
  }

  close() {
    void this.router.navigate(['.'], {
      relativeTo: this.route.parent,
      queryParamsHandling: 'preserve',
      replaceUrl: true,
    });
  }
}
