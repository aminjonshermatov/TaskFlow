export interface WindowRect {
  readonly x: number;
  readonly y: number;
  readonly width: number;
  readonly height: number;
}

export interface WindowArea {
  readonly width: number;
  readonly height: number;
}

export const RESIZE_EDGES = ['n', 's', 'e', 'w', 'ne', 'nw', 'se', 'sw'] as const;
export type ResizeEdge = (typeof RESIZE_EDGES)[number];

export const MIN_WINDOW: WindowArea = { width: 360, height: 220 };
export const DEFAULT_WINDOW: WindowArea = { width: 800, height: 480 };
export const WINDOW_MARGIN = 24;
export const CASCADE_STEP = 32;

function clamp(value: number, min: number, max: number): number {
  return Math.max(min, Math.min(value, Math.max(min, max)));
}

export function fitRect(rect: WindowRect, area: WindowArea): WindowRect {
  const width = Math.min(Math.max(rect.width, MIN_WINDOW.width), area.width);
  const height = Math.min(Math.max(rect.height, MIN_WINDOW.height), area.height);
  return {
    x: clamp(rect.x, 0, area.width - width),
    y: clamp(rect.y, 0, area.height - height),
    width,
    height,
  };
}

export function moveRect(rect: WindowRect, dx: number, dy: number, area: WindowArea): WindowRect {
  return fitRect({ ...rect, x: rect.x + dx, y: rect.y + dy }, area);
}

export function resizeRect(
  rect: WindowRect,
  edge: ResizeEdge,
  dx: number,
  dy: number,
  area: WindowArea,
): WindowRect {
  let left = rect.x;
  let top = rect.y;
  let right = rect.x + rect.width;
  let bottom = rect.y + rect.height;
  if (edge.includes('w')) {
    left = clamp(left + dx, 0, right - MIN_WINDOW.width);
  }
  if (edge.includes('e')) {
    right = clamp(right + dx, left + MIN_WINDOW.width, area.width);
  }
  if (edge.includes('n')) {
    top = clamp(top + dy, 0, bottom - MIN_WINDOW.height);
  }
  if (edge.includes('s')) {
    bottom = clamp(bottom + dy, top + MIN_WINDOW.height, area.height);
  }
  return fitRect({ x: left, y: top, width: right - left, height: bottom - top }, area);
}

export function defaultRect(area: WindowArea): WindowRect {
  return fitRect(
    {
      ...DEFAULT_WINDOW,
      x: area.width - DEFAULT_WINDOW.width - WINDOW_MARGIN,
      y: area.height - DEFAULT_WINDOW.height - WINDOW_MARGIN,
    },
    area,
  );
}

export function cascadeRect(
  rect: WindowRect,
  taken: readonly WindowRect[],
  area: WindowArea,
): WindowRect {
  let next = fitRect(rect, area);
  for (let step = 1; step <= taken.length; step++) {
    if (!taken.some((other) => other.x === next.x && other.y === next.y)) {
      break;
    }
    const x = next.x - CASCADE_STEP;
    const y = next.y - CASCADE_STEP;
    next = fitRect({ ...next, x: x < 0 ? area.width : x, y: y < 0 ? area.height : y }, area);
  }
  return next;
}

export function parseRect(raw: string | null): WindowRect | null {
  if (raw === null) {
    return null;
  }
  try {
    const { x, y, width, height } = JSON.parse(raw) as Partial<Record<keyof WindowRect, unknown>>;
    return typeof x === 'number' &&
      typeof y === 'number' &&
      typeof width === 'number' &&
      typeof height === 'number'
      ? { x, y, width, height }
      : null;
  } catch {
    return null;
  }
}
