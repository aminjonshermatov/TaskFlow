/// <reference types="@angular/localize" />

import { bootstrapApplication } from '@angular/platform-browser';
import { App } from './app/app';
import { appConfig } from './app/app.config';

bootstrapApplication(App, appConfig).catch((error: unknown) => {
  console.error(error);
  const message = document.createElement('p');
  message.className = 'tf-bootstrap-error';
  message.textContent = $localize`:@@app.bootstrapError:Не удалось запустить приложение. Подробности — в консоли браузера.`;
  document.body.replaceChildren(message);
});
