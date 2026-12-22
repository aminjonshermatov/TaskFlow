import { type Routes } from '@angular/router';

export default [
  {
    path: '',
    title: $localize`:@@workers.pageTitle:Воркеры`,
    loadComponent: () => import('./workers-page'),
  },
] satisfies Routes;
