import { AppConfigError, loadAppConfig, parseAppConfig } from './app-config';

describe('parseAppConfig', () => {
  it('accepts a config and drops trailing slashes from the API base URL', () => {
    expect(parseAppConfig({ apiBaseUrl: '/api//' })).toEqual({ apiBaseUrl: '/api' });
  });

  it.each([null, 'config', 42, []])('rejects %j as not an object with apiBaseUrl', (raw) => {
    expect(() => parseAppConfig(raw)).toThrow(AppConfigError);
  });

  it.each([{}, { apiBaseUrl: '' }, { apiBaseUrl: '   ' }, { apiBaseUrl: 8080 }])(
    'rejects %j as a missing or empty apiBaseUrl',
    (raw) => {
      expect(() => parseAppConfig(raw)).toThrow(/apiBaseUrl/);
    },
  );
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
