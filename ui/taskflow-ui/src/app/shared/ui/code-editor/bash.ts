import {
  type Completion,
  type CompletionContext,
  type CompletionResult,
  snippetCompletion,
} from '@codemirror/autocomplete';
import { type IndentContext, StreamLanguage, indentService } from '@codemirror/language';
import { shell } from '@codemirror/legacy-modes/mode/shell';
import type { Extension } from '@codemirror/state';

const OPENING_WORDS = new Set(['then', 'do', 'else']);
const CASE_BRANCH = /^\(?[^\s()]+\)/;
const ENDS_CASE_BRANCH = /(?:;;&?|;&)$/;
const CLOSES = /^(?:(?:fi|done|esac|else|elif)\b|[})])/;
const INDENT_ON_INPUT = /^\s*(?:fi|done|esac|else|elif|\}|\)|;;)$/;
const SEPARATORS = new Set([';', '&', '|']);

interface LastCommand {
  readonly words: readonly string[];
  readonly endsWithBracket: boolean;
}

export function lastCommand(line: string): LastCommand {
  let words: string[] = [];
  let word = '';
  let quote: "'" | '"' | null = null;
  let quoted = false;
  let last = '';
  const endWord = (): void => {
    if (word !== '' || quoted) {
      words.push(word);
    }
    word = '';
    quoted = false;
  };
  for (let i = 0; i < line.length; i++) {
    const char = line.charAt(i);
    if (quote !== null) {
      if (char === '\\' && quote === '"') {
        word += line.charAt(++i);
      } else if (char === quote) {
        quote = null;
      } else {
        word += char;
      }
      last = 'quoted';
      continue;
    }
    if (char === '\\') {
      word += line.charAt(++i);
      last = 'quoted';
    } else if (char === "'" || char === '"') {
      quote = char;
      quoted = true;
      last = 'quoted';
    } else if (char === '#' && word === '' && !quoted) {
      break;
    } else if (/\s/.test(char)) {
      endWord();
    } else if (SEPARATORS.has(char)) {
      endWord();
      words = [];
      last = char;
    } else {
      word += char;
      last = char;
    }
  }
  endWord();
  return { words, endsWithBracket: last === '{' || last === '(' };
}

