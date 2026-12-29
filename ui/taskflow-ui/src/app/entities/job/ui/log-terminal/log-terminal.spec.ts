import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideApi } from '@core/api/provide-api';
import { APP_CONFIG } from '@core/config/app-config';
import { SseClient } from '@core/sse/sse-client';
import { NEVER } from 'rxjs';
import { LogTerminal } from './log-terminal';

describe('LogTerminal', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideApi(),
        {
          provide: APP_CONFIG,
          useValue: { apiBaseUrl: '', httpRetryDelaysMs: [], workersPollIntervalMs: 5_000 },
        },
        { provide: SseClient, useValue: { connect: () => NEVER } },
      ],
    });
  });

  it('links attempt tabs to one tab panel and selects the newest attempt', async () => {
    const fixture = TestBed.createComponent(LogTerminal);
    fixture.componentRef.setInput('jobId', '0194f3a2-0000-7000-8000-0000000000f1');
    fixture.componentRef.setInput('currentAttempt', 2);
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    const tabs = [...element.querySelectorAll<HTMLElement>('[role="tab"]')];
    const panel = element.querySelector<HTMLElement>('[role="tabpanel"]');
    const selected = tabs.find((tab) => tab.getAttribute('aria-selected') === 'true');

    expect(tabs).toHaveLength(2);
    expect(tabs.indexOf(selected ?? tabs[0] ?? document.body)).toBe(1);
    expect(tabs.every((tab) => tab.getAttribute('aria-controls') === panel?.id)).toBe(true);
    expect(panel?.getAttribute('aria-labelledby')).toBe(selected?.id);
  });

  it('selects the newest attempt again after switching to another job with as many attempts', async () => {
    const fixture = TestBed.createComponent(LogTerminal);
    fixture.componentRef.setInput('jobId', '0194f3a2-0000-7000-8000-0000000000f1');
    fixture.componentRef.setInput('currentAttempt', 1);
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;
    const selected = () =>
      [...element.querySelectorAll<HTMLElement>('[role="tab"]')].map(
        (tab) => tab.getAttribute('aria-selected') === 'true',
      );
    expect(selected()).toEqual([true]);

    fixture.componentRef.setInput('jobId', '0194f3a2-0000-7000-8000-0000000000f2');
    await fixture.whenStable();

    expect(selected()).toEqual([true]);
  });
});
