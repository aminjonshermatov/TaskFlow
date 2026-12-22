import {
  type EnvironmentProviders,
  inject,
  makeEnvironmentProviders,
  provideAppInitializer,
} from '@angular/core';
import { MatIconRegistry } from '@angular/material/icon';
import { DomSanitizer } from '@angular/platform-browser';
import add from '@material-symbols/svg-400/outlined/add.svg';
import brightnessAuto from '@material-symbols/svg-400/outlined/brightness_auto.svg';
import darkMode from '@material-symbols/svg-400/outlined/dark_mode.svg';
import dns from '@material-symbols/svg-400/outlined/dns.svg';
import lightMode from '@material-symbols/svg-400/outlined/light_mode.svg';
import list from '@material-symbols/svg-400/outlined/list.svg';
import menu from '@material-symbols/svg-400/outlined/menu.svg';

export const ICON_NAMESPACE = 'tf';

const ICONS: Readonly<Record<string, string>> = {
  add,
  brightness_auto: brightnessAuto,
  dark_mode: darkMode,
  dns,
  light_mode: lightMode,
  list,
  menu,
};

export function provideIcons(): EnvironmentProviders {
  return makeEnvironmentProviders([
    provideAppInitializer(() => {
      const registry = inject(MatIconRegistry);
      const sanitizer = inject(DomSanitizer);
      for (const [name, svg] of Object.entries(ICONS)) {
        registry.addSvgIconLiteralInNamespace(
          ICON_NAMESPACE,
          name,
          sanitizer.bypassSecurityTrustHtml(svg),
        );
      }
    }),
  ]);
}
