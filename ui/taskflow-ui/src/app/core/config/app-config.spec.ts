import {
  AppConfigError,
  DEFAULT_HTTP_RETRY_DELAYS_MS,
  DEFAULT_TRACES_ENDPOINT,
  DEFAULT_TRACE_SAMPLE_RATIO,
  DEFAULT_WORKERS_POLL_INTERVAL_MS,
  loadAppConfig,
  parseAppConfig,
} from './app-config';

describe('parseAppConfig', () => {
  it.each([
    ['', ''],
    ['  ', ''],
    ['http://gateway:8080/', 'http://gateway:8080'],
    ['https://taskflow.example', 'https://taskflow.example'],
  ])('normalizes apiBaseUrl %j to %j', (apiBaseUrl, expected) => {
    expect(parseAppConfig({ apiBaseUrl }).apiBaseUrl).toBe(expected);
  });

  it.each([null, 'config', 42, []])('rejects %j as not a JSON object', (raw) => {
    expect(() => parseAppConfig(raw)).toThrow(AppConfigError);
  });

  it.each([
    {},
    { apiBaseUrl: 8080 },
    { apiBaseUrl: '/api' },
    { apiBaseUrl: 'api' },
    { apiBaseUrl: '//cdn.example' },
    { apiBaseUrl: 'ftp://host' },
  ])(
    'rejects %j: apiBaseUrl is the coordinator origin, the paths already start with /api',
    (raw) => {
      expect(() => parseAppConfig(raw)).toThrow(/apiBaseUrl/);
    },
  );

  it('uses the default retry delays when none are configured', () => {
    expect(parseAppConfig({ apiBaseUrl: '' }).httpRetryDelaysMs).toEqual(
      DEFAULT_HTTP_RETRY_DELAYS_MS,
    );
  });

  it('accepts configured retry delays, including none', () => {
    expect(
      parseAppConfig({ apiBaseUrl: '', httpRetryDelaysMs: [250, 500] }).httpRetryDelaysMs,
    ).toEqual([250, 500]);
    expect(parseAppConfig({ apiBaseUrl: '', httpRetryDelaysMs: [] }).httpRetryDelaysMs).toEqual([]);
  });

  it.each([
    [[-1]],
    [[1.5]],
    [['500']],
    [[60_001]],
    [Array.from({ length: 11 }, () => 100)],
    ['500'],
  ])('rejects retry delays %j', (httpRetryDelaysMs) => {
    expect(() => parseAppConfig({ apiBaseUrl: '', httpRetryDelaysMs })).toThrow(
      /httpRetryDelaysMs/,
    );
  });

  it('reads the workers poll interval, 5 s by default', () => {
    expect(parseAppConfig({ apiBaseUrl: '' }).workersPollIntervalMs).toBe(
      DEFAULT_WORKERS_POLL_INTERVAL_MS,
    );
    expect(
      parseAppConfig({ apiBaseUrl: '', workersPollIntervalMs: 2_000 }).workersPollIntervalMs,
    ).toBe(2_000);
  });

  it.each([999, 60_001, 1.5, '5000'])('rejects the poll interval %j', (workersPollIntervalMs) => {
    expect(() => parseAppConfig({ apiBaseUrl: '', workersPollIntervalMs })).toThrow(
      /workersPollIntervalMs/,
    );
  });
});

describe('parseAppConfig tracing', () => {
  it('traces to the gateway endpoint with every root sampled by default', () => {
    expect(parseAppConfig({ apiBaseUrl: '' }).tracing).toEqual({
      endpoint: DEFAULT_TRACES_ENDPOINT,
      sampleRatio: DEFAULT_TRACE_SAMPLE_RATIO,
    });
  });

  it.each(['', '  '])('turns tracing off for the empty endpoint %j', (tracesEndpoint) => {
    expect(parseAppConfig({ apiBaseUrl: '', tracesEndpoint }).tracing).toBeUndefined();
  });

  it.each(['/otlp/v1/traces', 'https://collector.example/v1/traces'])(
    'accepts the endpoint %j',
    (tracesEndpoint) => {
      expect(parseAppConfig({ apiBaseUrl: '', tracesEndpoint }).tracing?.endpoint).toBe(
        tracesEndpoint,
      );
    },
  );

  it.each(['otlp', '//collector.example', 'ftp://collector', 42])(
    'rejects the endpoint %j',
    (tracesEndpoint) => {
      expect(() => parseAppConfig({ apiBaseUrl: '', tracesEndpoint })).toThrow(/tracesEndpoint/);
    },
  );

  it.each([0, 0.25, 1])('accepts the sample ratio %j', (traceSampleRatio) => {
    expect(parseAppConfig({ apiBaseUrl: '', traceSampleRatio }).tracing?.sampleRatio).toBe(
      traceSampleRatio,
    );
  });

  it.each([-0.1, 1.5, Number.NaN, '1'])('rejects the sample ratio %j', (traceSampleRatio) => {
    expect(() => parseAppConfig({ apiBaseUrl: '', traceSampleRatio })).toThrow(/traceSampleRatio/);
  });
});

describe('loadAppConfig', () => {
  it('fetches the file without the HTTP cache and parses it', async () => {
    const fetchFn = vi.fn<typeof fetch>(() =>
      Promise.resolve(new Response(JSON.stringify({ apiBaseUrl: 'http://gateway/' }))),
    );

    await expect(loadAppConfig('config.json', fetchFn)).resolves.toEqual({
      apiBaseUrl: 'http://gateway',
      httpRetryDelaysMs: DEFAULT_HTTP_RETRY_DELAYS_MS,
      workersPollIntervalMs: DEFAULT_WORKERS_POLL_INTERVAL_MS,
      tracing: { endpoint: DEFAULT_TRACES_ENDPOINT, sampleRatio: DEFAULT_TRACE_SAMPLE_RATIO },
    });
    expect(fetchFn).toHaveBeenCalledWith('config.json', { cache: 'no-cache' });
  });

  it('fails with the HTTP status when the file is missing', async () => {
    const fetchFn = vi.fn<typeof fetch>(() =>
      Promise.resolve(new Response('not found', { status: 404 })),
    );

    await expect(loadAppConfig('config.json', fetchFn)).rejects.toThrow(/HTTP 404/);
  });
});
