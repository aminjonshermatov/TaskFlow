import { AppConfigError, loadAppConfig, parseAppConfig } from './app-config';

describe('parseAppConfig', () => {
  it.each([
    ['', ''],
    ['/', ''],
    ['/api//', '/api'],
    ['  http://gateway:8080/  ', 'http://gateway:8080'],
    ['https://taskflow.example', 'https://taskflow.example'],
  ])('normalizes apiBaseUrl %j to %j', (apiBaseUrl, expected) => {
    expect(parseAppConfig({ apiBaseUrl })).toEqual({ apiBaseUrl: expected });
  });

  it.each([null, 'config', 42, []])('rejects %j as not a JSON object', (raw) => {
    expect(() => parseAppConfig(raw)).toThrow(AppConfigError);
  });

  it.each([
    {},
    { apiBaseUrl: 8080 },
    { apiBaseUrl: 'api' },
    { apiBaseUrl: '//cdn.example' },
    { apiBaseUrl: 'ftp://host' },
  ])('rejects %j as an invalid apiBaseUrl', (raw) => {
    expect(() => parseAppConfig(raw)).toThrow(/apiBaseUrl/);
  });
});

describe('loadAppConfig', () => {
  it('fetches the file without the HTTP cache and parses it', async () => {
    const fetchFn = vi.fn<typeof fetch>(() =>
      Promise.resolve(new Response(JSON.stringify({ apiBaseUrl: 'http://gateway/api' }))),
    );

    await expect(loadAppConfig('config.json', fetchFn)).resolves.toEqual({
      apiBaseUrl: 'http://gateway/api',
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
