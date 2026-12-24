export type RequestResult =
  | { readonly kind: 'response'; readonly status: number }
  | { readonly kind: 'error'; readonly status: number; readonly errorType: string }
  | { readonly kind: 'canceled' };

export interface RequestSpan {
  readonly headers: Readonly<Record<string, string>>;
  end(result: RequestResult): void;
}

export interface RequestTracer {
  start(method: string, url: string): RequestSpan | null;
}
