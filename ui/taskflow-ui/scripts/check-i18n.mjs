import { readFileSync } from 'node:fs';

const SOURCE = 'dist/i18n/messages.json';
const TRANSLATIONS = ['src/locale/messages.en.json'];
const PLACEHOLDER = /\{\$[A-Za-z_0-9]+\}/g;

const read = (file) => JSON.parse(readFileSync(file, 'utf8')).translations;
const placeholders = (text) => [...text.matchAll(PLACEHOLDER)].map(([match]) => match).sort();

const source = read(SOURCE);
const problems = [];
for (const file of TRANSLATIONS) {
  const target = read(file);
  for (const [id, text] of Object.entries(source)) {
    if (!(id in target)) {
      problems.push(`${file}: missing "${id}": ${JSON.stringify(text)}`);
    } else if (placeholders(text).join() !== placeholders(target[id]).join()) {
      problems.push(`${file}: placeholders differ in "${id}": ${JSON.stringify(text)}`);
    }
  }
  for (const id of Object.keys(target)) {
    if (!(id in source)) {
      problems.push(`${file}: unused "${id}"`);
    }
  }
}

if (problems.length > 0) {
  console.error(problems.map((problem) => `✖ ${problem}`).join('\n'));
  process.exit(1);
}
console.log(
  `✔ ${String(Object.keys(source).length)} messages translated in ${TRANSLATIONS.join(', ')}`,
);
