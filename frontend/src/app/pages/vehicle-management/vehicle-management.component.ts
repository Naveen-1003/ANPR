import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { syncQueryParam } from '../../shared/url-state';
import {
  ArrowLeft,
  Car,
  Clock,
  Download,
  LayoutGrid,
  List,
  LucideAngularModule,
  Power,
  Search,
} from 'lucide-angular';
import { CalendarDay, CalendarEvent, InsideBand, InsideSummary, VehicleInside } from '../../models';
import { AnprApiService } from '../../services/anpr-api.service';
import { AuthService } from '../../services/auth.service';
import { AppStore } from '../../services/app-store.service';
import { PlateBadgeComponent } from '../../components/plate-badge/plate-badge.component';
import { StatCardComponent } from '../../components/stat-card/stat-card.component';
import { VehicleIllustrationComponent } from '../../components/vehicle-illustration/vehicle-illustration.component';
import { IstDatePipe, IstDateTimePipe, IstTimePipe, MinutesPipe } from '../../shared/ist.pipes';
import { formatIstDateTime, formatIstTime, istDateKey } from '../../shared/ist';

type TimeFilter = 'All' | 'Under 1 hour' | '1 to 10 hours' | 'Over 10 hours';

const BAND_OF: Record<TimeFilter, InsideBand> = {
  All: 'all',
  'Under 1 hour': 'under1h',
  '1 to 10 hours': '1to10h',
  'Over 10 hours': 'over10h',
};

const MONTH_NAMES = [
  'January', 'February', 'March', 'April', 'May', 'June',
  'July', 'August', 'September', 'October', 'November', 'December',
];

@Component({
  selector: 'app-vehicle-management',
  standalone: true,
  imports: [
    CommonModule,
    FormsModule,
    RouterLink,
    LucideAngularModule,
    StatCardComponent,
    PlateBadgeComponent,
    VehicleIllustrationComponent,
    IstDatePipe,
    IstDateTimePipe,
    IstTimePipe,
    MinutesPipe,
  ],
  templateUrl: './vehicle-management.component.html',
  styleUrl: './vehicle-management.component.scss',
})
export class VehicleManagementComponent {
  readonly auth = inject(AuthService);
  readonly store = inject(AppStore);
  private readonly api = inject(AnprApiService);

  readonly viewMode = signal<'grid' | 'list'>('grid');
  /** what the box shows right now */
  readonly searchQuery = signal<string>('');
  /** the debounced value actually sent to the server */
  private readonly appliedSearch = signal<string>('');
  readonly timeFilter = signal<TimeFilter>('All');
  readonly page = signal<number>(1);

  // server data
  readonly vehicles = signal<VehicleInside[]>([]);
  readonly total = signal<number>(0);
  readonly summary = signal<InsideSummary>({ total: 0, longStay: 0, averageMinutes: 0 });
  readonly loading = signal<boolean>(false);
  readonly loadError = signal<string>('');

  readonly pageSize = computed(() => (this.viewMode() === 'grid' ? 24 : 25));
  readonly totalPages = computed(() => Math.max(1, Math.ceil(this.total() / this.pageSize())));

  // Detail & Exit/Delete modals
  readonly selectedVehicle = signal<VehicleInside | null>(null);
  readonly exitConfirmVehicle = signal<VehicleInside | null>(null);
  readonly deleteConfirmVehicle = signal<VehicleInside | null>(null);
  readonly busy = signal<boolean>(false);

  // modal calendar (month 1-12, IST)
  readonly modalCalYear = signal<number>(Number(istDateKey().slice(0, 4)));
  readonly modalCalMonth = signal<number>(Number(istDateKey().slice(5, 7)));
  readonly calDays = signal<CalendarDay[]>([]);
  readonly selectedDay = signal<string | null>(null);
  readonly dayEvents = signal<CalendarEvent[]>([]);

  readonly icons = { ArrowLeft, Car, Clock, Download, Search, LayoutGrid, List, Power };

