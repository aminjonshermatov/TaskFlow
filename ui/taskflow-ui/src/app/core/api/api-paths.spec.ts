import { fillPath, pathPattern } from './api-paths';

describe('fillPath', () => {
  it('substitutes and encodes path parameters', () => {
    expect(fillPath('/api/jobs/{jobId}/logs', { jobId: 'a b/c' })).toBe('/api/jobs/a%20b%2Fc/logs');
  });

  it('fails on a missing parameter', () => {
    expect(() => fillPath('/api/jobs/{jobId}', {})).toThrow(/jobId/);
  });
});

describe('pathPattern', () => {
  const pattern = pathPattern('/api/jobs/{jobId}/cancel');

  it.each(['/api/jobs/0194/cancel', 'http://gateway:8080/api/jobs/0194/cancel'])(
    'matches %s',
    (url) => {
      expect(pattern.test(url)).toBe(true);
    },
  );

  it.each(['/api/jobs/0194/cancel/x', '/api/jobs/a/b/cancel', '/api/jobs/0194'])(
    'does not match %s',
    (url) => {
      expect(pattern.test(url)).toBe(false);
    },
  );
});
