import { type CanDeactivateFn, type Routes } from '@angular/router';
import type TemplateEditorPage from './editor/template-editor-page';

const confirmLeave: CanDeactivateFn<TemplateEditorPage> = (page) => page.canLeave();

export default [
  {
    path: '',
    title: $localize`:@@templates.pageTitle:Шаблоны`,
    loadComponent: () => import('./templates-page'),
  },
  {
    path: 'new',
    title: $localize`:@@editor.newPageTitle:Новый шаблон`,
    loadComponent: () => import('./editor/template-editor-page'),
    canDeactivate: [confirmLeave],
  },
  {
    path: ':id/edit',
    title: $localize`:@@editor.editPageTitle:Редактор шаблона`,
    loadComponent: () => import('./editor/template-editor-page'),
    canDeactivate: [confirmLeave],
  },
  {
    path: ':id',
    title: $localize`:@@template.pageTitle:Шаблон`,
    loadComponent: () => import('./template-page'),
    runGuardsAndResolvers: 'paramsOrQueryParamsChange',
  },
] satisfies Routes;