function code(line: string): string {
  return line.replace(/(?:^|\s)#.*$/, '').trim();
}

function opens(line: string): boolean {
  const { words, endsWithBracket } = lastCommand(line);
  const first = words[0];
  if (endsWithBracket || (first !== undefined && OPENING_WORDS.has(first))) {
    return true;
  }
  return first === 'case' && words.at(-1) === 'in';
}

export function bashIndentColumns(
  previousLine: string | null,
  previousIndent: number,
  textAfter: string,
  unit: number,
): number {
  let columns = previousIndent;
  if (previousLine !== null) {
    const previous = code(previousLine);
    const branch = CASE_BRANCH.test(previous);
    const endsBranch = ENDS_CASE_BRANCH.test(previous);
    if (branch && !endsBranch) {
      columns += unit;
    } else if (!branch && opens(previousLine)) {
      columns += unit;
    } else if (!branch && endsBranch) {
      columns -= unit;
    }
  }
  if (CLOSES.test(textAfter.trimStart())) {
    columns -= unit;
  }
  return Math.max(0, columns);
}

function bashIndent(context: IndentContext, pos: number): number {
  let from = context.lineAt(pos, 1).from;
  let previous: string | null = null;
  let previousIndent = 0;
  while (from > 0) {
    const line = context.lineAt(from - 1, -1);
    if (line.text.trim() !== '') {
      previous = line.text;
      previousIndent = context.lineIndent(line.from, -1);
      break;
    }
    from = line.from;
  }
  return bashIndentColumns(previous, previousIndent, context.textAfterPos(pos), context.unit);
}

export const bashLanguage = StreamLanguage.define({
  ...shell,
  languageData: { ...shell.languageData, indentOnInput: INDENT_ON_INPUT },
});

export function bash(): Extension {
  return [bashLanguage, indentService.of(bashIndent)];
}

const KEYWORDS = [
  'then',
  'else',
  'elif',
  'fi',
  'do',
  'done',
  'in',
  'esac',
  'until',
  'select',
  'return',
  'local',
  'export',
  'readonly',
  'declare',
  'break',
  'continue',
  'exit',
  'shift',
  'trap',
  'set',
  'unset',
];

const COMMANDS = [
  'awk',
  'base64',
  'basename',
  'bash',
  'cat',
  'cd',
  'chmod',
  'cp',
  'curl',
  'cut',
  'date',
  'dirname',
  'echo',
  'env',
  'eval',
  'exec',
  'expr',
  'false',
  'find',
  'grep',
  'gzip',
  'head',
  'hostname',
  'jq',
  'kill',
  'ln',
  'ls',
  'mkdir',
  'mktemp',
  'mv',
  'nproc',
  'printf',
  'ps',
  'pwd',
  'read',
  'realpath',
  'rm',
  'sed',
  'seq',
  'sha256sum',
  'sleep',
  'sort',
  'source',
  'stat',
  'tail',
  'tar',
  'tee',
  'test',
  'timeout',
  'touch',
  'tr',
  'true',
  'uname',
  'uniq',
  'wait',
  'wc',
  'wget',
  'whoami',
  'xargs',
];

const ENVIRONMENT = ['HOME', 'PATH', 'PWD', 'USER', 'HOSTNAME', 'RANDOM', 'SECONDS', 'IFS'];

const SNIPPETS: readonly Completion[] = [
  snippetCompletion('if [[ ${condition} ]]; then\n\t${}\nfi', {
    label: 'if',
    detail: 'if … then … fi',
    type: 'keyword',
  }),
  snippetCompletion('for ${item} in ${list}; do\n\t${}\ndone', {
    label: 'for',
    detail: 'for … do … done',
    type: 'keyword',
  }),
  snippetCompletion('while ${condition}; do\n\t${}\ndone', {
    label: 'while',
    detail: 'while … do … done',
    type: 'keyword',
  }),
  snippetCompletion('case ${value} in\n\t${pattern})\n\t\t${}\n\t\t;;\nesac', {
    label: 'case',
    detail: 'case … esac',
    type: 'keyword',
  }),
  snippetCompletion('${name}() {\n\t${}\n}', {
    label: 'function',
    detail: 'name() { … }',
    type: 'keyword',
  }),
];

const WORDS: readonly Completion[] = [
  ...SNIPPETS,
  ...KEYWORDS.map((label) => ({ label, type: 'keyword' })),
  ...COMMANDS.map((label) => ({ label, type: 'function' })),
];

const ASSIGNMENT =
  /(?:^|[\s;(&|])(?:(?:export|local|readonly|declare(?:\s+-\w+)*)\s+)?([A-Za-z_]\w*)=/gm;
const LOOP_VARIABLE = /\b(?:for|select)\s+([A-Za-z_]\w*)\s+in\b/g;
const READ_VARIABLES = /\bread[ \t]+(?:-\w+[ \t]+)*((?:[A-Za-z_]\w*[ \t]*)+)/g;

export function declaredVariables(text: string): string[] {
  const names = new Set<string>();
  for (const match of text.matchAll(ASSIGNMENT)) {
    names.add(match[1] ?? '');
  }
  for (const match of text.matchAll(LOOP_VARIABLE)) {
    names.add(match[1] ?? '');
  }
  for (const match of text.matchAll(READ_VARIABLES)) {
    for (const name of (match[1] ?? '').trim().split(/[ \t]+/)) {
      names.add(name);
    }
  }
  names.delete('');
  return [...names].sort();
}

function quoteBefore(line: string): "'" | '"' | null {
  let quote: "'" | '"' | null = null;
  for (let i = 0; i < line.length; i++) {
    const char = line[i];
    if (char === '\\' && quote !== "'") {
      i++;
    } else if ((char === "'" || char === '"') && (quote === null || quote === char)) {
      quote = quote === null ? char : null;
    } else if (char === '#' && quote === null && (i === 0 || /\s/.test(line[i - 1] ?? ''))) {
      return "'";
    }
  }
  return quote;
}

export function bashCompletions(context: CompletionContext): CompletionResult | null {
  const line = context.state.doc.lineAt(context.pos);
  const before = line.text.slice(0, context.pos - line.from);
  const quote = quoteBefore(before);
  if (quote === "'") {
    return null;
  }

  const variable = context.matchBefore(/\$\{?[A-Za-z_]?\w*$/);
  if (variable !== null) {
    const prefix = variable.text.startsWith('${') ? 2 : 1;
    const declared = declaredVariables(context.state.doc.toString());
    const names = [...new Set([...declared, ...ENVIRONMENT])];
    return {
      from: variable.from + prefix,
      options: names.map((label) => ({
        label,
        type: 'variable',
        boost: declared.includes(label) ? 1 : 0,
      })),
      validFor: /^\w*$/,
    };
  }

  if (quote === '"') {
    return null;
  }
  const word = context.matchBefore(/(?:[A-Za-z_][\w-]*)?$/);
  if (word === null || (word.from === word.to && !context.explicit)) {
    return null;
  }
  return { from: word.from, options: WORDS, validFor: /^[\w-]*$/ };
}