  readonly modalCalendarData = computed(() => {
    const year = this.modalCalYear();
    const month = this.modalCalMonth() - 1;
    const daysInMonth = new Date(year, month + 1, 0).getDate();
    const firstDow = new Date(year, month, 1).getDay();
    const byDay = new Map<number, CalendarDay>();
    for (const d of this.calDays()) byDay.set(Number(d.date.slice(8, 10)), d);

    const cells: Array<{ day: number | null; date: string; entries: number; exits: number }> = [];
    for (let i = 0; i < firstDow; i++) cells.push({ day: null, date: '', entries: 0, exits: 0 });
    for (let d = 1; d <= daysInMonth; d++) {
      const c = byDay.get(d);
      const date = `${year}-${String(month + 1).padStart(2, '0')}-${String(d).padStart(2, '0')}`;
      cells.push({ day: d, date, entries: c?.entries ?? 0, exits: c?.exits ?? 0 });
    }
    const totalCount = this.calDays().reduce((s, d) => s + d.entries + d.exits, 0);
    return { label: `${MONTH_NAMES[month]} ${year}`, cells, totalCount };
  });

  private requestId = 0;
  private calRequestId = 0;
  private searchTimer: ReturnType<typeof setTimeout> | null = null;

  constructor() {
    syncQueryParam(this.viewMode, 'view', ['grid', 'list'] as const, 'grid');
    // load / reload: when ready, a filter or page changes, or the live "inside" counter ticks
    effect(() => {
      const ready = this.store.ready();
      const search = this.appliedSearch();
      const band = BAND_OF[this.timeFilter()];
      const page = this.page();
      const pageSize = this.pageSize();
      this.store.insideTick();
      if (ready) untracked(() => this.load(search, band, page, pageSize));
    });
  }

  private load(search: string, band: InsideBand, page: number, pageSize: number): void {
    const id = ++this.requestId;
    this.loading.set(true);
    this.api.getVehiclesInside({ search, band, page, pageSize }).subscribe({
      next: (res) => {
        if (id !== this.requestId) return;
        this.vehicles.set(res.items);
        this.total.set(res.total);
        this.summary.set(res.summary);
        this.loading.set(false);
        this.loadError.set('');
        // the page vanished (e.g. last vehicle on it left): go back one page
        if (res.items.length === 0 && res.total > 0 && page > 1) this.page.set(page - 1);
      },
      error: (err) => {
        if (id !== this.requestId) return;
        this.loading.set(false);
        this.loadError.set('Could not load vehicles.');
        this.store.showError(err);
      },
    });
  }

  private reload(): void {
    this.load(this.appliedSearch(), BAND_OF[this.timeFilter()], this.page(), this.pageSize());
    void this.store.refreshCounts();
  }

