import { API_URL, EXPECTED_WORKERS, liveWorkers, unpauseWorkers } from './stack';

const SETTLE_MS = 30_000;
const POLL_MS = 1_000;

const HOW_TO_START = `Start the stack first, from the repository root:
  docker compose --profile full up -d --build --scale worker=${String(EXPECTED_WORKERS)}`;

async function workersAfterSettling(): Promise<number> {
  const deadline = Date.now() + SETTLE_MS;
  let workers = await liveWorkers();
  while (workers !== EXPECTED_WORKERS && Date.now() < deadline) {
    await new Promise((resolve) => setTimeout(resolve, POLL_MS));
    workers = await liveWorkers();
  }
  return workers;
}

export default async function globalSetup(): Promise<void> {
  unpauseWorkers();
  let workers: number;
  try {
    workers = await workersAfterSettling();
  } catch (error: unknown) {
    throw new Error(`The TaskFlow API is not reachable at ${API_URL}.\n${HOW_TO_START}`, {
      cause: error,
    });
  }
  if (workers !== EXPECTED_WORKERS) {
    throw new Error(
      `Expected ${String(EXPECTED_WORKERS)} live workers, found ${String(workers)}.\n${HOW_TO_START}`,
    );
  }
}
