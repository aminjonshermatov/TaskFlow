import { Component, computed, inject } from '@angular/core';
import { MatButton, MatIconButton } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatIcon } from '@angular/material/icon';
import { MatProgressBar } from '@angular/material/progress-bar';
import { RouterLink } from '@angular/router';
import { shortJobId } from '@entities/job/model/job';
import { RESOURCE_CONTENT_URL } from '@entities/resource/data/resource-links';
import type { ResourceCreatorFilter } from '@entities/resource/model/resource';
import { BytesPipe } from '@shared/format/bytes.pipe';
import { NumberPipe } from '@shared/format/number.pipe';
import { DateTimePipe } from '@shared/format/date-time.pipe';
import { TimeTitlePipe } from '@shared/format/time-title.pipe';
import { type ConfirmDialogData, confirmInDialog } from '@shared/ui/confirm-dialog';
import { ErrorText } from '@shared/ui/error-text';
import { filter } from 'rxjs';
import { type AddResourceResult, AddResourceDialog } from './add-resource-dialog';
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
    NumberPipe,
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
  private readonly contentUrl = inject(RESOURCE_CONTENT_URL);

  protected readonly creatorFilters = RESOURCE_CREATOR_FILTERS;
  protected readonly shortId = shortJobId;

  protected readonly rows = computed<readonly ResourceRow[]>(() => {
    const deleting = new Set(this.store.deleting());
    return this.store.items().map((resource) => resourceRow(resource, this.contentUrl, deleting));
  });

  protected onSearch(event: Event): void {
    this.store.search((event.target as HTMLInputElement).value);
  }

  protected addResource(): void {
    this.dialog
      .open<AddResourceDialog, unknown, AddResourceResult>(AddResourceDialog, {
        autoFocus: 'dialog',
        restoreFocus: true,
      })
      .afterClosed()
      .pipe(filter((result) => result !== undefined))
      .subscribe(({ source, ttlDays }) => {
        this.uploads.start(source, ttlDays);
      });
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
}
