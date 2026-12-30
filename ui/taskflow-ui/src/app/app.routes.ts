import { type Routes } from '@angular/router';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'jobs' },
  { path: 'jobs/new', loadChildren: () => import('@features/new-job/new-job.routes') },
  { path: 'jobs/:id', loadChildren: () => import('@features/job-details/job-details.routes') },
  { path: 'jobs', loadChildren: () => import('@features/jobs/jobs.routes') },
  { path: 'runs/:id', loadChildren: () => import('@features/run-details/run-details.routes') },
  { path: 'runs', loadChildren: () => import('@features/runs/runs.routes') },
  { path: 'templates', loadChildren: () => import('@features/templates/templates.routes') },
  { path: 'schedules', loadChildren: () => import('@features/schedules/schedules.routes') },
  { path: 'resources', loadChildren: () => import('@features/resources/resources.routes') },
  { path: 'workers', loadChildren: () => import('@features/workers/workers.routes') },
  {
    path: '**',
    title: $localize`:@@notFound.pageTitle:Страница не найдена`,
    loadComponent: () => import('@core/layout/not-found-page'),
  },
];
