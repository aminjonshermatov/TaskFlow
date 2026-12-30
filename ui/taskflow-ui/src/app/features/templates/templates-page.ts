import { Component, inject } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { DateTimePipe } from '@shared/format/date-time.pipe';
import { NumberPipe } from '@shared/format/number.pipe';
import { TimeTitlePipe } from '@shared/format/time-title.pipe';
import { ErrorText } from '@shared/ui/error-text';
import { TemplatesStore } from './templates.store';

@Component({
  selector: 'tf-templates-page',
  imports: [DateTimePipe, ErrorText, MatButton, MatIcon, NumberPipe, RouterLink, TimeTitlePipe],
  providers: [TemplatesStore],
  template: `
    <div class="tf-templates__head">
      <h1 class="tf-page-title" i18n="@@templates.title">Шаблоны</h1>
      <a matButton="filled" class="tf-templates__add" routerLink="/templates/new">
        <mat-icon svgIcon="tf:add" />
        <span i18n="@@templates.add">Новый шаблон</span>
      </a>
    </div>

    <label class="tf-templates__search">
      <span class="tf-visually-hidden" i18n="@@templates.search">Поиск по имени</span>
      <input
        type="search"
        i18n-placeholder="@@templates.searchPlaceholder"
        placeholder="Поиск по имени"
        [value]="store.q()"
        (input)="onSearch($event)"
      />
    </label>

    <div
      class="tf-templates__filters"
      role="group"
      i18n-aria-label="@@templates.filter"
      aria-label="Какие шаблоны показывать"
    >
      <button
        type="button"
        class="tf-templates__chip"
        [attr.aria-pressed]="!store.archived()"
        (click)="store.showArchived(false)"
        i18n="@@templates.active"
      >
        Активные
      </button>
      <button
        type="button"
        class="tf-templates__chip tf-templates__chip--archived"
        [attr.aria-pressed]="store.archived()"
        (click)="store.showArchived(true)"
        i18n="@@templates.archived"
      >
        Архив
      </button>
    </div>

    @if (store.error(); as error) {
      <p class="tf-templates__error" role="alert"><tf-error-text [error]="error" /></p>
    }
    @if (store.loaded() && store.items().length === 0 && store.error() === null) {
      <p class="tf-templates__empty" i18n="@@templates.empty">
        Шаблонов нет. Соберите run в редакторе и сохраните его шаблоном.
      </p>
    } @else {
      <ul class="tf-templates__list">
        @for (template of store.items(); track template.id) {
          <li class="tf-templates__item">
            <a class="tf-templates__name" [routerLink]="['/templates', template.id]">{{
              template.name
            }}</a>
            @if (template.description; as description) {
              <span class="tf-templates__description">{{ description }}</span>
            }
            <span class="tf-templates__meta">
              <span i18n="@@templates.version">версия {{ template.latestVersion }}</span>
              ·
              <span i18n="@@templates.tasks">{template.taskCount, plural,
                one {{{ template.taskCount | tfNumber }} задача}
                few {{{ template.taskCount | tfNumber }} задачи}
                other {{{ template.taskCount | tfNumber }} задач}
              }</span>
              ·
              @if (template.archivedAt; as archivedAt) {
                <span class="tf-templates__archived-at" i18n="@@templates.archivedAt"
                  >в архиве с
                  <span [title]="archivedAt | timeTitle">{{ archivedAt | dateTime }}</span></span
                >
              } @else {
                <span [title]="template.updatedAt | timeTitle">{{
                  template.updatedAt | dateTime
                }}</span>
              }
            </span>
          </li>
        }
      </ul>
      @if (store.nextAfter()) {
        <button
          matButton
          type="button"
          class="tf-templates__more"
          [disabled]="store.loadingMore()"
          (click)="store.loadMore()"
          i18n="@@templates.more"
        >
          Показать ещё
        </button>
      }
    }
  `,
  styles: `
    .tf-templates__head {
      display: flex;
      align-items: center;
      justify-content: space-between;
      gap: 1rem;
    }

    .tf-templates__search input {
      box-sizing: border-box;
      width: min(100%, 24rem);
      padding: 0.5rem 0.75rem;
      border: 1px solid var(--mat-sys-outline);
      border-radius: var(--mat-sys-corner-extra-small);
      background: var(--mat-sys-surface-container-lowest);
      color: var(--mat-sys-on-surface);
      font: var(--mat-sys-body-large);
    }

    .tf-templates__filters {
      display: flex;
      gap: 0.5rem;
      margin-top: 0.75rem;
    }

    .tf-templates__chip {
      padding: 0.25rem 0.875rem;
      border: 1px solid var(--mat-sys-outline-variant);
      border-radius: 8px;
      background: transparent;
      color: var(--mat-sys-on-surface-variant);
      font: var(--mat-sys-label-large);
      cursor: pointer;

      &[aria-pressed='true'] {
        border-color: transparent;
        background: var(--mat-sys-secondary-container);
        color: var(--mat-sys-on-secondary-container);
      }
    }

    .tf-templates__error {
      color: var(--mat-sys-error);
    }

    .tf-templates__empty,
    .tf-templates__description,
    .tf-templates__meta {
      color: var(--mat-sys-on-surface-variant);
    }

    .tf-templates__list {
      display: flex;
      flex-direction: column;
      margin: 1rem 0 0;
      padding: 0;
      list-style: none;
    }

    .tf-templates__item {
      display: flex;
      flex-direction: column;
      gap: 0.125rem;
      padding: 0.75rem 0;
      border-bottom: 1px solid var(--mat-sys-outline-variant);
    }

    .tf-templates__name {
      font: var(--mat-sys-title-medium);
    }

    .tf-templates__meta {
      font: var(--mat-sys-body-small);
    }
  `,
})
export default class TemplatesPage {
  protected readonly store = inject(TemplatesStore);

  protected onSearch(event: Event): void {
    this.store.setQuery((event.target as HTMLInputElement).value);
  }
}
