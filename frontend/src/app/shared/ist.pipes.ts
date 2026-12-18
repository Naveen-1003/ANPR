import { Pipe, PipeTransform, inject } from '@angular/core';
import { AppStore } from '../services/app-store.service';
import { formatIstDate, formatIstDateTime, formatIstShort, formatIstTime, formatMinutes } from './ist';

/** {{ iso | istDateTime }} -> "07 Dec 2026, 02:24 PM" (respects the 12/24-hour setting). */
@Pipe({ name: 'istDateTime', standalone: true, pure: false })
export class IstDateTimePipe implements PipeTransform {
  private readonly store = inject(AppStore);
  transform(v: string | null | undefined): string { return formatIstDateTime(v, this.store.settings().timeFormat !== '24-hour'); }
}

/** {{ iso | istShort }} -> "18 Dec, 10:06 AM" */
@Pipe({ name: 'istShort', standalone: true, pure: false })
export class IstShortPipe implements PipeTransform {
  private readonly store = inject(AppStore);
  transform(v: string | null | undefined): string { return formatIstShort(v, this.store.settings().timeFormat !== '24-hour'); }
}

@Pipe({ name: 'istTime', standalone: true, pure: false })
export class IstTimePipe implements PipeTransform {
  private readonly store = inject(AppStore);
  transform(v: string | null | undefined): string { return formatIstTime(v, this.store.settings().timeFormat !== '24-hour'); }
}

@Pipe({ name: 'istDate', standalone: true })
export class IstDatePipe implements PipeTransform {
  transform(v: string | null | undefined): string { return formatIstDate(v); }
}

/** {{ 135 | minutes }} -> "2 h 15 m" */
@Pipe({ name: 'minutes', standalone: true })
export class MinutesPipe implements PipeTransform {
  transform(v: number | null | undefined): string { return formatMinutes(v ?? 0); }
}
