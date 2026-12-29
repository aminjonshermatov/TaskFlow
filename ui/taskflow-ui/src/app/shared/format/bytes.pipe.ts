import { Pipe, type PipeTransform, inject } from '@angular/core';
import { FORMAT_BYTES } from './bytes';

@Pipe({ name: 'tfBytes' })
export class BytesPipe implements PipeTransform {
  private readonly format = inject(FORMAT_BYTES);

  transform(value: number | null): string {
    return value === null ? '' : this.format(value);
  }
}
