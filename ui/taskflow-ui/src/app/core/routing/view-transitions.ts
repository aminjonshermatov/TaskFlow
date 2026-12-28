import { inject } from '@angular/core';
import {
  type IsActiveMatchOptions,
  Router,
  type ViewTransitionInfo,
  isActive,
} from '@angular/router';

const SAME_PAGE: IsActiveMatchOptions = {
  paths: 'exact',
  matrixParams: 'exact',
  queryParams: 'ignored',
  fragment: 'ignored',
};

export function skipSamePageTransitions({ transition }: ViewTransitionInfo): void {
  const router = inject(Router);
  const target = router.currentNavigation()?.finalUrl;
  if (target !== undefined && isActive(target, router, SAME_PAGE)()) {
    transition.skipTransition();
  }
}
