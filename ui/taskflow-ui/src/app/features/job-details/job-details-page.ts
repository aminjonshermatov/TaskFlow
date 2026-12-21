import { Component, input } from '@angular/core';

@Component({
  selector: 'tf-job-details-page',
  template: `
    <h1 class="tf-page-title" i18n="@@jobDetails.title">Job</h1>
    <p class="tf-mono">{{ id() }}</p>
  `,
})
export default class JobDetailsPage {
  readonly id = input.required<string>();
}
