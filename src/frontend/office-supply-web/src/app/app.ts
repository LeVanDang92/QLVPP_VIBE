import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, inject, viewChild, ElementRef } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter, map } from 'rxjs';
import { AuthSession } from './core/auth/auth-session';
import { LogoutButton } from './features/auth/logout-button';
import { WorkspaceNavigation } from './workspace-navigation';

@Component({
  imports: [NgTemplateOutlet, RouterLink, RouterLinkActive, RouterOutlet, LogoutButton],
  selector: 'app-root',
  templateUrl: './app.html',
  styleUrl: './app.scss',
})
export class App {
  private readonly router = inject(Router);
  readonly session = inject(AuthSession);
  readonly navigation = inject(WorkspaceNavigation);
  readonly drawer = viewChild<ElementRef<HTMLDialogElement>>('drawer');
  private readonly route = toSignal(
    this.router.events.pipe(
      filter((event): event is NavigationEnd => event instanceof NavigationEnd),
      map((event) => event.urlAfterRedirects.split(/[?#]/, 1)[0]),
    ),
    { initialValue: this.router.url.split(/[?#]/, 1)[0] },
  );
  readonly workspace = computed(
    () =>
      !!this.session.user() &&
      !this.session.user()?.mustChangePassword &&
      !['/', '/login', '/forgot-password', '/reset-password', '/confirm-email'].includes(
        this.route(),
      ),
  );
  readonly activeGroup = computed(() =>
    this.navigation
      .groups()
      .find(({ links }) =>
        links.some(({ path }) => this.route() === path || this.route().startsWith(path + '/')),
      ),
  );
  readonly activePage = computed(
    () =>
      this.activeGroup()?.links.find(
        ({ path }) => this.route() === path || this.route().startsWith(path + '/'),
      )?.label ??
      (this.route() === '/change-password' ? $localize`Đổi mật khẩu` : $localize`Tổng quan`),
  );
  readonly initials = computed(() =>
    (this.session.user()?.displayName ?? '')
      .trim()
      .split(/\s+/)
      .slice(-2)
      .map((part) => part.charAt(0))
      .join('')
      .toUpperCase(),
  );

  moveToContent(event: MouseEvent) {
    event.preventDefault();
    (event.currentTarget as HTMLElement)
      .closest('.workspace')
      ?.querySelector<HTMLElement>('#workspace-content')
      ?.focus();
  }
}
