import {
  AfterViewInit,
  Component,
  ElementRef,
  OnDestroy,
  ViewChild,
  computed,
  effect,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterLink } from '@angular/router';
import { syncQueryParam } from '../../shared/url-state';
import { Chart, ChartConfiguration, registerables } from 'chart.js';
import { AlertTriangle, ArrowRight, Car, Edit3, LucideAngularModule, Radio } from 'lucide-angular';
import { StatCardComponent } from '../../components/stat-card/stat-card.component';
import { AnprApiService } from '../../services/anpr-api.service';
import { AppStore } from '../../services/app-store.service';
import { DashboardSummary } from '../../models';
import { IstTimePipe } from '../../shared/ist.pipes';

Chart.register(...registerables);

export type DashboardRange = 'Today' | 'Last 7 days' | 'Last 30 days';

const RANGE_KEY: Record<DashboardRange, 'today' | '7d' | '30d'> = {
  Today: 'today',
  'Last 7 days': '7d',
  'Last 30 days': '30d',
};

@Component({
  selector: 'app-overview',
  standalone: true,
  imports: [CommonModule, RouterLink, LucideAngularModule, StatCardComponent, IstTimePipe],
  templateUrl: './overview.component.html',
  styleUrl: './overview.component.scss',
})
export class OverviewComponent implements AfterViewInit, OnDestroy {
  readonly store = inject(AppStore);
  private readonly api = inject(AnprApiService);

  @ViewChild('movementCanvas') movementCanvas?: ElementRef<HTMLCanvasElement>;
  private chart: Chart | null = null;
  private viewReady = false;
  private seq = 0;

  readonly selectedRange = signal<DashboardRange>('Today');
  readonly ranges: DashboardRange[] = ['Today', 'Last 7 days', 'Last 30 days'];
  readonly summary = signal<DashboardSummary | null>(null);
  readonly loading = signal(false);
  readonly loadError = signal('');

  readonly icons = { Radio, AlertTriangle, Car, Edit3, ArrowRight };

  readonly totalEntries = computed(() => (this.summary()?.totalEntries ?? 0).toLocaleString('en-IN'));
  readonly totalExits = computed(() => (this.summary()?.totalExits ?? 0).toLocaleString('en-IN'));
  readonly insideNow = computed(() => this.summary()?.insideCount ?? this.store.insideCount());

  readonly activeCamerasLabel = computed(() => {
    const s = this.summary();
    return s ? `${s.camerasOnline} of ${s.camerasTotal} online` : '-';
  });

  readonly activeCamerasSub = computed(() => {
    const s = this.summary();
    if (!s) return '';
    if (s.camerasTotal === 0) return 'No cameras added yet';
    return s.camerasOnline === s.camerasTotal
      ? 'All cameras online'
      : `${s.camerasTotal - s.camerasOnline} camera offline`;
  });

  readonly insideSub = computed(() => {
    const s = this.summary();
    return s ? `${s.longStayCount} marked Long stay (>${s.longStayHours} hrs)` : '';
  });

  readonly recentEntries = computed(() => this.summary()?.recentEntries ?? []);
  readonly recentExits = computed(() => this.summary()?.recentExits ?? []);

  constructor() {
    syncQueryParam(this.selectedRange, 'range', ['Today', 'Last 7 days', 'Last 30 days'] as const, 'Today', { 'Last 7 days': '7d', 'Last 30 days': '30d' });
    effect(() => {
      if (!this.store.ready()) return;
      this.store.scanTick();
      this.store.insideTick();
      this.store.refreshTick();
      const range = this.selectedRange();
      untracked(() => this.load(range));
    });
  }

  private load(range: DashboardRange): void {
    const seq = ++this.seq;
    // show the last known numbers immediately (if any) and refresh them in the background
    const cached = this.store.cachedDashboard(RANGE_KEY[range]);
    if (cached) {
      this.summary.set(cached);
      this.loading.set(false);
      this.renderChart();
    } else {
      this.loading.set(true);
    }
    this.api.getDashboard(RANGE_KEY[range]).subscribe({
      next: (s) => {
        if (seq !== this.seq) return;
        this.store.cacheDashboard(RANGE_KEY[range], s);
        this.summary.set(s);
        this.loading.set(false);
        this.loadError.set('');
        this.renderChart();
      },
      error: (err) => {
        if (seq !== this.seq) return;
        this.loading.set(false);
        this.loadError.set('Could not load the dashboard.');
        this.store.showError(err);
      },
    });
  }

  ngAfterViewInit(): void {
    this.viewReady = true;
    this.renderChart();
  }

  ngOnDestroy(): void {
    this.chart?.destroy();
  }

  setRange(range: DashboardRange): void {
    this.selectedRange.set(range);
  }

  private renderChart(): void {
    const canvas = this.movementCanvas?.nativeElement;
    const s = this.summary();
    if (!canvas || !this.viewReady || !s) return;

    const labels = s.chart.labels;
    const entries = s.chart.entries;
    const exits = s.chart.exits;

    if (this.chart) {
      this.chart.destroy();
    }

    const config: ChartConfiguration<'bar'> = {
      type: 'bar',
      data: {
        labels,
        datasets: [
          {
            label: 'Entry',
            data: entries,
            backgroundColor: '#10B981',
            borderRadius: 6,
            barPercentage: 0.65,
            categoryPercentage: 0.45,
          },
          {
            label: 'Exit',
            data: exits,
            backgroundColor: '#2563EB',
            borderRadius: 6,
            barPercentage: 0.65,
            categoryPercentage: 0.45,
          },
        ],
      },
      options: {
        responsive: true,
        maintainAspectRatio: false,
        plugins: {
          legend: { display: false },
          tooltip: {
            backgroundColor: '#0F172A',
            padding: 10,
            cornerRadius: 8,
          },
        },
        scales: {
          x: {
            grid: { display: false },
            ticks: { color: '#475569', font: { family: 'Inter', size: 12 } },
          },
          y: {
            beginAtZero: true,
            grid: { color: '#F1F5F9' },
            border: { display: false },
            ticks: { color: '#64748B', font: { family: 'Inter', size: 11 } },
          },
        },
      },
    };

    this.chart = new Chart(canvas, config);
  }
}
