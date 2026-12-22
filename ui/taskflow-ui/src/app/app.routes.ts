import { type Routes } from '@angular/router';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'jobs' },
  { path: 'jobs/new', loadChildren: () => import('@features/new-job/new-job.routes') },
  { path: 'jobs/:id', loadChildren: () => import('@features/job-details/job-details.routes') },
  { path: 'jobs', loadChildren: () => import('@features/jobs/jobs.routes') },
  { path: 'workers', loadChildren: () => import('@features/workers/workers.routes') },
  {
    path: '**',
    title: $localize`:@@notFound.pageTitle:Страница не найдена`,
    loadComponent: () => import('@core/layout/not-found-page'),
  },
];
