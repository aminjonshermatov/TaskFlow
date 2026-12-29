import { type Routes } from '@angular/router';
import { ResourcesStore } from './resources.store';

export default [
  {
    path: '',
    title: $localize`:@@resources.pageTitle:Ресурсы`,
    providers: [ResourcesStore],
    loadComponent: () => import('./resources-page'),
  },
] satisfies Routes;
