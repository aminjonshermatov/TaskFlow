import { Component, computed, inject } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { DateTimePipe } from '@shared/format/date-time.pipe';
import { TimeTitlePipe } from '@shared/format/time-title.pipe';
import { ErrorText } from '@shared/ui/error-text';
import { SchedulesStore } from './schedules.store';

@Component({
  selector: 'tf-schedules-page',
  imports: [DateTimePipe, ErrorText, MatButton, MatIcon, RouterLink, TimeTitlePipe],
  template: `
    <div class="tf-schedules__head">
      <h1 class="tf-page-title" i18n="@@schedules.title">Расписания</h1>
      <a matButton="filled" class="tf-schedules__add" routerLink="/schedules/new">
        <mat-icon svgIcon="tf:add" />
        <span i18n="@@schedules.add">Новое расписание</span>
      </a>
    </div>

    @if (store.actionError(); as error) {
      <p class="tf-schedules__action-error" role="alert"><tf-error-text [error]="error" /></p>
    }

    @if (store.error(); as error) {
      <tf-error-text [error]="error" />
    } @else if (store.loaded() && store.items().length === 0) {
      <p class="tf-schedules__empty" i18n="@@schedules.empty">
        Расписаний пока нет. Создайте первое — job или run будет запускаться по cron.
      </p>
    } @else {
      <div
        class="tf-schedules__table"
        role="table"
        i18n-aria-label="@@schedules.tableLabel"
        aria-label="Расписания"
      >
        <div class="tf-schedules__row tf-schedules__row--head" role="row">
          <span role="columnheader" i18n="@@schedules.column.name">Расписание</span>
          <span role="columnheader" i18n="@@schedules.column.cron">Cron</span>
          <span role="columnheader" i18n="@@schedules.column.kind">Запускает</span>
          <span role="columnheader" i18n="@@schedules.column.next">Следующий запуск</span>
          <span role="columnheader"
            ><span class="tf-visually-hidden" i18n="@@schedules.column.actions"
              >Действия</span
            ></span
          >
        </div>
        @for (row of rows(); track row.trigger.id) {
          @let trigger = row.trigger;
          <div
            class="tf-schedules__row"
            role="row"
            [class.tf-schedules__row--paused]="trigger.paused"
          >
            <span role="cell" class="tf-schedules__name">
              <a [routerLink]="['/schedules', trigger.id]">{{ trigger.name ?? trigger.cron }}</a>
            </span>
            <span role="cell" class="tf-schedules__cron">
              <code class="tf-mono">{{ trigger.cron }}</code>
              <span class="tf-schedules__zone">{{ trigger.timeZone }}</span>
            </span>
            <span
              role="cell"
              class="tf-schedules__kind"
              [class]="'tf-schedules__kind--' + trigger.kind"
            >
              @if (trigger.kind === 'template') {
                <ng-container i18n="@@schedules.kind.template">шаблон</ng-container>
              } @else if (trigger.kind === 'run') {
                <ng-container i18n="@@schedules.kind.run">run</ng-container>
              } @else {
                <ng-container i18n="@@schedules.kind.job">job</ng-container>
              }
            </span>
            <span role="cell">
              @if (trigger.paused) {
                <span class="tf-schedules__paused" i18n="@@schedules.paused">на паузе</span>
              } @else if (trigger.nextFireAt; as next) {
                <span [title]="next | timeTitle">{{ next | dateTime }}</span>
              }
            </span>
            <span role="cell" class="tf-schedules__actions">
              <button
                matButton
                type="button"
                class="tf-schedules__toggle"
                [disabled]="row.busy"
                (click)="store.setPaused(trigger.id, !trigger.paused)"
              >
                @if (trigger.paused) {
                  <ng-container i18n="@@schedules.resume">Возобновить</ng-container>
                } @else {
                  <ng-container i18n="@@schedules.pause">Пауза</ng-container>
                }
              </button>
            </span>
          </div>
        }
      </div>
    }
  `,
  styles: `
    .tf-schedules__head {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 1rem;
    }

    .tf-schedules__empty,
    .tf-schedules__zone,
    .tf-schedules__paused {
      color: var(--mat-sys-on-surface-variant);
    }

    .tf-schedules__action-error {
      color: var(--mat-sys-error);
    }

    .tf-schedules__table {
      display: grid;
      grid-template-columns:
        minmax(10rem, 2fr) minmax(10rem, 2fr) max-content minmax(10rem, 1fr)
        max-content;
      column-gap: 1rem;
    }

    .tf-schedules__row {
      display: contents;
    }

    .tf-schedules__row > span {
      display: flex;
      align-items: center;
      gap: 0.5rem;
      min-width: 0;
      padding: 0.25rem 0;
      border-bottom: 1px solid var(--mat-sys-outline-variant);
    }

    .tf-schedules__row--head > span {
      padding: 0.5rem 0;
      font: var(--mat-sys-label-large);
      color: var(--mat-sys-on-surface-variant);
    }

    .tf-schedules__row--paused > span {
      opacity: 0.7;
    }

    .tf-schedules__name a {
      overflow: hidden;
      white-space: nowrap;
      text-overflow: ellipsis;
    }

    .tf-schedules__kind {
      font: var(--mat-sys-label-medium);
    }
  `,
})
export default class SchedulesPage {
  protected readonly store = inject(SchedulesStore);
  protected readonly rows = computed(() => {
    const busy = new Set(this.store.busy());
    return this.store.items().map((trigger) => ({ trigger, busy: busy.has(trigger.id) }));
  });
}
