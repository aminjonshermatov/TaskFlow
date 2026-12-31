// @ts-check
const eslint = require('@eslint/js');
const { defineConfig } = require('eslint/config');
const tseslint = require('typescript-eslint');
const angular = require('angular-eslint');
const boundaries = require('eslint-plugin-boundaries');

const layers = [
  { type: 'core', pattern: 'src/app/core/*', capture: ['name'] },
  { type: 'shared', pattern: 'src/app/shared/*', capture: ['name'] },
  { type: 'entity', pattern: 'src/app/entities/*', capture: ['name'] },
  { type: 'feature', pattern: 'src/app/features/*', capture: ['name'] },
];

module.exports = defineConfig([
  {
    ignores: ['dist/**', '.angular/**', 'coverage/**', 'src/app/core/api/generated/**'],
  },
  {
    files: ['eslint.config.js'],
    extends: [tseslint.configs.disableTypeChecked],
  },
  {
    files: ['**/*.ts'],
    extends: [
      eslint.configs.recommended,
      tseslint.configs.strictTypeChecked,
      tseslint.configs.stylisticTypeChecked,
      angular.configs.tsRecommended,
    ],
    languageOptions: {
      parserOptions: {
        projectService: true,
        tsconfigRootDir: __dirname,
      },
    },
    processor: angular.processInlineTemplates,
    rules: {
      '@angular-eslint/directive-selector': [
        'error',
        { type: 'attribute', prefix: 'tf', style: 'camelCase' },
      ],
      '@angular-eslint/component-selector': [
        'error',
        { type: 'element', prefix: 'tf', style: 'kebab-case' },
      ],
      '@typescript-eslint/no-extraneous-class': ['error', { allowWithDecorator: true }],
      '@angular-eslint/prefer-on-push-component-change-detection': 'error',
      '@angular-eslint/prefer-signals': 'error',
      '@angular-eslint/prefer-output-emitter-ref': 'error',
      '@angular-eslint/no-uncalled-signals': 'error',
      '@angular-eslint/computed-must-return': 'error',
      '@angular-eslint/no-implicit-take-until-destroyed': 'error',
      '@typescript-eslint/consistent-type-imports': [
        'error',
        { fixStyle: 'inline-type-imports', disallowTypeAnnotations: false },
      ],
      'no-empty': ['error', { allowEmptyCatch: true }],
    },
  },
  {
    files: ['src/**/*.ts'],
    plugins: { boundaries },
    settings: {
      'import/resolver': { typescript: { project: './tsconfig.app.json' } },
      'boundaries/elements': layers,
      'boundaries/include': ['src/**/*.ts'],
    },
    rules: {
      'boundaries/dependencies': [
        'error',
        {
          default: 'disallow',
          policies: [
            {
              from: { element: { type: 'core' } },
              allow: { to: { element: { types: ['core', 'shared'] } } },
            },
            {
              from: { element: { type: 'shared' } },
              allow: { to: { element: { types: ['shared'] } } },
            },
            {
              from: { element: { type: 'entity' } },
              allow: { to: { element: { types: ['core', 'shared', 'entity'] } } },
            },
            {
              from: { element: { type: 'feature' } },
              allow: { to: { element: { types: ['core', 'shared', 'entity'] } } },
            },
          ],
        },
      ],
      'boundaries/no-unknown-dependencies': 'error',
    },
  },
  {
    files: ['**/*.html'],
    extends: [angular.configs.templateRecommended, angular.configs.templateAccessibility],
    rules: {
      '@angular-eslint/template/prefer-control-flow': 'error',
      '@angular-eslint/template/prefer-self-closing-tags': 'error',
      '@angular-eslint/template/no-any': 'error',
      '@angular-eslint/template/button-has-type': 'error',
      '@angular-eslint/template/label-has-associated-control': [
        'error',
        { controlComponents: ['tf-job-priority-select'] },
      ],
      '@angular-eslint/template/i18n': [
        'error',
        {
          checkId: true,
          checkText: true,
          checkAttributes: true,
          ignoreAttributes: [
            'svgIcon',
            'align',
            'aria-live',
            'tfPreload',
            'routerLink',
            'routerLinkActive',
            'matColumnDef',
            'matButton',
            'mode',
            'class',
            'preserveAspectRatio',
            'orient',
            'd',
            'marker-end',
          ],
        },
      ],
    },
  },
  {
    files: ['src/index.html'],
    rules: { '@angular-eslint/template/i18n': 'off' },
  },
  {
    files: ['src/**/*.spec.ts'],
    rules: {
      'no-restricted-syntax': [
        'error',
        {
          selector: 'Literal[value=/[А-Яа-яЁё]/]',
          message:
            'Tests must not compare text from templates or $localize (spec §8.5); Cyrillic only catches the common case. Assert state, roles, BEM modifier classes or the message constant instead.',
        },
        {
          selector: 'TemplateElement[value.raw=/[А-Яа-яЁё]/]',
          message:
            'Tests must not compare text from templates or $localize (spec §8.5); Cyrillic only catches the common case. Assert state, roles, BEM modifier classes or the message constant instead.',
        },
      ],
    },
  },
]);
