import { Subject } from 'rxjs';
import { bufferPerFrame } from './buffer-per-frame';

describe('bufferPerFrame', () => {
  let frames: (() => void)[];
  const schedule = (callback: () => void): (() => void) => {
    frames.push(callback);
    return () => {
      frames = frames.filter((frame) => frame !== callback);
    };
  };

  beforeEach(() => {
    frames = [];
  });

  it('flushes after the wait limit when no frame comes, as in a hidden tab', () => {
    vi.useFakeTimers();
    const source = new Subject<number>();
    const batches: number[][] = [];
    source.pipe(bufferPerFrame(schedule, 1_000)).subscribe((batch) => batches.push(batch));

    source.next(1);
    vi.advanceTimersByTime(999);
    expect(batches).toEqual([]);
    vi.advanceTimersByTime(1);

    expect(batches).toEqual([[1]]);
    expect(frames).toHaveLength(0);
    vi.useRealTimers();
  });

  it('emits what arrived during a frame as one array and schedules no frame while idle', () => {
    const source = new Subject<number>();
    const batches: number[][] = [];
    source.pipe(bufferPerFrame(schedule)).subscribe((batch) => batches.push(batch));

    expect(frames).toHaveLength(0);
    source.next(1);
    source.next(2);
    expect(frames).toHaveLength(1);
    frames.shift()?.();
    source.next(3);
    frames.shift()?.();

    expect(batches).toEqual([[1, 2], [3]]);
  });

  it('flushes on complete and cancels the pending frame on unsubscribe', () => {
    const source = new Subject<number>();
    const batches: number[][] = [];
    let completed = false;
    source.pipe(bufferPerFrame(schedule)).subscribe({
      next: (batch) => batches.push(batch),
      complete: () => (completed = true),
    });

    source.next(1);
    source.complete();
    expect(batches).toEqual([[1]]);
    expect(completed).toBe(true);
    expect(frames).toHaveLength(0);

    const other = new Subject<number>();
    const subscription = other.pipe(bufferPerFrame(schedule)).subscribe();
    other.next(1);
    subscription.unsubscribe();
    expect(frames).toHaveLength(0);
  });
});
