export interface ResourceFile {
  readonly path: string;
  readonly file: File;
}

export interface PrepareSource {
  readonly name: string;
  readonly files: readonly ResourceFile[];
}

export type PrepareMessage =
  | { readonly type: 'progress'; readonly hashed: number; readonly total: number }
  | { readonly type: 'done'; readonly blob: Blob; readonly sha256: string }
  | { readonly type: 'error'; readonly message: string };

export const PROGRESS_STEP_BYTES = 4 * 1024 * 1024;
