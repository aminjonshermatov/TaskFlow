import type { Resource } from '../model/resource';

export function resource(id: string, overrides: Partial<Resource> = {}): Resource {
  return {
    id,
    name: `${id}.bin`,
    fileCount: 1,
    files: null,
    status: 'ready',
    size: 1024,
    sha256: 'a'.repeat(64),
    createdBy: { kind: 'user', jobId: null, attempt: null, output: null },
    createdAt: '2026-12-29T10:00:00Z',
    expiresAt: '2027-01-05T10:00:00Z',
    ...overrides,
  };
}
