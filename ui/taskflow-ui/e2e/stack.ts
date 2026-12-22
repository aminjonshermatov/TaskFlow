import { execFileSync } from 'node:child_process';
import { resolve } from 'node:path';

export const API_URL = process.env['E2E_API_URL'] ?? 'http://localhost:8080';
export const EXPECTED_WORKERS = 3;

const REPO_ROOT = resolve(__dirname, '../../..');

export async function liveWorkers(): Promise<number> {
  const response = await fetch(`${API_URL}/api/workers`);
  if (!response.ok) {
    throw new Error(`GET /api/workers answered ${String(response.status)}`);
  }
  return ((await response.json()) as unknown[]).length;
}

export function workerContainers(): string[] {
  return execFileSync('docker', ['compose', '--profile', 'full', 'ps', '-q', 'worker'], {
    cwd: REPO_ROOT,
    encoding: 'utf8',
  })
    .split('\n')
    .filter((id) => id !== '');
}

export function docker(...args: string[]): void {
  execFileSync('docker', args, { cwd: REPO_ROOT, stdio: 'ignore' });
}

export function pausedWorkers(): string[] {
  return execFileSync(
    'docker',
    ['compose', '--profile', 'full', 'ps', '-q', '--status', 'paused', 'worker'],
    { cwd: REPO_ROOT, encoding: 'utf8' },
  )
    .split('\n')
    .filter((id) => id !== '');
}

export function unpauseWorkers(): void {
  for (const id of pausedWorkers()) {
    docker('unpause', id);
  }
}
