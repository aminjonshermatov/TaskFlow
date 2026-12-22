import { Pipe, type PipeTransform, inject } from '@angular/core';
import { FORMAT_NUMBER } from './number';

@Pipe({ name: 'tfNumber' })
export class NumberPipe implements PipeTransform {
  private readonly format = inject(FORMAT_NUMBER);

  transform(value: number): string {
    return this.format(value);
  }
}
