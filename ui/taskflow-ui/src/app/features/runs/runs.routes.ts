import { type Routes } from '@angular/router';
import { RunsStore } from './runs.store';

export default [
  {
    path: '',
    title: $localize`:@@runs.pageTitle:Runs`,
    providers: [RunsStore],
    loadComponent: () => import('./runs-page'),
  },
] satisfies Routes;
