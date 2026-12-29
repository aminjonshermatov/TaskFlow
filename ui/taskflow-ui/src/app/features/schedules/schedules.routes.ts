import { type Routes } from '@angular/router';
import { SchedulesStore } from './schedules.store';

export default [
  {
    path: '',
    title: $localize`:@@schedules.pageTitle:Расписания`,
    providers: [SchedulesStore],
    loadComponent: () => import('./schedules-page'),
  },
  {
    path: 'new',
    title: $localize`:@@scheduleForm.newPageTitle:Новое расписание`,
    loadComponent: () => import('./schedule-form-page'),
  },
  {
    path: ':id/edit',
    title: $localize`:@@scheduleForm.editPageTitle:Изменить расписание`,
    loadComponent: () => import('./schedule-form-page'),
  },
  {
    path: ':id',
    title: $localize`:@@schedule.pageTitle:Расписание`,
    loadComponent: () => import('./schedule-page'),
  },
] satisfies Routes;
