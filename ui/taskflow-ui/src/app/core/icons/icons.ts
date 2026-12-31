import {
  type EnvironmentProviders,
  inject,
  makeEnvironmentProviders,
  provideAppInitializer,
} from '@angular/core';
import { MatIconRegistry } from '@angular/material/icon';
import { DomSanitizer } from '@angular/platform-browser';
import accountTree from '@material-symbols/svg-400/outlined/account_tree.svg';
import add from '@material-symbols/svg-400/outlined/add.svg';
import arrowBack from '@material-symbols/svg-400/outlined/arrow_back.svg';
import autorenew from '@material-symbols/svg-400/outlined/autorenew.svg';
import block from '@material-symbols/svg-400/outlined/block.svg';
import brightnessAuto from '@material-symbols/svg-400/outlined/brightness_auto.svg';
import cancel from '@material-symbols/svg-400/outlined/cancel.svg';
import check from '@material-symbols/svg-400/outlined/check.svg';
import checkCircle from '@material-symbols/svg-400/outlined/check_circle.svg';
import close from '@material-symbols/svg-400/outlined/close.svg';
import closeFullscreen from '@material-symbols/svg-400/outlined/close_fullscreen.svg';
import contentCopy from '@material-symbols/svg-400/outlined/content_copy.svg';
import controlPointDuplicate from '@material-symbols/svg-400/outlined/control_point_duplicate.svg';
import darkMode from '@material-symbols/svg-400/outlined/dark_mode.svg';
import deleteIcon from '@material-symbols/svg-400/outlined/delete.svg';
import description from '@material-symbols/svg-400/outlined/description.svg';
import dns from '@material-symbols/svg-400/outlined/dns.svg';
import download from '@material-symbols/svg-400/outlined/download.svg';
import error from '@material-symbols/svg-400/outlined/error.svg';
import eventRepeat from '@material-symbols/svg-400/outlined/event_repeat.svg';
import folder from '@material-symbols/svg-400/outlined/folder.svg';
import hourglassTop from '@material-symbols/svg-400/outlined/hourglass_top.svg';
import info from '@material-symbols/svg-400/outlined/info.svg';
import inventory2 from '@material-symbols/svg-400/outlined/inventory_2.svg';
import keyboardArrowDown from '@material-symbols/svg-400/outlined/keyboard_arrow_down.svg';
import keyboardArrowUp from '@material-symbols/svg-400/outlined/keyboard_arrow_up.svg';
import lightMode from '@material-symbols/svg-400/outlined/light_mode.svg';
import linkOff from '@material-symbols/svg-400/outlined/link_off.svg';
import list from '@material-symbols/svg-400/outlined/list.svg';
import lockClock from '@material-symbols/svg-400/outlined/lock_clock.svg';
import menu from '@material-symbols/svg-400/outlined/menu.svg';
import minimize from '@material-symbols/svg-400/outlined/minimize.svg';
import openInFull from '@material-symbols/svg-400/outlined/open_in_full.svg';
import pause from '@material-symbols/svg-400/outlined/pause.svg';
import playCircle from '@material-symbols/svg-400/outlined/play_circle.svg';
import schedule from '@material-symbols/svg-400/outlined/schedule.svg';
import schema from '@material-symbols/svg-400/outlined/schema.svg';
import settings from '@material-symbols/svg-400/outlined/settings.svg';
import memory from '@material-symbols/svg-400/outlined/memory.svg';
import terminal from '@material-symbols/svg-400/outlined/terminal.svg';
import timerOff from '@material-symbols/svg-400/outlined/timer_off.svg';
import upload from '@material-symbols/svg-400/outlined/upload.svg';

export const ICON_NAMESPACE = 'tf';

const ICONS: Readonly<Record<string, string>> = {
  account_tree: accountTree,
  add,
  arrow_back: arrowBack,
  autorenew,
  block,
  brightness_auto: brightnessAuto,
  cancel,
  check,
  check_circle: checkCircle,
  close,
  close_fullscreen: closeFullscreen,
  content_copy: contentCopy,
  control_point_duplicate: controlPointDuplicate,
  dark_mode: darkMode,
  delete: deleteIcon,
  description,
  dns,
  download,
  error,
  event_repeat: eventRepeat,
  folder,
  hourglass_top: hourglassTop,
  info,
  inventory_2: inventory2,
  keyboard_arrow_down: keyboardArrowDown,
  keyboard_arrow_up: keyboardArrowUp,
  light_mode: lightMode,
  link_off: linkOff,
  list,
  lock_clock: lockClock,
  menu,
  minimize,
  open_in_full: openInFull,
  pause,
  play_circle: playCircle,
  schedule,
  schema,
  settings,
  memory,
  terminal,
  timer_off: timerOff,
  upload,
};

export function registerIcons(icons: Readonly<Record<string, string>>): void {
  const registry = inject(MatIconRegistry);
  const sanitizer = inject(DomSanitizer);
  for (const [name, svg] of Object.entries(icons)) {
    registry.addSvgIconLiteralInNamespace(
      ICON_NAMESPACE,
      name,
      sanitizer.bypassSecurityTrustHtml(svg),
    );
  }
}

export function provideIcons(): EnvironmentProviders {
  return makeEnvironmentProviders([
    provideAppInitializer(() => {
      registerIcons(ICONS);
    }),
  ]);
}
