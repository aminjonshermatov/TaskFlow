import { BreakpointObserver } from '@angular/cdk/layout';
import { Component, inject, linkedSignal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { MatIconButton } from '@angular/material/button';
import { MatIcon } from '@angular/material/icon';
import { MatListItem, MatListItemIcon, MatListItemTitle, MatNavList } from '@angular/material/list';
import { MatSidenav, MatSidenavContainer, MatSidenavContent } from '@angular/material/sidenav';
import { MatToolbar } from '@angular/material/toolbar';
import {
  type IsActiveMatchOptions,
  RouterLink,
  RouterLinkActive,
  RouterOutlet,
} from '@angular/router';
import { LoadingBar } from '@core/layout/loading-bar';
import { PreloadOnIntent } from '@core/routing/intent-preloading';
import { LocaleSwitch } from '@core/i18n/locale-switch';
import { ThemeToggle } from '@core/theme/theme-toggle';
import { TerminalWindowHost } from '@entities/job/ui/attempt-terminal/terminal-window-host';
import { TerminalWindows } from '@entities/job/ui/attempt-terminal/terminal-windows';
import { map } from 'rxjs';

export const COMPACT_LAYOUT_QUERY = '(max-width: 959.98px)';

const PATH_PREFIX: IsActiveMatchOptions = {
  paths: 'subset',
  queryParams: 'ignored',
  matrixParams: 'ignored',
  fragment: 'ignored',
};

const PATH_EXACT: IsActiveMatchOptions = { ...PATH_PREFIX, paths: 'exact' };

@Component({
  selector: 'tf-root',
  imports: [
    LocaleSwitch,
    LoadingBar,
    MatIcon,
    MatIconButton,
    MatListItem,
    MatListItemIcon,
    MatListItemTitle,
    MatNavList,
    MatSidenav,
    MatSidenavContainer,
    MatSidenavContent,
    MatToolbar,
    PreloadOnIntent,
    RouterLink,
    RouterLinkActive,
    RouterOutlet,
    TerminalWindowHost,
    ThemeToggle,
  ],
  templateUrl: './app.html',
  styleUrl: './app.scss',
})
export class App {
  protected readonly terminals = inject(TerminalWindows);
  protected readonly compact = toSignal(
    inject(BreakpointObserver)
      .observe(COMPACT_LAYOUT_QUERY)
      .pipe(map((state) => state.matches)),
    { requireSync: true },
  );

  protected readonly navOpened = linkedSignal(() => !this.compact());

  protected readonly pathPrefix = PATH_PREFIX;
  protected readonly pathExact = PATH_EXACT;

  protected toggleNav(): void {
    this.navOpened.update((opened) => !opened);
  }

  protected closeNavIfCompact(): void {
    if (this.compact()) {
      this.navOpened.set(false);
    }
  }
}
