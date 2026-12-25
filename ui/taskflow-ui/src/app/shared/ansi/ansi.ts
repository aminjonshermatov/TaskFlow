export interface AnsiSegment {
  readonly text: string;
  readonly className: string;
  readonly style: string | null;
}

type Color = { readonly index: number } | { readonly rgb: string };

interface Pen {
  fg: Color | null;
  bg: Color | null;
  bold: boolean;
  dim: boolean;
  italic: boolean;
  underline: boolean;
  inverse: boolean;
}

// CSI (ESC [ params intermediates final), OSC (ESC ] ... BEL or ESC \) and two-byte escapes.
// eslint-disable-next-line no-control-regex -- matching ESC and BEL is the point of this pattern
const ESCAPES = /\x1b(?:\[([0-?]*)[ -/]*([@-~])|\][^\x07\x1b]*(?:\x07|\x1b\\)?|[@-Z\\-_])/g;

export function hasEscapes(text: string): boolean {
  return text.includes('\x1b');
}

export function stripAnsi(text: string): string {
  return hasEscapes(text) ? text.replace(ESCAPES, '') : text;
}

function blankPen(): Pen {
  return {
    fg: null,
    bg: null,
    bold: false,
    dim: false,
    italic: false,
    underline: false,
    inverse: false,
  };
}

function cubeColor(index: number): string {
  if (index >= 232) {
    const level = 8 + (index - 232) * 10;
    return `rgb(${String(level)}, ${String(level)}, ${String(level)})`;
  }
  const value = index - 16;
  const channel = (n: number): number => (n === 0 ? 0 : 55 + n * 40);
  return `rgb(${String(channel(Math.floor(value / 36)))}, ${String(channel(Math.floor(value / 6) % 6))}, ${String(channel(value % 6))})`;
}

function extendedColor(params: readonly number[], at: number): [Color | null, number] {
  const mode = params[at + 1];
  if (mode === 5) {
    const index = params[at + 2];
    if (index === undefined || index < 0 || index > 255) {
      return [null, at + 2];
    }
    return [index < 16 ? { index } : { rgb: cubeColor(index) }, at + 2];
  }
  if (mode === 2) {
    const [r, g, b] = [params[at + 2], params[at + 3], params[at + 4]];
    if ([r, g, b].some((c) => c === undefined || c < 0 || c > 255)) {
      return [null, at + 4];
    }
    return [{ rgb: `rgb(${String(r)}, ${String(g)}, ${String(b)})` }, at + 4];
  }
  return [null, at + 1];
}

function applySgr(pen: Pen, raw: string): void {
  const params =
    raw === '' ? [0] : raw.split(/[;:]/).map((part) => (part === '' ? 0 : Number(part)));
  for (let i = 0; i < params.length; i++) {
    const code = params[i] ?? 0;
    if (code === 0) {
      Object.assign(pen, blankPen());
    } else if (code === 1) {
      pen.bold = true;
    } else if (code === 2) {
      pen.dim = true;
    } else if (code === 3) {
      pen.italic = true;
    } else if (code === 4) {
      pen.underline = true;
    } else if (code === 7) {
      pen.inverse = true;
    } else if (code === 22) {
      pen.bold = false;
      pen.dim = false;
    } else if (code === 23) {
      pen.italic = false;
    } else if (code === 24) {
      pen.underline = false;
    } else if (code === 27) {
      pen.inverse = false;
    } else if (code >= 30 && code <= 37) {
      pen.fg = { index: code - 30 };
    } else if (code === 38) {
      [pen.fg, i] = extendedColor(params, i);
    } else if (code === 39) {
      pen.fg = null;
    } else if (code >= 40 && code <= 47) {
      pen.bg = { index: code - 40 };
    } else if (code === 48) {
      [pen.bg, i] = extendedColor(params, i);
    } else if (code === 49) {
      pen.bg = null;
    } else if (code >= 90 && code <= 97) {
      pen.fg = { index: code - 90 + 8 };
    } else if (code >= 100 && code <= 107) {
      pen.bg = { index: code - 100 + 8 };
    }
  }
}

function colorValue(color: Color | null, fallback: string): string | null {
  if (color === null) {
    return null;
  }
  return 'index' in color ? `var(--tf-ansi-${String(color.index)}, ${fallback})` : color.rgb;
}

function segment(text: string, pen: Pen): AnsiSegment {
  const classes: string[] = [];
  if (pen.bold) {
    classes.push('tf-ansi--bold');
  }
  if (pen.dim) {
    classes.push('tf-ansi--dim');
  }
  if (pen.italic) {
    classes.push('tf-ansi--italic');
  }
  if (pen.underline) {
    classes.push('tf-ansi--underline');
  }
  let fg = colorValue(pen.fg, 'currentColor');
  let bg = colorValue(pen.bg, 'transparent');
  if (pen.inverse) {
    [fg, bg] = [bg ?? 'var(--tf-log-background)', fg ?? 'var(--tf-log-stdout)'];
  }
  const styles = [fg === null ? '' : `color: ${fg}`, bg === null ? '' : `background-color: ${bg}`]
    .filter((part) => part !== '')
    .join('; ');
  return { text, className: classes.join(' '), style: styles === '' ? null : styles };
}

export function parseAnsi(
  text: string,
  maxChars = Number.POSITIVE_INFINITY,
): readonly AnsiSegment[] {
  const segments: AnsiSegment[] = [];
  const pen = blankPen();
  let visible = 0;
  let last = 0;
  const push = (chunk: string): boolean => {
    if (chunk === '') {
      return true;
    }
    const room = maxChars - visible;
    const kept = chunk.length > room ? `${chunk.slice(0, room)}…` : chunk;
    visible += kept.length;
    const previous = segments.at(-1);
    const next = segment(kept, pen);
    if (previous?.className === next.className && previous.style === next.style) {
      segments[segments.length - 1] = { ...previous, text: previous.text + kept };
    } else {
      segments.push(next);
    }
    return chunk.length <= room;
  };

  for (const match of text.matchAll(ESCAPES)) {
    if (!push(text.slice(last, match.index))) {
      return segments;
    }
    if (match[2] === 'm') {
      applySgr(pen, match[1] ?? '');
    }
    last = match.index + match[0].length;
  }
  push(text.slice(last));
  return segments;
}
