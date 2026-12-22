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

  const text = (fixture: { nativeElement: HTMLElement }): string =>
    fixture.nativeElement.textContent.replace(/\s+/g, ' ').trim();

  it('describes a single immediate attempt', () => {
    expect(text(render(terms()))).toBe(
      'Запустится сразу · одна попытка, без ретраев · таймаут 60 с',
    );
  });

  it('describes retries with a plural form', () => {
    const fixture = render(
      terms({ retry: { maxAttempts: 3, retryOn: ['lost', 'failed'], backoffSeconds: 10 } }),
    );

    expect(text(fixture)).toContain('до 3 попыток при lost, failed, пауза 10 с');
  });

  it('shows the start time until it passes', () => {
    const fixture = render(terms({ startAt: '2027-01-15T10:00:05Z' }));
    expect(text(fixture)).not.toContain('сразу');

    now$.next(NOW + 5_000);
    fixture.detectChanges();

    expect(text(fixture)).toContain('Запустится сразу');
  });
});
