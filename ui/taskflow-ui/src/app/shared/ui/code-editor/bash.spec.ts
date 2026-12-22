import { CompletionContext } from '@codemirror/autocomplete';
import { EditorState } from '@codemirror/state';
import { bash, bashCompletions, bashIndentColumns, declaredVariables, scanLine } from './bash';

function complete(doc: string, explicit = false) {
  const state = EditorState.create({ doc, extensions: [bash()] });
  return bashCompletions(new CompletionContext(state, doc.length, explicit));
}

const labels = (result: ReturnType<typeof complete>): string[] =>
  result?.options.map((option) => option.label) ?? [];

describe('bash support', () => {
  describe('indentation', () => {
    it.each([
      ['if [[ -f x ]]; then', '', 4],
      ['for f in *.log; do', '', 4],
      ['while read -r line; do', '', 4],
      ['case "$1" in', '', 4],
      ['  start)', '', 6],
      ['deploy() {', '', 4],
      ['else', '', 4],
      ['echo hi', '', 0],
      ['if true; then echo; fi', '', 0],
    ])('after %j the next line gets %i columns', (previous, after, expected) => {
      const indent = previous.length - previous.trimStart().length;
      expect(bashIndentColumns(previous, indent, after, 4)).toBe(expected);
    });

    it.each([
      ['    echo inside', 'fi', 0],
      ['    echo inside', 'done', 0],
      ['    echo inside', 'else', 0],
      ['    echo inside', '}', 0],
      ['        ;;', 'esac', 0],
      ['        ;;', 'stop)', 4],
    ])('after %j a line starting with %j goes to %i columns', (previous, after, expected) => {
      const indent = previous.length - previous.trimStart().length;
      expect(bashIndentColumns(previous, indent, after, 4)).toBe(expected);
    });

    it('keeps one-line case branches on the same level', () => {
      const lines = ['case "$1" in'];
      let indent = 0;
      for (const next of ['start) run ;;', 'stop) halt ;;', 'status) show ;;', 'esac']) {
        const previous = lines.at(-1) ?? '';
        indent = bashIndentColumns(previous.trim(), indent, next, 4);
        lines.push(' '.repeat(indent) + next);
      }

      expect(lines).toEqual([
        'case "$1" in',
        '    start) run ;;',
        '    stop) halt ;;',
        '    status) show ;;',
        'esac',
      ]);
    });

    it('indents the body of a branch whose command starts on the pattern line', () => {
      expect(bashIndentColumns('start) run', 4, '', 4)).toBe(8);
    });

    it.each(['start)', '-h|--help)', '*.log)', '(stop)'])('treats %j as a case branch', (line) => {
      expect(bashIndentColumns(line, 4, '', 4)).toBe(8);
    });

    it.each(['echo "smile :)"', '[[ $a ]] && echo ok)', 'printf "%s)" x'])(
      'does not treat %j as a case branch',
      (line) => {
        expect(bashIndentColumns(line, 0, '', 4)).toBe(0);
      },
    );

    it.each(['echo then', 'echo do', 'echo else', 'grep -w in file', 'echo "; then"', "echo '{'"])(
      'does not open a block for %j, where the word is an argument',
      (line) => {
        expect(bashIndentColumns(line, 0, '', 4)).toBe(0);
      },
    );

    it.each([
      'then',
      'do',
      'elif [[ $a ]]; then',
      'until false; do',
      'while read -r x || [[ -n $x ]]; do',
      'if grep -q "a; b" f; then',
      'if [[ "$x" == "#" ]]; then',
      'result=$(',
      '(',
    ])('opens a block after %j', (line) => {
      expect(bashIndentColumns(line, 0, '', 4)).toBe(4);
    });

    it('splits the line into commands outside quotes', () => {
      expect(scanLine('if a "b; c"; then # x').words).toEqual(['then']);
      expect(scanLine('echo "a b" c').words).toEqual(['echo', 'a b', 'c']);
      expect(scanLine("f() { # '").endsWithBracket).toBe(true);
    });

    it('keeps redirections with & inside one command', () => {
      expect(scanLine('make 2>&1').words).toEqual(['make', '2>&1']);
      expect(scanLine('make &>log').words).toEqual(['make', '&>log']);
      expect(scanLine('echo x >&2').words).toEqual(['echo', 'x', '>&2']);
      expect(scanLine('sleep 1 & wait').words).toEqual(['wait']);
    });

    it('cuts the comment only outside quotes', () => {
      expect(scanLine('echo "a #1" # note')).toMatchObject({
        code: 'echo "a #1"',
        inComment: true,
      });
      expect(scanLine('echo a#b')).toMatchObject({ code: 'echo a#b', inComment: false });
      expect(scanLine('echo "open')).toMatchObject({ quote: '"', inComment: false });
    });

    it('closes a case branch whose command has # in quotes', () => {
      expect(bashIndentColumns('*) echo "a #1" ;;', 4, 'esac', 4)).toBe(0);
      expect(bashIndentColumns('start) echo "#" ;;', 4, 'stop)', 4)).toBe(4);
    });

    it('ignores comments when looking for then/do', () => {
      expect(bashIndentColumns('echo x # then', 0, '', 4)).toBe(0);
      expect(bashIndentColumns('if x; then # comment', 0, '', 4)).toBe(4);
    });

    it('never goes below zero', () => {
      expect(bashIndentColumns(null, 0, 'fi', 4)).toBe(0);
    });
  });

  it('finds variables declared in the command', () => {
    const text = 'NAME=x\nexport TOKEN=1\nfor file in *; do\n  read -r first second\ndone';

    expect(declaredVariables(text)).toEqual(['NAME', 'TOKEN', 'file', 'first', 'second']);
  });

  describe('completions', () => {
    it('offers keywords, snippets and commands for a word', () => {
      const result = complete('ec');

      expect(result?.from).toBe(0);
      expect(labels(result)).toContain('echo');
      expect(labels(result)).toContain('if');
    });

    it('offers declared variables first after $', () => {
      const result = complete('COUNT=3\necho $C');
      const count = result?.options.find((option) => option.label === 'COUNT');

      expect(result?.from).toBe('COUNT=3\necho $'.length);
      expect(count?.boost).toBe(1);
      expect(labels(result)).toContain('HOME');
    });

    it('completes ${NAME} after the brace', () => {
      expect(complete('X=1; echo ${')?.from).toBe('X=1; echo ${'.length);
    });

    it('stays quiet in a comment that starts after a separator', () => {
      expect(complete('echo x;# ec', true)).toBeNull();
    });

    it('stays quiet inside comments and single quotes', () => {
      expect(complete('# ec')).toBeNull();
      expect(complete("echo 'ec")).toBeNull();
    });

    it('offers only variables inside double quotes', () => {
      expect(complete('echo "ec')).toBeNull();
      expect(labels(complete('A=1; echo "$'))).toContain('A');
    });

    it('does not pop up on an empty word unless asked', () => {
      expect(complete('echo ')).toBeNull();
      expect(labels(complete('echo ', true))).toContain('grep');
    });
  });
});
