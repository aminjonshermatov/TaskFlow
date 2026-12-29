/// <reference lib="webworker" />

import { createSHA256 } from 'hash-wasm';
import { tarParts } from '../model/tar';
import { PROGRESS_STEP_BYTES, type PrepareMessage, type PrepareSource } from './prepare-protocol';

function post(message: PrepareMessage): void {
  postMessage(message);
}

async function prepare(source: PrepareSource): Promise<void> {
  const blob =
    source.kind === 'file'
      ? source.file
      : new Blob(
          tarParts(
            source.files.map(({ path, file }) => ({
              path,
              data: file,
              mtimeMs: file.lastModified,
            })),
          ),
          { type: 'application/x-tar' },
        );
  const hasher = await createSHA256();
  hasher.init();
  const reader = blob.stream().getReader();
  let hashed = 0;
  let reported = 0;
  post({ type: 'progress', hashed, total: blob.size });
  for (;;) {
    const { done, value } = await reader.read();
    if (done) {
      break;
    }
    hasher.update(value);
    hashed += value.byteLength;
    if (hashed - reported >= PROGRESS_STEP_BYTES) {
      reported = hashed;
      post({ type: 'progress', hashed, total: blob.size });
    }
  }
  post({ type: 'done', blob, sha256: hasher.digest('hex') });
}

addEventListener('message', ({ data }: MessageEvent<PrepareSource>) => {
  prepare(data).catch((error: unknown) => {
    post({ type: 'error', message: error instanceof Error ? error.message : String(error) });
  });
});
