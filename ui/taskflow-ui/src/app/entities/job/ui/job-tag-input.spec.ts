import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { APP_CONFIG } from '@core/config/app-config';
import { provideTaskFlowHttp } from '@core/http/provide-http';
import { MAX_TAGS } from '../model/job-tags';
import { JobTagInput, SUGGEST_DEBOUNCE_MS } from './job-tag-input';

@Component({
  imports: [JobTagInput],
  template: `<tf-job-tag-input [(value)]="tags" [label]="'tags'" />`,
})
class Host {
  readonly tags = signal<readonly string[]>([]);
}

describe('JobTagInput', () => {
  let backend: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideTaskFlowHttp(),
        provideHttpClientTesting(),
        {
          provide: APP_CONFIG,
          useValue: { apiBaseUrl: '', httpRetryDelaysMs: [], workersPollIntervalMs: 5_000 },
        },
      ],
    });
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    backend.verify();
  });

  async function render(tags: readonly string[] = []) {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.tags.set(tags);
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;
    const field = (): HTMLInputElement => {
      const input = element.querySelector<HTMLInputElement>('.tf-job-tag-input__field');
      if (input === null) {
        throw new Error('field not rendered');
      }
      return input;
    };
    const type = async (text: string): Promise<void> => {
      field().value = text;
      field().dispatchEvent(new Event('input'));
      await fixture.whenStable();
    };
    const key = async (name: string): Promise<void> => {
      field().dispatchEvent(new KeyboardEvent('keydown', { key: name, cancelable: true }));
      await fixture.whenStable();
    };
    const chips = (): string[] =>
      [...element.querySelectorAll('.tf-job-tag-input__chip')].map(
        (chip) => chip.firstChild?.textContent?.trim() ?? '',
      );
    const options = (): string[] =>
      [...element.querySelectorAll('.tf-job-tag-input__option span:first-child')].map((option) =>
        option.textContent.trim(),
      );
    const pause = (): Promise<void> =>
      new Promise((resolve) => setTimeout(resolve, SUGGEST_DEBOUNCE_MS + 20));
    return { fixture, element, field, type, key, chips, options, pause };
  }

  it('adds a typed tag on Enter, lowercased, and ignores a duplicate', async () => {
    const { fixture, type, key, chips, field } = await render(['backup']);

    await type('Nightly');
    await key('Enter');
    await type('BACKUP');
    await key('Enter');

    expect(fixture.componentInstance.tags()).toEqual(['backup', 'nightly']);
    expect(chips()).toEqual(['backup', 'nightly']);
    expect(field().value).toBe('');
  });

  it('adds a tag when a comma or a space ends it', async () => {
    const { fixture, type } = await render();

    await type('db,');
    await type('prod ');

    expect(fixture.componentInstance.tags()).toEqual(['db', 'prod']);
  });

  it('keeps an invalid tag in the field and marks it', async () => {
    const { fixture, type, key, field } = await render();

    await type('-bad');
    await key('Enter');

    expect(fixture.componentInstance.tags()).toEqual([]);
    expect(field().value).toBe('-bad');
    expect(field().getAttribute('aria-invalid')).toBe('true');
  });

  it('removes the last tag with Backspace in an empty field and a tag with its button', async () => {
    const { fixture, key, element } = await render(['a', 'b', 'c']);

    await key('Backspace');
    element.querySelector<HTMLButtonElement>('.tf-job-tag-input__remove')?.click();
    await fixture.whenStable();

    expect(fixture.componentInstance.tags()).toEqual(['b']);
  });

  it('asks for suggestions only while focused, after a pause, and offers only tags not chosen yet', async () => {
    const { fixture, field, type, key, options, pause } = await render(['backup']);

    await type('ba');
    await pause();
    backend.expectNone((request) => request.url === '/api/jobs/tags');

    field().dispatchEvent(new Event('focus'));
    await type('b');
    await type('ba');
    await pause();
    const request = backend.expectOne((r) => r.url === '/api/jobs/tags');
    expect(request.request.params.get('q')).toBe('ba');
    request.flush([
      { tag: 'backup', count: 5 },
      { tag: 'bastion', count: 2 },
      { tag: 'db-backup', count: 1 },
    ]);
    await fixture.whenStable();

    expect(options()).toEqual(['bastion', 'db-backup']);
    expect(field().getAttribute('aria-expanded')).toBe('true');

    await key('ArrowDown');
    await key('ArrowDown');
    await key('Enter');
    expect(fixture.componentInstance.tags()).toEqual(['backup', 'db-backup']);
  });

  it('shows the most used tags for an empty field', async () => {
    const { field, pause } = await render();

    field().dispatchEvent(new Event('focus'));
    await pause();

    const request = backend.expectOne((r) => r.url === '/api/jobs/tags');
    expect(request.request.params.has('q')).toBe(false);
    request.flush([]);
  });

  it('stops taking tags at the limit', async () => {
    const full = Array.from({ length: MAX_TAGS }, (_, index) => `t${String(index)}`);
    const { field } = await render(full);

    expect(field().disabled).toBe(true);
  });
});
