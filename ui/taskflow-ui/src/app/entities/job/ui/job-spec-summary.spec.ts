import { LOCALE_ID } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Clock } from '@core/time/clock';
import { BehaviorSubject } from 'rxjs';
import type { JobSpecTerms } from '../model/job-spec';
import { JobSpecSummary } from './job-spec-summary';

const NOW = Date.parse('2027-01-15T10:00:00Z');

function terms(overrides: Partial<JobSpecTerms> = {}): JobSpecTerms {
  return {
    startAt: null,
    timeoutSeconds: 60,
    retry: { maxAttempts: 1, retryOn: [], backoffSeconds: 0 },
    ...overrides,
  };
}

describe('JobSpecSummary', () => {
  let now$: BehaviorSubject<number>;

  beforeEach(() => {
    now$ = new BehaviorSubject(NOW);
    TestBed.configureTestingModule({ providers: [{ provide: Clock, useValue: { now$ } }] });
  });

  function render(value: JobSpecTerms) {
    const fixture = TestBed.createComponent(JobSpecSummary);
    fixture.componentRef.setInput('terms', value);
    fixture.detectChanges();
    return fixture;
  }

  const has = (fixture: { nativeElement: HTMLElement }, selector: string): boolean =>
    fixture.nativeElement.querySelector(selector) !== null;
  const textOf = (fixture: { nativeElement: HTMLElement }, selector: string): string =>
    fixture.nativeElement.querySelector(selector)?.textContent.replace(/\s+/g, ' ').trim() ?? '';

  it('describes a single immediate attempt', () => {
    const fixture = render(terms());

    expect(has(fixture, '.tf-job-spec-summary__now')).toBe(true);
    expect(has(fixture, '.tf-job-retry-policy__once')).toBe(true);
    expect(textOf(fixture, '.tf-job-spec-summary__timeout')).toContain('60');
  });

  it('describes retries with their count, reasons and pause', () => {
    const fixture = render(
      terms({ retry: { maxAttempts: 3, retryOn: ['lost', 'failed'], backoffSeconds: 10 } }),
    );
    const retries = textOf(fixture, '.tf-job-retry-policy__retries');

    expect(retries).toContain('3');
    expect(retries).toContain('lost, failed');
    expect(retries).toContain('10');
  });

  it('shows the start time until it passes', () => {
    const fixture = render(terms({ startAt: '2027-01-15T10:00:05Z' }));
    expect(has(fixture, '.tf-job-spec-summary__at')).toBe(true);

    now$.next(NOW + 5_000);
    fixture.detectChanges();

    expect(has(fixture, '.tf-job-spec-summary__now')).toBe(true);
  });

  it('formats numbers for the locale', () => {
    const fixture = render(
      terms({
        timeoutSeconds: 86_400,
        retry: { maxAttempts: 3, retryOn: ['lost'], backoffSeconds: 3_600 },
      }),
    );

    const intl = new Intl.NumberFormat(TestBed.inject(LOCALE_ID));
    const format = { format: (value: number) => intl.format(value).replace(/\s+/g, ' ') };
    expect(textOf(fixture, '.tf-job-spec-summary__timeout')).toContain(format.format(86_400));
    expect(textOf(fixture, '.tf-job-spec-summary__timeout')).not.toContain('86400');
    expect(textOf(fixture, '.tf-job-retry-policy__retries')).toContain(format.format(3_600));
  });
});
