import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Title } from '@angular/platform-browser';
import { TitleStrategy, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { AppTitleStrategy } from './app-title-strategy';

@Component({ template: '' })
class EmptyPage {}

describe('AppTitleStrategy', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'workers', title: 'Workers', component: EmptyPage },
          { path: 'untitled', component: EmptyPage },
        ]),
        { provide: TitleStrategy, useClass: AppTitleStrategy },
      ],
    });
  });

  it('appends the app name to the page title', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/workers');
    expect(TestBed.inject(Title).getTitle()).toBe('Workers · TaskFlow');
  });

  it('falls back to the app name for pages without a title', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/untitled');
    expect(TestBed.inject(Title).getTitle()).toBe('TaskFlow');
  });
});
