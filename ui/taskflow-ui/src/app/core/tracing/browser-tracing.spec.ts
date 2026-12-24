import { TestBed } from '@angular/core/testing';
import type { AppConfig } from '@core/config/app-config';
import { BrowserTracing } from './browser-tracing';

const CONFIG: AppConfig = { apiBaseUrl: '', httpRetryDelaysMs: [], workersPollIntervalMs: 5_000 };

describe('BrowserTracing', () => {
  it('stays without a tracer when tracing is off', async () => {
    const tracing = TestBed.inject(BrowserTracing);

    await tracing.load(CONFIG, 'http://localhost:8080');

    expect(tracing.tracer).toBeNull();
  });

  it('loads the tracer chunk when tracing is on', async () => {
    const tracing = TestBed.inject(BrowserTracing);

    await tracing.load(
      { ...CONFIG, tracing: { endpoint: '/otlp/v1/traces', sampleRatio: 1 } },
      'http://localhost:8080',
    );

    expect(tracing.tracer?.start('GET', '/api/jobs')?.headers['traceparent']).toMatch(/^00-/);
  });
});
