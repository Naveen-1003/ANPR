import { Component, DestroyRef, ElementRef, OnDestroy, OnInit, ViewChild, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { syncQueryParam } from '../../shared/url-state';
import { Chart, ChartConfiguration, registerables } from 'chart.js';
import { EMPTY, Observable, Subject, catchError, switchMap, tap } from 'rxjs';
import {
  ArrowDownLeft,
  ArrowUpRight,
  BarChart3,
  Calendar,
  Car,
  ChevronLeft,
  ChevronRight,
  Download,
  LucideAngularModule,
  Power,
  Search,
  Table2,
  Upload,
} from 'lucide-angular';
import { CalendarDay, DayEvents, HistoryAnalytics, HistoryQuery, ImportResult, ImportRow, ScanLog } from '../../models';
import { AnprApiService } from '../../services/anpr-api.service';
import { AuthService } from '../../services/auth.service';
import { AppStore, apiErrorMessage } from '../../services/app-store.service';
import { parseCsv } from '../../shared/csv';
import { istDateKey } from '../../shared/ist';
import { IstDateTimePipe, IstTimePipe, MinutesPipe } from '../../shared/ist.pipes';
import { SecureSrcDirective } from '../../shared/secure-src.directive';
import { PlateBadgeComponent } from '../../components/plate-badge/plate-badge.component';
import { VehicleIllustrationComponent } from '../../components/vehicle-illustration/vehicle-illustration.component';

Chart.register(...registerables);

type SortKey = NonNullable<HistoryQuery['sortBy']>;
type DatePreset = 'all' | 'today' | 'month' | 'lastMonth';

const MONTH_NAMES = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
const BAND_COLORS: Record<string, string> = { quick: '#10B981', half: '#3B82F6', full: '#2563EB', long: '#D97706' };
const PAGE_SIZE = 25;

const pad = (n: number) => String(n).padStart(2, '0');
const lastDayOf = (year: number, month: number) => new Date(year, month, 0).getDate(); // month 1-12

/** Current IST date as numbers. */
function istToday(): { y: number; m: number; d: number } {
  const [y, m, d] = istDateKey().split('-').map(Number);
  return { y, m, d };
}

function hourLabel(h: number): string {
  return h === 0 ? '12 AM' : h < 12 ? `${h} AM` : h === 12 ? '12 PM' : `${h - 12} PM`;
}

/** Pulls the value of a column (by header text) out of a CSV row. */
function colIndex(header: string[], ...names: string[]): number {
  const norm = header.map((h) => h.trim().toLowerCase());
  for (const n of names) {
    const i = norm.findIndex((h) => h === n.toLowerCase());
    if (i >= 0) return i;
  }
  return -1;
}

@Component({
  selector: 'app-access-logs',
  standalone: true,
  imports: [
    CommonModule,
    FormsModule,
    RouterLink,
    LucideAngularModule,
    PlateBadgeComponent,
    VehicleIllustrationComponent,
    SecureSrcDirective,
    IstDateTimePipe,
    IstTimePipe,
    MinutesPipe,
  ],
  templateUrl: './access-logs.component.html',
  styleUrl: './access-logs.component.scss',
})
export class AccessLogsComponent implements OnInit, OnDestroy {
  readonly auth = inject(AuthService);
  readonly store = inject(AppStore);
  private readonly api = inject(AnprApiService);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);

  private peakChart: Chart | null = null;
  private peakCanvas?: ElementRef<HTMLCanvasElement>;
  @ViewChild('peakHoursCanvas') set peakHoursCanvas(el: ElementRef<HTMLCanvasElement> | undefined) {
    this.peakCanvas = el;
    if (el) this.renderPeakChart();
    else {
      this.peakChart?.destroy();
      this.peakChart = null;
    }
  }

  readonly viewMode = signal<'table' | 'calendar'>('table');
  readonly showVisualise = signal<boolean>(false);
  readonly showExportModal = signal<boolean>(false);
  readonly showImportModal = signal<boolean>(false);
  readonly selectedRecord = signal<ScanLog | null>(null);
  readonly editingRecord = signal<ScanLog | null>(null);
  readonly deleteConfirmRecord = signal<ScanLog | null>(null);
  readonly busy = signal<boolean>(false);

  editPlate = '';
  editStatus: ScanLog['status'] = 'Completed';
  editNotes = '';

  // ---- filters (sent to the server)
  readonly datePreset = signal<DatePreset>('all');
  /** text in the search box (immediate) vs. the value actually sent (debounced) */
  readonly vehicleInput = signal<string>('');
  readonly vehicleFilter = signal<string>('');
  readonly typeFilter = signal<string>('All');
  readonly movementFilter = signal<'All' | 'Entry' | 'Exit'>('All');
  readonly statusFilter = signal<string>('All');
  readonly gateFilter = signal<string>('All');

  readonly sortKey = signal<SortKey>('enteredAt');
  readonly sortAsc = signal<boolean>(false);
  readonly page = signal<number>(1);

  // ---- table data
  readonly records = signal<ScanLog[]>([]);
  readonly total = signal<number>(0);
  readonly loading = signal<boolean>(false);
  readonly loadError = signal<string>('');
  readonly totalPages = computed(() => Math.max(1, Math.ceil(this.total() / PAGE_SIZE)));

  // ---- analytics
  readonly analytics = signal<HistoryAnalytics | null>(null);
  readonly analyticsLoading = signal<boolean>(false);
  readonly analyticsError = signal<string>('');

  // ---- calendar
  readonly calYear = signal<number>(istToday().y);
  readonly calMonth = signal<number>(istToday().m); // 1-12
  readonly calInput = signal<string>('');
  readonly calSearch = signal<string>('');
  readonly selectedDayKey = signal<string>('');
  readonly calDays = signal<CalendarDay[]>([]);
  readonly calLoading = signal<boolean>(false);
  readonly calError = signal<string>('');
  readonly dayData = signal<DayEvents | null>(null);
  readonly dayLoading = signal<boolean>(false);

  // ---- import
  readonly importedPreview = signal<ImportRow[]>([]);
  readonly importedFileName = signal<string>('');
  readonly importResult = signal<ImportResult | null>(null);

  readonly icons = { ArrowDownLeft, ArrowUpRight, BarChart3, Calendar, Car, ChevronLeft, ChevronRight, Download, Power, Search, Table2, Upload };

  /** labels of the date preset buttons, from the real current date */
  readonly presetLabels = computed(() => {
    const t = istToday();
    const prev = t.m === 1 ? { y: t.y - 1, m: 12 } : { y: t.y, m: t.m - 1 };
    const short = (m: number) => MONTH_NAMES[m - 1].slice(0, 3);
    return {
      today: `Today (${pad(t.d)} ${short(t.m)})`,
      month: `This Month (${short(t.m)} ${t.y})`,
      lastMonth: `Prev Month (${short(prev.m)} ${prev.y})`,
    };
  });

  /** filters only (no paging / sorting): used by analytics and export */
  private readonly filterQuery = computed<HistoryQuery>(() => {
    const { from, to } = this.dateRange(this.datePreset());
    return {
      search: this.vehicleFilter().trim() || undefined,
      from,
      to,
      vehicleType: this.typeFilter(),
      gateId: this.gateFilter(),
      movement: this.movementFilter(),
      status: this.statusFilter(),
    };
  });

  private readonly tableQuery = computed<HistoryQuery>(() => ({
    ...this.filterQuery(),
    sortBy: this.sortKey(),
    sortDir: this.sortAsc() ? 'asc' : 'desc',
    page: this.page(),
    pageSize: PAGE_SIZE,
  }));

  readonly calendarGrid = computed(() => {
    const year = this.calYear();
    const month = this.calMonth();
    const byDate = new Map(this.calDays().map((d) => [d.date, d]));
    const firstDow = new Date(year, month - 1, 1).getDay();
    const cells: Array<{ day: number | null; key: string; entries: number; exits: number }> = [];
    for (let i = 0; i < firstDow; i++) cells.push({ day: null, key: '', entries: 0, exits: 0 });
    for (let d = 1; d <= lastDayOf(year, month); d++) {
      const key = `${year}-${pad(month)}-${pad(d)}`;
      const c = byDate.get(key);
      cells.push({ day: d, key, entries: c?.entries ?? 0, exits: c?.exits ?? 0 });
    }
    return { label: `${MONTH_NAMES[month - 1]} ${year}`, cells };
  });

  readonly peakHourLabel = computed(() => {
    const a = this.analytics();
    return a && a.peakHour !== null && a.peakHourCount > 0 ? hourLabel(a.peakHour) : '—';
  });
  readonly durBands = computed(() => (this.analytics()?.durationBands ?? []).map((b) => ({ ...b, color: BAND_COLORS[b.key] ?? '#2563EB' })));

  // ---- request streams (switchMap cancels stale requests)
  private readonly table$ = new Subject<HistoryQuery>();
  private readonly analytics$ = new Subject<HistoryQuery>();
  private readonly cal$ = new Subject<{ y: number; m: number; s: string }>();
  private readonly day$ = new Subject<{ date: string; s: string }>();
  private searchTimer: ReturnType<typeof setTimeout> | null = null;
  private calTimer: ReturnType<typeof setTimeout> | null = null;

  constructor() {
    syncQueryParam(this.viewMode, 'view', ['table', 'calendar'] as const, 'table');
    const guard = <T>(src: Observable<T>, loading: { set(v: boolean): void }, error: { set(v: string): void }) =>
      src.pipe(
        tap(() => { loading.set(false); error.set(''); }),
        catchError((err) => { loading.set(false); error.set(apiErrorMessage(err, 'Could not load data.')); return EMPTY; })
      );

    // each inner stream catches its own errors so the outer one survives
    this.table$
      .pipe(
        switchMap((q) => guard(this.api.getHistory(q), this.loading, this.loadError)),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe((res) => {
        this.records.set(res.items);
        this.total.set(res.total);
        if (res.items.length === 0 && res.total > 0 && this.page() > 1) this.page.set(Math.max(1, Math.ceil(res.total / PAGE_SIZE)));
      });

    this.analytics$
      .pipe(
        switchMap((q) => guard(this.api.getHistoryAnalytics(q), this.analyticsLoading, this.analyticsError)),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe((a) => {
        this.analytics.set(a);
        setTimeout(() => this.renderPeakChart());
      });

    this.cal$
      .pipe(
        switchMap((c) => guard(this.api.getHistoryCalendar(c.y, c.m, c.s || undefined), this.calLoading, this.calError)),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe((d) => this.calDays.set(d));

    this.day$
      .pipe(
        switchMap((d) =>
          this.api.getHistoryDay(d.date, d.s || undefined).pipe(
            catchError((err) => { this.dayLoading.set(false); this.store.showError(err); return EMPTY; })
          )
        ),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe((d) => { this.dayData.set(d); this.dayLoading.set(false); });

    // load when the service is ready, when filters / page / sort change, or when live data changes
    effect(() => {
      const ready = this.store.ready();
      this.store.insideTick();
      const q = this.tableQuery();
      const mode = this.viewMode();
      if (!ready || mode !== 'table') return;
      untracked(() => { this.loading.set(true); this.table$.next(q); });
    });

    effect(() => {
      const ready = this.store.ready();
      this.store.insideTick();
      const q = this.filterQuery();
      const show = this.showVisualise();
      if (!ready || !show || !this.auth.isAdmin()) return;
      untracked(() => { this.analyticsLoading.set(true); this.analytics$.next(q); });
    });

    effect(() => {
      const ready = this.store.ready();
      this.store.insideTick();
      const y = this.calYear();
      const m = this.calMonth();
      const s = this.calSearch();
      const mode = this.viewMode();
      if (!ready || mode !== 'calendar') return;
      untracked(() => { this.calLoading.set(true); this.cal$.next({ y, m, s }); });
    });

    effect(() => {
      const ready = this.store.ready();
      this.store.insideTick();
      const date = this.selectedDayKey();
      const s = this.calSearch();
      if (!ready || !date) return;
      untracked(() => { this.dayLoading.set(true); this.day$.next({ date, s }); });
    });
  }

  ngOnInit(): void {
    this.route.queryParamMap.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((params) => {
      const veh = params.get('vehicle');
      if (veh !== null) {
        this.vehicleInput.set(veh);
        this.vehicleFilter.set(veh);
        this.page.set(1);
      }
    });
  }

  ngOnDestroy(): void {
    this.peakChart?.destroy();
    if (this.searchTimer) clearTimeout(this.searchTimer);
    if (this.calTimer) clearTimeout(this.calTimer);
  }

  // ---- filter helpers
  private dateRange(p: DatePreset): { from?: string; to?: string } {
    const t = istToday();
    if (p === 'today') { const k = `${t.y}-${pad(t.m)}-${pad(t.d)}`; return { from: k, to: k }; }
    if (p === 'month') return { from: `${t.y}-${pad(t.m)}-01`, to: `${t.y}-${pad(t.m)}-${pad(lastDayOf(t.y, t.m))}` };
    if (p === 'lastMonth') {
      const y = t.m === 1 ? t.y - 1 : t.y;
      const m = t.m === 1 ? 12 : t.m - 1;
      return { from: `${y}-${pad(m)}-01`, to: `${y}-${pad(m)}-${pad(lastDayOf(y, m))}` };
    }
    return {};
  }

  setPreset(p: DatePreset): void { this.datePreset.set(p); this.page.set(1); }

  onSearchInput(value: string): void {
    this.vehicleInput.set(value);
    if (this.searchTimer) clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => { this.vehicleFilter.set(value); this.page.set(1); }, 300);
  }

  onCalSearchInput(value: string): void {
    this.calInput.set(value);
    if (this.calTimer) clearTimeout(this.calTimer);
    this.calTimer = setTimeout(() => this.calSearch.set(value.trim()), 300);
  }

  sortBy(key: SortKey): void {
    if (this.sortKey() === key) this.sortAsc.update((v) => !v);
    else { this.sortKey.set(key); this.sortAsc.set(true); }
    this.page.set(1);
  }

  goToPage(p: number): void {
    this.page.set(Math.min(Math.max(1, p), this.totalPages()));
  }

  resetFilters(): void {
    if (this.searchTimer) clearTimeout(this.searchTimer);
    this.datePreset.set('all');
    this.vehicleInput.set('');
    this.vehicleFilter.set('');
    this.typeFilter.set('All');
    this.movementFilter.set('All');
    this.statusFilter.set('All');
    this.gateFilter.set('All');
    this.calInput.set('');
    this.calSearch.set('');
    this.page.set(1);
  }

  toggleVisualise(): void {
    this.showVisualise.update((v) => !v);
  }

  shiftCalMonth(delta: number): void {
    let m = this.calMonth() + delta;
    let y = this.calYear();
    if (m < 1) { m = 12; y--; }
    else if (m > 12) { m = 1; y++; }
    this.calMonth.set(m);
    this.calYear.set(y);
    this.selectedDayKey.set('');
    this.dayData.set(null);
  }

  selectDay(key: string): void {
    this.dayData.set(null);
    this.selectedDayKey.set(key);
  }

  // ---- export (server generates the CSV)
  private download(q: HistoryQuery, filename: string): void {
    this.busy.set(true);
    this.api.exportHistoryCsv(q).subscribe({
      next: (blob) => {
        this.busy.set(false);
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = filename;
        document.body.appendChild(a);
        a.click();
        a.remove();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
        this.store.showToast('Export downloaded');
      },
      error: (err) => { this.busy.set(false); this.store.showError(err); },
    });
  }

  exportCsv(): void {
    this.download(this.filterQuery(), 'entry_exit_history.csv');
    this.showExportModal.set(false);
  }

  exportSelectedDay(): void {
    const key = this.selectedDayKey();
    if (!key) return;
    this.download({ from: key, to: key, search: this.calSearch() || undefined }, `gate_log_${key}.csv`);
  }

  // ---- import (parse in the browser, the server validates and stores)
  onCsvFileSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;
    this.importResult.set(null);
    const reader = new FileReader();
    reader.onload = () => {
      const parsed = this.rowsFromCsv(String(reader.result || ''));
      this.importedPreview.set(parsed);
      this.importedFileName.set(file.name);
      if (!parsed.length) this.store.showToast('CSV file had no readable data rows.');
    };
    reader.readAsText(file);
    input.value = '';
  }

  private rowsFromCsv(text: string): ImportRow[] {
    const rows = parseCsv(text);
    if (rows.length < 2) return [];
    const h = rows[0];
    const idx = {
      plate: colIndex(h, 'Vehicle number'),
      entered: colIndex(h, 'Entered at (IST)', 'Entered at'),
      left: colIndex(h, 'Left at (IST)', 'Left at'),
      entryGate: colIndex(h, 'Entry gate'),
      exitGate: colIndex(h, 'Exit gate'),
      status: colIndex(h, 'Status'),
      notes: colIndex(h, 'Notes'),
    };
    if (idx.plate < 0) return [];
    const val = (r: string[], i: number): string | null => {
      if (i < 0) return null;
      const v = (r[i] ?? '').trim();
      return v === '' || v === '-' || v === '—' ? null : v;
    };
    const out: ImportRow[] = [];
    for (const r of rows.slice(1)) {
      const plate = val(r, idx.plate);
      if (!plate) continue;
      const left = val(r, idx.left);
      out.push({
        vehicleNumber: plate,
        enteredAt: val(r, idx.entered),
        leftAt: left && left.toLowerCase() === 'still inside' ? null : left,
        entryGate: val(r, idx.entryGate),
        exitGate: val(r, idx.exitGate),
        status: val(r, idx.status),
        notes: val(r, idx.notes),
      });
    }
    return out;
  }

  closeImport(): void {
    this.showImportModal.set(false);
    this.importedPreview.set([]);
    this.importedFileName.set('');
    this.importResult.set(null);
  }

  commitCsvImport(): void {
    if (!this.auth.isAdmin() || this.busy()) return;
    const rows = this.importedPreview();
    if (!rows.length) return;
    this.busy.set(true);
    this.api.importHistory(rows).subscribe({
      next: (res) => {
        this.busy.set(false);
        this.importResult.set(res);
        this.importedPreview.set([]);
        this.importedFileName.set('');
        this.store.showToast(`Imported ${res.imported} record(s), skipped ${res.skipped}`);
        this.refreshAfterChange();
      },
      error: (err) => { this.busy.set(false); this.store.showError(err); },
    });
  }

  // ---- edit / delete
  openEditRecord(r: ScanLog): void {
    if (!this.auth.isAdmin()) return;
    this.editingRecord.set(r);
    this.editPlate = r.vehicleNumber;
    this.editStatus = r.status;
    this.editNotes = r.notes ?? '';
  }

  saveEditedRecord(): void {
    const target = this.editingRecord();
    if (!target || !this.auth.isAdmin() || this.busy()) return;
    this.busy.set(true);
    this.api.updateHistoryRecord(target.id, { vehicleNumber: this.editPlate, status: this.editStatus, notes: this.editNotes }).subscribe({
      next: () => {
        this.busy.set(false);
        this.editingRecord.set(null);
        if (this.selectedRecord()?.id === target.id) this.selectedRecord.set(null);
        this.store.showToast('Record updated');
        this.refreshAfterChange();
      },
      error: (err) => { this.busy.set(false); this.store.showError(err); },
    });
  }

  confirmDeleteRecord(): void {
    const target = this.deleteConfirmRecord();
    if (!target || !this.auth.isAdmin() || this.busy()) return;
    this.busy.set(true);
    this.api.deleteHistoryRecord(target.id).subscribe({
      next: () => {
        this.busy.set(false);
        this.deleteConfirmRecord.set(null);
        if (this.selectedRecord()?.id === target.id) this.selectedRecord.set(null);
        this.store.showToast('Record deleted');
        this.refreshAfterChange();
      },
      error: (err) => { this.busy.set(false); this.store.showError(err); },
    });
  }

  /** after a change: re-ask the server for whatever is on screen (bumps nothing shared, just re-sends the queries) */
  private refreshAfterChange(): void {
    void this.store.refreshCounts();
    this.loading.set(true);
    this.table$.next(this.tableQuery());
    if (this.showVisualise() && this.auth.isAdmin()) this.analytics$.next(this.filterQuery());
    if (this.viewMode() === 'calendar') {
      this.cal$.next({ y: this.calYear(), m: this.calMonth(), s: this.calSearch() });
      if (this.selectedDayKey()) this.day$.next({ date: this.selectedDayKey(), s: this.calSearch() });
    }
  }

  // ---- chart (entries per IST hour, from the server histogram)
  private renderPeakChart(): void {
    const canvas = this.peakCanvas?.nativeElement;
    const a = this.analytics();
    if (!canvas || !a) return;
    this.peakChart?.destroy();
    const config: ChartConfiguration<'bar'> = {
      type: 'bar',
      data: {
        labels: Array.from({ length: 24 }, (_, h) => (h % 3 === 0 ? hourLabel(h) : String(h))),
        datasets: [{ label: 'Entries', data: a.hoursHistogram, backgroundColor: '#10B981', borderRadius: 4 }],
      },
      options: {
        responsive: true,
        maintainAspectRatio: false,
        plugins: { legend: { display: false } },
        scales: {
          x: { grid: { display: false }, ticks: { color: '#64748B', font: { size: 10 }, maxRotation: 0 } },
          y: { beginAtZero: true, grid: { color: '#F1F5F9' }, border: { display: false }, ticks: { precision: 0, color: '#64748B', font: { size: 11 } } },
        },
      },
    };
    this.peakChart = new Chart(canvas, config);
  }
}