  // ---- filters
  onSearchInput(value: string): void {
    this.searchQuery.set(value);
    if (this.searchTimer) clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => {
      this.page.set(1);
      this.appliedSearch.set(value.trim());
    }, 300);
  }

  onTimeFilter(value: TimeFilter): void {
    this.timeFilter.set(value);
    this.page.set(1);
  }

  setView(mode: 'grid' | 'list'): void {
    if (this.viewMode() === mode) return;
    this.viewMode.set(mode);
    this.page.set(1);
  }

  goToPage(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.totalPages()));
  }

  resetInsideFilters(): void {
    if (this.searchTimer) clearTimeout(this.searchTimer);
    this.searchQuery.set('');
    this.appliedSearch.set('');
    this.timeFilter.set('All');
    this.page.set(1);
  }

  /** Small CSV of the vehicles on the current page (the full history export lives in Entry / Exit History). */
  exportInsideCsv(): void {
    const hour12 = this.store.systemSettings().timeFormat !== '24-hour';
    const esc = (s: string) => `"${String(s).replace(/"/g, '""')}"`;
    const rows = [['Vehicle number', 'Entered at (IST)', 'Entry gate', 'Entry camera', 'Minutes inside', 'Long stay']];
    for (const v of this.vehicles()) {
      rows.push([v.vehicleNumber, formatIstDateTime(v.enteredAt, hour12), v.entryGate, v.entryCamera, String(v.minutesInside), v.isLongStay ? 'Yes' : 'No']);
    }
    const csv = rows.map((r) => r.map(esc).join(',')).join('\r\n');
    const url = URL.createObjectURL(new Blob(['\ufeff' + csv], { type: 'text/csv;charset=utf-8' }));
    const a = document.createElement('a');
    a.href = url;
    a.download = `vehicles-inside-${istDateKey()}.csv`;
    a.click();
    URL.revokeObjectURL(url);
  }

  // ---- detail modal + calendar
  openVehicleDetail(v: VehicleInside): void {
    this.modalCalYear.set(Number(istDateKey().slice(0, 4)));
    this.modalCalMonth.set(Number(istDateKey().slice(5, 7)));
    this.selectedDay.set(null);
    this.dayEvents.set([]);
    this.selectedVehicle.set(v);
    this.loadCalendar();
  }

  closeDetail(): void {
    this.selectedVehicle.set(null);
    this.calDays.set([]);
  }

  private loadCalendar(): void {
    const v = this.selectedVehicle();
    if (!v) return;
    const id = ++this.calRequestId;
    this.api.getHistoryCalendar(this.modalCalYear(), this.modalCalMonth(), v.vehicleNumber).subscribe({
      next: (days) => { if (id === this.calRequestId) this.calDays.set(days); },
      error: (err) => { if (id === this.calRequestId) { this.calDays.set([]); this.store.showError(err); } },
    });
  }

  shiftModalMonth(delta: number): void {
    let m = this.modalCalMonth() + delta;
    let y = this.modalCalYear();
    if (m < 1) { m = 12; y--; } else if (m > 12) { m = 1; y++; }
    this.modalCalMonth.set(m);
    this.modalCalYear.set(y);
    this.selectedDay.set(null);
    this.dayEvents.set([]);
    this.calDays.set([]);
    this.loadCalendar();
  }

  selectDay(cell: { day: number | null; date: string; entries: number; exits: number }): void {
    const v = this.selectedVehicle();
    if (!v || cell.day === null || (cell.entries === 0 && cell.exits === 0)) return;
    this.selectedDay.set(cell.date);
    this.dayEvents.set([]);
    this.api.getHistoryDay(cell.date, v.vehicleNumber).subscribe({
      next: (res) => { if (this.selectedDay() === cell.date) this.dayEvents.set(res.events); },
      error: (err) => this.store.showError(err),
    });
  }

  timeLabel(iso: string): string {
    return formatIstTime(iso, this.store.systemSettings().timeFormat !== '24-hour');
  }

  // ---- mutations
  confirmExit(): void {
    const target = this.exitConfirmVehicle();
    if (!target || this.busy()) return;
    this.busy.set(true);
    this.api.recordExit(target.id).subscribe({
      next: () => {
        this.busy.set(false);
        this.exitConfirmVehicle.set(null);
        if (this.selectedVehicle()?.id === target.id) this.closeDetail();
        this.store.showToast(`Exit recorded for ${target.vehicleNumber}`);
        this.reload();
      },
      error: (err) => {
        this.busy.set(false);
        this.exitConfirmVehicle.set(null);
        this.store.showError(err);
        this.reload();
      },
    });
  }

  confirmDeleteVehicle(): void {
    const target = this.deleteConfirmVehicle();
    if (!target || this.busy()) return;
    this.busy.set(true);
    this.api.deleteVehicleInside(target.id).subscribe({
      next: () => {
        this.busy.set(false);
        this.deleteConfirmVehicle.set(null);
        if (this.selectedVehicle()?.id === target.id) this.closeDetail();
        this.store.showToast(`Removed ${target.vehicleNumber} from Vehicles Inside`);
        this.reload();
      },
      error: (err) => {
        this.busy.set(false);
        this.deleteConfirmVehicle.set(null);
        this.store.showError(err);
      },
    });
  }
}
