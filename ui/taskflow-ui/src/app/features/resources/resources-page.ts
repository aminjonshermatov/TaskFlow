import { Component, computed, inject, signal } from '@angular/core';
import { MatButton, MatIconButton } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatIcon } from '@angular/material/icon';
import { MatProgressBar } from '@angular/material/progress-bar';
import { RouterLink } from '@angular/router';
import { ApiConfiguration } from '@core/api/generated/api-configuration';
import { fillPath } from '@core/api/api-paths';
import { downloadResourceContent } from '@core/api/generated/fn/resources/download-resource-content';
import { shortJobId } from '@entities/job/model/job';
import type { DirectoryFile } from '@entities/resource/data/prepare-protocol';
import { RESOURCE_TTL_DAYS, type ResourceCreatorFilter } from '@entities/resource/model/resource';
import { BytesPipe } from '@shared/format/bytes.pipe';
import { DateTimePipe } from '@shared/format/date-time.pipe';
import { TimeTitlePipe } from '@shared/format/time-title.pipe';
import { type ConfirmDialogData, confirmInDialog } from '@shared/ui/confirm-dialog';
import { ErrorText } from '@shared/ui/error-text';
import { filter } from 'rxjs';
import { type ResourceRow, resourceRow } from './resource-row';
import { ResourcesStore } from './resources.store';
import { UploadsStore } from './uploads.store';

export const RESOURCE_CREATOR_FILTERS: readonly ResourceCreatorFilter[] = ['all', 'user', 'job'];

@Component({
  selector: 'tf-resources-page',
  imports: [
    BytesPipe,
    DateTimePipe,
    ErrorText,
    MatButton,
    MatIcon,
    MatIconButton,
    MatProgressBar,
    RouterLink,
    TimeTitlePipe,
  ],
  templateUrl: './resources-page.html',
  styleUrl: './resources-page.scss',
})
export default class ResourcesPage {
  protected readonly store = inject(ResourcesStore);
  protected readonly uploads = inject(UploadsStore);
  private readonly dialog = inject(MatDialog);
  private readonly rootUrl = inject(ApiConfiguration).rootUrl;

  protected readonly creatorFilters = RESOURCE_CREATOR_FILTERS;
  protected readonly ttl = RESOURCE_TTL_DAYS;
  protected readonly ttlDays = signal<number>(RESOURCE_TTL_DAYS.default);
  protected readonly shortId = shortJobId;

  protected readonly rows = computed<readonly ResourceRow[]>(() => {
    const deleting = new Set(this.store.deleting());
    return this.store
      .items()
      .map((resource) => resourceRow(resource, (id) => this.contentUrl(id), deleting));
  });

  protected onSearch(event: Event): void {
    this.store.search((event.target as HTMLInputElement).value);
  }

  protected onTtl(event: Event): void {
    const input = event.target as HTMLInputElement;
    const value = Math.round(input.valueAsNumber);
    const days = Number.isFinite(value)
      ? Math.min(RESOURCE_TTL_DAYS.max, Math.max(RESOURCE_TTL_DAYS.min, value))
      : RESOURCE_TTL_DAYS.default;
    this.ttlDays.set(days);
    input.valueAsNumber = days;
  }

  protected onFiles(event: Event): void {
    const input = event.target as HTMLInputElement;
    for (const file of Array.from(input.files ?? [])) {
      this.uploads.start({ kind: 'file', name: file.name, file }, this.ttlDays());
    }
    input.value = '';
  }

  protected onDirectory(event: Event): void {
    const input = event.target as HTMLInputElement;
    const files = Array.from(input.files ?? []);
    input.value = '';
    const first = files[0]?.webkitRelativePath ?? '';
    const name = first.slice(0, Math.max(0, first.indexOf('/')));
    const entries: DirectoryFile[] = files
      .map((file) => ({ path: file.webkitRelativePath.slice(name.length + 1), file }))
      .filter(({ path }) => path !== '')
      .sort((a, b) => (a.path < b.path ? -1 : a.path > b.path ? 1 : 0));
    if (name !== '') {
      this.uploads.start({ kind: 'directory', name, files: entries }, this.ttlDays());
    }
  }

  protected remove(row: ResourceRow): void {
    const data: ConfirmDialogData = {
      title: $localize`:@@resources.delete.title:Удалить ресурс «${row.name}:name:»?`,
      message: $localize`:@@resources.delete.message:Файл удалится из хранилища. Job-ы, которые уже его скачали, это не затронет.`,
      confirm: $localize`:@@resources.delete.confirm:Удалить`,
    };
    confirmInDialog(this.dialog, data)
      .pipe(filter(Boolean))
      .subscribe(() => {
        this.store.remove(row.id);
      });
  }

  private contentUrl(id: string): string {
    return `${this.rootUrl}${fillPath(downloadResourceContent.PATH, { resourceId: id })}`;
  }
}
