import { Component, inject, input } from '@angular/core';
import { MatIconButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { RESOURCE_CONTENT_URL } from '@entities/resource/data/resource-links';
import { BytesPipe } from '@shared/format/bytes.pipe';
import type { JobInputView, JobOutputView } from '../../model/job-resources';
import { JobStatusChip } from '../job-status-chip';

@Component({
  selector: 'tf-job-card-resources',
  imports: [BytesPipe, JobStatusChip, MatIcon, MatIconButton],
  host: { class: 'tf-job-resources' },
  template: `
    @if (inputs().length > 0) {
      <section class="tf-job-resources__block" [attr.aria-labelledby]="labelId() + '-inputs'">
        <h2
          [id]="labelId() + '-inputs'"
          class="tf-job-resources__title"
          i18n="@@jobResources.inputs"
        >
          Входы
        </h2>
        <ul class="tf-job-resources__list">
          @for (input of inputs(); track input.path) {
            <li
              class="tf-job-resources__item"
              [class.tf-job-resources__item--missing]="input.resource === null"
            >
              <span class="tf-job-resources__path tf-mono" [title]="input.path">{{
                input.path
              }}</span>
              @if (input.parent; as parent) {
                <span class="tf-job-resources__source tf-job-resources__source--parent">
                  <span class="tf-mono">{{ parent.key }}</span> · {{ parent.output }}
                </span>
                @if (parent.status; as status) {
                  <tf-job-status-chip [status]="status" />
                }
              } @else if (input.resource; as resource) {
                <span class="tf-job-resources__source tf-job-resources__source--upload">{{
                  resource.name
                }}</span>
              }
              @if (input.resource; as resource) {
                <span class="tf-job-resources__size">{{ resource.size | tfBytes }}</span>
                @if (resource.status === 'ready') {
                  <a
                    matIconButton
                    class="tf-job-resources__download"
                    [href]="contentUrl(resource.id)"
                    download
                    i18n-aria-label="@@jobResources.downloadInput"
                    aria-label="Скачать вход"
                    ><mat-icon svgIcon="tf:download"
                  /></a>
                }
              } @else {
                <span class="tf-job-resources__note" i18n="@@jobResources.noOutput"
                  >родитель не оставил этот выход</span
                >
              }
            </li>
          }
        </ul>
      </section>
    }
    @if (outputs().length > 0) {
      <section class="tf-job-resources__block" [attr.aria-labelledby]="labelId() + '-outputs'">
        <h2
          [id]="labelId() + '-outputs'"
          class="tf-job-resources__title"
          i18n="@@jobResources.outputs"
        >
          Выходы
        </h2>
        <ul class="tf-job-resources__list">
          @for (output of outputs(); track output.name) {
            <li
              class="tf-job-resources__item"
              [class]="'tf-job-resources__item--' + (output.resource?.status ?? 'none')"
            >
              <span class="tf-job-resources__name">{{ output.name }}</span>
              <span class="tf-job-resources__path tf-mono" [title]="output.path">{{
                output.path
              }}</span>
              @if (output.resource; as resource) {
                @switch (resource.status) {
                  @case ('ready') {
                    <span class="tf-job-resources__size">{{ resource.size | tfBytes }}</span>
                    <a
                      matIconButton
                      class="tf-job-resources__download"
                      [href]="contentUrl(resource.id)"
                      download
                      i18n-aria-label="@@jobResources.downloadOutput"
                      aria-label="Скачать выход"
                      ><mat-icon svgIcon="tf:download"
                    /></a>
                  }
                  @case ('pending') {
                    <span class="tf-job-resources__note" i18n="@@jobResources.pending"
                      >ещё не загружен</span
                    >
                  }
                  @case ('failed') {
                    <span
                      class="tf-job-resources__note tf-job-resources__note--failed"
                      i18n="@@jobResources.failed"
                      >не загрузился</span
                    >
                  }
                }
              } @else if (attempted()) {
                <span
                  class="tf-job-resources__note tf-job-resources__note--not-left"
                  i18n="@@jobResources.notLeft"
                  >попытка не оставила этот выход</span
                >
              } @else {
                <span
                  class="tf-job-resources__note tf-job-resources__note--no-attempt"
                  i18n="@@jobResources.none"
                  >попытки ещё не было</span
                >
              }
            </li>
          }
        </ul>
      </section>
    }
  `,
  styles: `
    :host {
      display: contents;
    }

    .tf-job-resources__title {
      margin: 0 0 0.5rem;
      font: var(--mat-sys-title-medium);
    }

    .tf-job-resources__list {
      display: grid;
      gap: 0.25rem;
      margin: 0;
      padding: 0;
      list-style: none;
    }

    .tf-job-resources__item {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: 0.5rem 0.75rem;
      min-height: 2.5rem;
    }

    .tf-job-resources__path {
      overflow: hidden;
      max-width: 100%;
      white-space: nowrap;
      text-overflow: ellipsis;
    }

    .tf-job-resources__name {
      font: var(--mat-sys-label-large);
    }

    .tf-job-resources__size {
      font-variant-numeric: tabular-nums;
      color: var(--mat-sys-on-surface-variant);
    }

    .tf-job-resources__source,
    .tf-job-resources__note {
      color: var(--mat-sys-on-surface-variant);
    }

    .tf-job-resources__note--failed {
      color: var(--mat-sys-error);
    }
  `,
})
export class JobCardResources {
  readonly inputs = input.required<readonly JobInputView[]>();
  readonly outputs = input.required<readonly JobOutputView[]>();
  readonly labelId = input.required<string>();
  readonly attempted = input(false);

  protected readonly contentUrl = inject(RESOURCE_CONTENT_URL);
}
