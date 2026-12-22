import { readFileSync } from 'node:fs';

const STATS = 'dist/taskflow-ui/browser-stats.json';
const EDITOR_PACKAGES = /node_modules\/(@codemirror|@lezer|style-mod|w3c-keyname|crelt)\//;
const FEATURE_SOURCE = /^src\/app\/features\//;
const INITIAL_ENTRY = /^(src\/main\.ts|angular:polyfills)/;
const EDITOR_LIMIT_BYTES = 350 * 1024;

const { outputs } = JSON.parse(readFileSync(STATS, 'utf8'));
const scripts = Object.entries(outputs).filter(([file]) => file.endsWith('.js'));

const initial = new Set();
const visit = (file) => {
  if (initial.has(file) || outputs[file] === undefined) {
    return;
  }
  initial.add(file);
  for (const { path, kind } of outputs[file].imports) {
    if (kind === 'import-statement') {
      visit(path);
    }
  }
};
for (const [file, output] of scripts) {
  if (INITIAL_ENTRY.test(output.entryPoint ?? '')) {
    visit(file);
  }
}

const failures = [];
let editorBytes = 0;
for (const [file, output] of scripts) {
  const inputs = Object.keys(output.inputs);
  if (!inputs.some((input) => EDITOR_PACKAGES.test(input))) {
    continue;
  }
  editorBytes += output.bytes;
  if (initial.has(file)) {
    failures.push(`${file}: the code editor is in the initial bundle`);
  }
  const features = inputs.filter((input) => FEATURE_SOURCE.test(input));
  if (features.length > 0) {
    failures.push(`${file}: the code editor shares a chunk with ${features.join(', ')}`);
  }
}

const kB = (bytes) => `${(bytes / 1024).toFixed(1)} kB`;
if (editorBytes === 0) {
  failures.push('no chunk contains the code editor; update EDITOR_PACKAGES');
} else if (editorBytes > EDITOR_LIMIT_BYTES) {
  failures.push(`code editor chunks: ${kB(editorBytes)} > ${kB(EDITOR_LIMIT_BYTES)}`);
}

if (failures.length > 0) {
  console.error(failures.map((failure) => `✖ ${failure}`).join('\n'));
  process.exit(1);
}
console.log(`✔ code editor: lazy, ${kB(editorBytes)} of ${kB(EDITOR_LIMIT_BYTES)}`);
