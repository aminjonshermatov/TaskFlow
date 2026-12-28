import { type Routes } from '@angular/router';

export default [
  {
    path: '',
    title: $localize`:@@runDetails.pageTitle:Run`,
    loadComponent: () => import('./run-details-page'),
  },
] satisfies Routes;
