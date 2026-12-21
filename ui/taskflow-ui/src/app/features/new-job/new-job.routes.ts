import { type Routes } from '@angular/router';

export default [
  {
    path: '',
    title: $localize`:@@newJob.pageTitle:Новый job`,
    loadComponent: () => import('./new-job-page'),
  },
] satisfies Routes;
