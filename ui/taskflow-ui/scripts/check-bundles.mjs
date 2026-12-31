import { readFileSync } from 'node:fs';

const STATS = 'dist/taskflow-ui/browser-stats.json';
const EDITOR_PACKAGES = /node_modules\/(@codemirror|@lezer|@replit|style-mod|w3c-keyname|crelt)\//;
const TERMINAL_PACKAGES = /node_modules\/@xterm\//;
const FEATURE_SOURCE = /^src\/app\/features\//;
const INITIAL_ENTRY = /^(src\/main\.ts|angular:polyfills)/;
const EDITOR_ENTRY = /code-editor\/code-mirror-view\.ts$/;
const EDITOR_CORE_LIMIT_BYTES = 400 * 1024;
const OPTIONAL_LIMIT_BYTES = 200 * 1024;

const { outputs } = JSON.parse(readFileSync(STATS, 'utf8'));
const scripts = Object.entries(outputs).filter(([file]) => file.endsWith('.js'));

const staticClosure = (roots, skip = new Set()) => {
  const seen = new Set();
  const visit = (file) => {
    if (seen.has(file) || skip.has(file) || outputs[file] === undefined) {
      return;
    }
    seen.add(file);
    for (const { path, kind } of outputs[file].imports) {
      if (kind === 'import-statement') {
        visit(path);
      }
    }
  };
  roots.forEach(visit);
  return seen;
};

const hasEditorCode = (file) =>
  Object.keys(outputs[file].inputs).some((input) => EDITOR_PACKAGES.test(input));
const bytes = (files) => [...files].reduce((sum, file) => sum + outputs[file].bytes, 0);
const kB = (value) => `${(value / 1024).toFixed(1)} kB`;

const initial = staticClosure(
  scripts.filter(([, output]) => INITIAL_ENTRY.test(output.entryPoint ?? '')).map(([file]) => file),
);
const editorEntries = scripts
  .filter(([, output]) => EDITOR_ENTRY.test(output.entryPoint ?? ''))
  .map(([file]) => file);
const core = new Set([...staticClosure(editorEntries, initial)].filter(hasEditorCode));

const failures = [];
for (const [file, output] of scripts) {
  if (!hasEditorCode(file)) {
    continue;
  }
  if (initial.has(file)) {
    failures.push(`${file}: the code editor is in the initial bundle`);
  }
  const features = Object.keys(output.inputs).filter((input) => FEATURE_SOURCE.test(input));
  if (features.length > 0) {
    failures.push(`${file}: the code editor shares a chunk with ${features.join(', ')}`);
  }
}

const terminalChunks = scripts
  .filter(([, output]) => Object.keys(output.inputs).some((input) => TERMINAL_PACKAGES.test(input)))
  .map(([file]) => file);
if (terminalChunks.length === 0) {
  failures.push('no chunk contains xterm.js; update TERMINAL_PACKAGES');
}
for (const file of terminalChunks.filter((chunk) => initial.has(chunk))) {
  failures.push(`${file}: xterm.js is in the initial bundle`);
}

if (core.size === 0) {
  failures.push('no chunk contains the code editor; update EDITOR_ENTRY or EDITOR_PACKAGES');
}
const coreBytes = bytes(core);
if (coreBytes > EDITOR_CORE_LIMIT_BYTES) {
  failures.push(`code editor core: ${kB(coreBytes)} > ${kB(EDITOR_CORE_LIMIT_BYTES)}`);
}

const optional = scripts
  .filter(
    ([file, output]) => output.entryPoint !== undefined && !core.has(file) && hasEditorCode(file),
  )
  .map(([file, output]) => {
    const own = [...staticClosure([file], new Set([...initial, ...core]))].filter(hasEditorCode);
    return { name: output.entryPoint.replace(/^.*node_modules\//, ''), size: bytes(own) };
  });
for (const { name, size } of optional) {
  if (size > OPTIONAL_LIMIT_BYTES) {
    failures.push(`${name}: ${kB(size)} > ${kB(OPTIONAL_LIMIT_BYTES)}`);
  }
}

if (failures.length > 0) {
  console.error(failures.map((failure) => `✖ ${failure}`).join('\n'));
  process.exit(1);
}
console.log(`✔ code editor: lazy, core ${kB(coreBytes)} of ${kB(EDITOR_CORE_LIMIT_BYTES)}`);
console.log(`✔ xterm.js: lazy, ${kB(bytes(terminalChunks))}`);
for (const { name, size } of optional) {
  console.log(`✔ ${name}: lazy, ${kB(size)} of ${kB(OPTIONAL_LIMIT_BYTES)}`);
}
