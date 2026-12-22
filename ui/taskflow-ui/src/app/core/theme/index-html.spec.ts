import indexHtml from '../../../index.html' with { loader: 'text' };
import { THEME_STORAGE_KEY } from './theme-preference';

describe('index.html theme bootstrap', () => {
  it('reads the same storage key as ThemePreference', () => {
    expect(indexHtml).toContain(`localStorage.getItem('${THEME_STORAGE_KEY}')`);
  });
});
