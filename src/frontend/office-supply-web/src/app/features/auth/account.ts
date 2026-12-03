import { Component, inject } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';
import { AuthSession } from '../../core/auth/auth-session';
import { WorkspaceNavigation } from '../../workspace-navigation';

@Component({
  imports: [MatButtonModule, RouterLink],
  template: `
    <section class="overview" aria-labelledby="overview-title">
      <div class="overview-hero">
        <div>
          <h1 id="overview-title" i18n>Tổng quan</h1>
          @if (session.user()?.displayName; as name) {
            <p i18n>Xin chào, {{ name }}.</p>
          }
        </div>
        <a routerLink="/change-password" class="overview-settings" i18n>Đổi mật khẩu</a>
      </div>
      <div class="overview-content">
        <h2 i18n>Phân hệ của bạn</h2>
        <div class="overview-grid">
          @for (group of navigation.groups(); track group.key) {
            <article class="overview-card" [attr.data-module]="group.key">
              <span class="overview-symbol" aria-hidden="true"></span>
              <h3>{{ group.label }}</h3>
              <p>{{ group.description }}</p>
              <a mat-button [routerLink]="group.links[0].path" i18n>
                Mở {{ group.label }} <span aria-hidden="true">↗</span>
              </a>
            </article>
          } @empty {
            <p class="overview-empty" role="status" i18n>
              Bạn chưa được cấp quyền vào phân hệ nào.
            </p>
          }
        </div>
        @if (session.user()?.roles?.length) {
          <section class="overview-access" aria-labelledby="roles-title">
            <h2 id="roles-title" i18n>Vai trò của bạn</h2>
            <ul>
              @for (role of session.user()?.roles; track role) {
                <li>{{ role }}</li>
              }
            </ul>
          </section>
        }
      </div>
    </section>
  `,
  styleUrl: './account.scss',
})
export class Account {
  readonly session = inject(AuthSession);
  readonly navigation = inject(WorkspaceNavigation);
}
