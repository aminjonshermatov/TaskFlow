import {
  MIN_WINDOW,
  cascadeRect,
  defaultRect,
  fitRect,
  moveRect,
  parseRect,
  resizeRect,
} from './window-geometry';

const AREA = { width: 1280, height: 720 };
const RECT = { x: 100, y: 100, width: 600, height: 400 };

describe('window geometry', () => {
  it('moves the window and stops at the edges of the page', () => {
    expect(moveRect(RECT, 50, -20, AREA)).toEqual({ ...RECT, x: 150, y: 80 });
    expect(moveRect(RECT, -500, -500, AREA)).toEqual({ ...RECT, x: 0, y: 0 });
    expect(moveRect(RECT, 5_000, 5_000, AREA)).toEqual({ ...RECT, x: 680, y: 320 });
  });

  it('resizes from an edge and keeps the opposite one in place', () => {
    expect(resizeRect(RECT, 'se', 50, 30, AREA)).toEqual({ ...RECT, width: 650, height: 430 });
    expect(resizeRect(RECT, 'nw', -50, 30, AREA)).toEqual({
      x: 50,
      y: 130,
      width: 650,
      height: 370,
    });
    expect(resizeRect(RECT, 'e', 50, 999, AREA)).toEqual({ ...RECT, width: 650 });
  });

  it('does not resize below the minimum or beyond the page', () => {
    const smallest = resizeRect(RECT, 'nw', 5_000, 5_000, AREA);
    expect(smallest).toEqual({
      x: RECT.x + RECT.width - MIN_WINDOW.width,
      y: RECT.y + RECT.height - MIN_WINDOW.height,
      ...MIN_WINDOW,
    });
    expect(resizeRect(RECT, 'se', 5_000, 5_000, AREA)).toEqual({
      x: 100,
      y: 100,
      width: 1180,
      height: 620,
    });
  });

  it('fits a window saved on a larger screen into the page', () => {
    expect(fitRect({ x: 3_000, y: 2_000, width: 2_000, height: 1_500 }, AREA)).toEqual({
      x: 0,
      y: 0,
      ...AREA,
    });
    expect(fitRect(RECT, { width: 300, height: 200 })).toEqual({
      x: 0,
      y: 0,
      width: 300,
      height: 200,
    });
  });

  it('shifts a new window that would cover another one exactly', () => {
    const first = defaultRect(AREA);
    const second = cascadeRect(first, [first], AREA);
    const third = cascadeRect(first, [first, second], AREA);

    expect(
      new Set([first, second, third].map(({ x, y }) => `${String(x)}:${String(y)}`)).size,
    ).toBe(3);
  });

  it('ignores a broken saved position', () => {
    expect(parseRect(JSON.stringify(RECT))).toEqual(RECT);
    expect(parseRect(null)).toBeNull();
    expect(parseRect('{')).toBeNull();
    expect(parseRect('null')).toBeNull();
    expect(parseRect('{"x":1,"y":2,"width":"3","height":4}')).toBeNull();
  });
});
