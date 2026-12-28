import { DOCUMENT, Injectable, inject } from '@angular/core';
import type { ELK, ElkNode } from 'elkjs/lib/elk-api';
import { type RunLayout, fromElk } from '../model/run-layout';

export const ELK_WORKER_PATH = 'elk/elk-worker.min.js';

@Injectable({
  providedIn: 'root',
  useFactory: () => new ElkRunLayoutEngine(inject(DOCUMENT).baseURI),
})
export abstract class RunLayoutEngine {
  abstract layout(graph: ElkNode): Promise<RunLayout>;
}

export class ElkRunLayoutEngine extends RunLayoutEngine {
  private elk: Promise<ELK> | undefined;

  constructor(private readonly baseUri: string) {
    super();
  }

  async layout(graph: ElkNode): Promise<RunLayout> {
    this.elk ??= import('elkjs/lib/elk-api.js').then(
      ({ default: Elk }) => new Elk({ workerUrl: new URL(ELK_WORKER_PATH, this.baseUri).href }),
      (error: unknown) => {
        this.elk = undefined;
        throw error;
      },
    );
    return fromElk(await (await this.elk).layout(graph));
  }
}
