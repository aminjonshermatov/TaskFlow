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

export function baseName(path: string): string {
  return path.slice(path.lastIndexOf('/') + 1);
}

export function under(directory: string, file: string): string {
  return `${directory}/${file}`;
}

export function firstFileConflict(paths: readonly string[]): string | null {
  const seen = new Set<string>();
  for (const path of paths) {
    if (seen.has(path)) {
      return path;
    }
    seen.add(path);
  }
  for (const path of paths) {
    for (let slash = path.indexOf('/'); slash > 0; slash = path.indexOf('/', slash + 1)) {
      const parent = path.slice(0, slash);
      if (seen.has(parent)) {
        return parent;
      }
    }
  }
  return null;
}
