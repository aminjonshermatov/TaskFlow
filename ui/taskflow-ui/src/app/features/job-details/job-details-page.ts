import { Location } from '@angular/common';
import { Component, inject, input } from '@angular/core';
import { MatIconButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { Router } from '@angular/router';
import { titleFromPage } from '@core/routing/app-title-strategy';
import { JobsStore } from '@entities/job/data/jobs.store';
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
    return id.slice(-8);
  }
  const chars = graphemes(line);
  return chars.length > TAB_TITLE_MAX ? `${chars.slice(0, TAB_TITLE_MAX - 1).join('')}…` : line;
}

@Component({
  selector: 'tf-job-details-page',
  imports: [JobCard, MatIcon, MatIconButton],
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
      <h1 class="tf-page-title" i18n="@@jobDetails.title">Job</h1>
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

    .tf-job-details__header .tf-page-title {
      margin: 0;
    }
  `,
})
export default class JobDetailsPage {
  readonly id = input.required<string>();

  private readonly router = inject(Router);
  private readonly location = inject(Location);
  private readonly jobs = inject(JobsStore);

  constructor() {
    titleFromPage(() => {
      const job = this.jobs.entityMap()[this.id()];
      return job === undefined ? null : tabTitle(job.command, job.id);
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
