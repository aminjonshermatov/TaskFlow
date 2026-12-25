import { Location } from '@angular/common';
import { Component, computed, inject, input } from '@angular/core';
import { MatAnchor, MatIconButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { Router, RouterLink } from '@angular/router';
import { titleFromPage } from '@core/routing/app-title-strategy';
import { JobsStore } from '@entities/job/data/jobs.store';
import { shortJobId } from '@entities/job/model/job';
import { JobCard } from '@entities/job/ui/job-card/job-card';

export const TAB_TITLE_MAX = 40;

const GRAPHEMES = new Intl.Segmenter(undefined, { granularity: 'grapheme' });

export function graphemes(text: string): string[] {
  return Array.from(GRAPHEMES.segment(text), ({ segment }) => segment);
}

export function tabTitle(command: string, id: string): string {
  const line = command
    .split('\n')
    .map((part) => part.trim())
    .find((part) => part !== '');
  if (line === undefined) {
    return shortJobId(id);
  }
  const chars = graphemes(line);
  return chars.length > TAB_TITLE_MAX ? `${chars.slice(0, TAB_TITLE_MAX - 1).join('')}…` : line;
}

@Component({
  selector: 'tf-job-details-page',
  imports: [JobCard, MatAnchor, MatIcon, MatIconButton, RouterLink],
  template: `
    <div class="tf-job-details__header">
      <button
        matIconButton
        type="button"
        i18n-aria-label="@@jobDetails.back"
        aria-label="Назад к списку"
        (click)="back()"
      >
        <mat-icon svgIcon="tf:arrow_back" />
      </button>
      @if (name(); as name) {
        <h1 class="tf-page-title tf-job-details__name" [title]="name">{{ name }}</h1>
      } @else {
        <h1 class="tf-page-title" i18n="@@jobDetails.title">Job</h1>
      }
      <span class="tf-job-details__spacer"></span>
      <a
        matButton
        class="tf-job-details__clone"
        routerLink="/jobs/new"
        [queryParams]="{ from: id() }"
      >
        <mat-icon svgIcon="tf:control_point_duplicate" />
        <span i18n="@@jobDetails.clone">Клонировать</span>
      </a>
    </div>
    <tf-job-card [jobId]="id()" />
  `,
  styles: `
    .tf-job-details__header {
      display: flex;
      align-items: center;
      gap: 0.5rem;
      margin-bottom: 1rem;
    }

    .tf-job-details__spacer {
      flex: 1 1 auto;
    }

    .tf-job-details__header .tf-page-title {
      margin: 0;
    }

    .tf-job-details__name {
      overflow: hidden;
      white-space: nowrap;
      text-overflow: ellipsis;
    }
  `,
})
export default class JobDetailsPage {
  readonly id = input.required<string>();

  private readonly router = inject(Router);
  private readonly location = inject(Location);
  private readonly jobs = inject(JobsStore);
  protected readonly name = computed(() => this.jobs.entityMap()[this.id()]?.name ?? null);

  constructor() {
    titleFromPage(() => {
      const job = this.jobs.entityMap()[this.id()];
      return job === undefined ? null : tabTitle(job.name ?? job.command, job.id);
    });
  }

  protected back(): void {
    if (this.router.lastSuccessfulNavigation()?.previousNavigation) {
      this.location.back();
    } else {
      void this.router.navigate(['/jobs']);
    }
  }
}
