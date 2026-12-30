import { Injectable, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Api } from '@core/api/generated/api';
import { listWorkers } from '@core/api/generated/fn/workers/list-workers';
import { BACKGROUND_REQUEST } from '@core/http/request-options';
import { EMPTY, Subject, catchError, exhaustMap } from 'rxjs';
import { type WorkerLimits, sameLimits, summarizeLimits } from '../model/worker-limits';

@Injectable({ providedIn: 'root' })
export class WorkerLimitsSource {
  private readonly api = inject(Api);
  private readonly refreshes = new Subject<void>();
  private readonly current = signal<WorkerLimits | null>(null, { equal: sameLimits });

  readonly limits = this.current.asReadonly();

  constructor() {
    this.refreshes
      .pipe(
        exhaustMap(() =>
          this.api.invoke(listWorkers, undefined, BACKGROUND_REQUEST).pipe(catchError(() => EMPTY)),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((workers) => {
        this.current.set(summarizeLimits(workers));
      });
  }

  refresh(): void {
    this.refreshes.next();
  }
}
