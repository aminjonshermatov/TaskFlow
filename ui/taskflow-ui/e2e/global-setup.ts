import { API_URL, EXPECTED_WORKERS, liveWorkers } from './stack';

const HOW_TO_START = `Start the stack first, from the repository root:
  docker compose --profile full up -d --build --scale worker=${String(EXPECTED_WORKERS)}`;

export default async function globalSetup(): Promise<void> {
  let workers: number;
  try {
    workers = await liveWorkers();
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
