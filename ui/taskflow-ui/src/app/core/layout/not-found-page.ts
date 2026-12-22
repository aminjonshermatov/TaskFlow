import { Component } from '@angular/core';
import { MatButton } from '@angular/material/button';
import { RouterLink } from '@angular/router';

@Component({
  selector: 'tf-not-found-page',
  imports: [MatButton, RouterLink],
  template: `
    <h1 class="tf-page-title" i18n="@@notFound.title">Страница не найдена</h1>
    <p i18n="@@notFound.text">Такого адреса в TaskFlow нет.</p>
    <a matButton="tonal" routerLink="/jobs" i18n="@@notFound.toJobs">К списку job-ов</a>
  `,
})
export default class NotFoundPage {}
