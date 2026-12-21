import { type Routes } from '@angular/router';

export default [
  {
    path: '',
    title: $localize`:@@jobDetails.pageTitle:Job`,
    loadComponent: () => import('./job-details-page'),
  },
] satisfies Routes;
