export const RESOURCE_PATH_MAX_LENGTH = 255;
export const OUTPUT_NAME_PATTERN = /^[a-z0-9_-]{1,64}$/;
export const MAX_INPUTS = 16;
export const MAX_OUTPUTS = 8;
export const DEFAULT_INPUT_DIRECTORY = 'inputs';

export type PathProblem = 'empty' | 'tooLong' | 'notRelative' | 'badSegment';

export function pathProblem(path: string): PathProblem | null {
  if (path === '') {
    return 'empty';
  }
  if (path.length > RESOURCE_PATH_MAX_LENGTH) {
    return 'tooLong';
  }
  if (path.startsWith('/') || path.includes('\\') || /\p{Cc}/u.test(path)) {
    return 'notRelative';
  }
  if (path.split('/').some((segment) => segment === '' || segment === '.' || segment === '..')) {
    return 'badSegment';
  }
  return null;
}

export function pathsOverlap(a: string, b: string): boolean {
  return a === b || a.startsWith(`${b}/`) || b.startsWith(`${a}/`);
}

export function defaultInputPath(resourceName: string): string {
  return `${DEFAULT_INPUT_DIRECTORY}/${resourceName}`;
}
