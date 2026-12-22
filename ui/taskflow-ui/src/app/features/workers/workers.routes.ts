import { type Routes } from '@angular/router';
import { WorkersStore } from './workers.store';

export default [
  {
    path: '',
    title: $localize`:@@workers.pageTitle:Воркеры`,
    providers: [WorkersStore],
    loadComponent: () => import('./workers-page'),
  },
] satisfies Routes;
