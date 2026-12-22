import { type CanDeactivateFn, type Routes } from '@angular/router';
import type NewJobPage from './new-job-page';

const confirmLeave: CanDeactivateFn<NewJobPage> = (page) => page.canLeave();

export default [
  {
    path: '',
    title: $localize`:@@newJob.pageTitle:Новый job`,
    loadComponent: () => import('./new-job-page'),
    canDeactivate: [confirmLeave],
    runGuardsAndResolvers: 'paramsOrQueryParamsChange',
  },
] satisfies Routes;
