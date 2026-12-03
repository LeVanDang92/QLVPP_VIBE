import { inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, CanActivateFn, NavigationEnd, Route, Router } from '@angular/router';
import { filter } from 'rxjs';

export function workspaceDialogRoute(route: Route, label: string): Route {
  const { loadComponent, canDeactivate, ...entry } = route;
  return {
    ...entry,
    data: { ...entry.data, workspaceDialog: label },
    loadComponent: () => import('./workspace-dialog').then((module) => module.WorkspaceDialog),
    children: [{ path: '', loadComponent, canDeactivate }],
  };
}

export function guardListOnly(guard: CanActivateFn): CanActivateFn {
  return (route, state) => !!route.firstChild || guard(route, state);
}

export function refreshWhenDialogCloses(refresh: (state: Record<string, unknown>) => void) {
  const route = inject(ActivatedRoute);
  const router = inject(Router);
  let hadDialog = false;
  router.events
    .pipe(
      filter((event) => event instanceof NavigationEnd),
      takeUntilDestroyed(),
    )
    .subscribe(() => {
      const hasDialog = !!route.firstChild?.snapshot.data['workspaceDialog'];
      if (hadDialog && !hasDialog) refresh(router.currentNavigation()?.extras.state ?? {});
      hadDialog = hasDialog;
    });
}
