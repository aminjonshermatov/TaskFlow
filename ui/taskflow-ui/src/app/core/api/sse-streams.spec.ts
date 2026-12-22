import openApiDocument from '../../../../../../src/TaskFlow.Coordinator/openapi.json';
import { streamEvents } from './generated/fn/events/stream-events';
import { streamJobLogs } from './generated/fn/jobs/stream-job-logs';
import { EVENT_STREAM, type SseStreamSpec, jobLogStream } from './sse-streams';

const SSE_EVENTS_EXTENSION = 'x-sse-events';
const KEEP_ALIVE_EVENT = 'ping';

interface OpenApiDocument {
  readonly paths: Record<
    string,
    { readonly get?: { readonly responses: Record<string, OpenApiResponse> } }
  >;
}

interface OpenApiResponse {
  readonly content?: Record<string, Record<string, unknown>>;
}

function documentedEvents(pathTemplate: string): string[] {
  const document = openApiDocument as unknown as OpenApiDocument;
  const events = document.paths[pathTemplate]?.get?.responses['200']?.content?.[
    'text/event-stream'
  ]?.[SSE_EVENTS_EXTENSION] as Record<string, string> | undefined;
  if (events === undefined) {
    throw new Error(`${pathTemplate} has no ${SSE_EVENTS_EXTENSION} in openapi.json`);
  }
  return Object.keys(events).filter((event) => event !== KEEP_ALIVE_EVENT);
}

describe('SSE stream specs', () => {
  it.each<[string, SseStreamSpec<unknown>]>([
    [streamEvents.PATH, EVENT_STREAM as SseStreamSpec<unknown>],
    [streamJobLogs.PATH, jobLogStream('0194') as SseStreamSpec<unknown>],
  ])('%s listens to exactly the events the coordinator documents', (path, stream) => {
    expect([...stream.events].sort()).toEqual(documentedEvents(path).sort());
  });

  it('closes the log stream on a documented event', () => {
    const { completeOn } = jobLogStream('0194');

    expect(completeOn).toBeDefined();
    expect(documentedEvents(streamJobLogs.PATH)).toContain(completeOn);
  });
});
