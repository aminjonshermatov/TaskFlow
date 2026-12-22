import { LOCALE_ID } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { FORMAT_NUMBER } from './number';

describe('FORMAT_NUMBER', () => {
  it.each([
    ['ru', new Intl.NumberFormat('ru').format(86_400)],
    ['en-US', '86,400'],
  ])('formats numbers for the %s locale', (locale, expected) => {
    TestBed.configureTestingModule({ providers: [{ provide: LOCALE_ID, useValue: locale }] });

    expect(TestBed.inject(FORMAT_NUMBER)(86_400)).toBe(expected);
    expect(TestBed.inject(FORMAT_NUMBER)(86_400)).not.toBe('86400');
  });
});
