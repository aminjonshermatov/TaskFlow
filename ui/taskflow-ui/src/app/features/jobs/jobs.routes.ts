import { type Routes } from '@angular/router';

export default [
  {
    path: '',
    title: $localize`:@@jobs.pageTitle:Jobs`,
    loadComponent: () => import('./jobs-page'),
  },
] satisfies Routes;
