import { Component, OnInit, computed, effect, inject, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subject, debounceTime, of, switchMap, catchError } from 'rxjs';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { syncQueryParam } from '../../shared/url-state';
import {
  AlertTriangle,
  ArrowDownLeft,
  ArrowUpRight,
  CheckCircle2,
  Clock,
  Keyboard,
  LucideAngularModule,
  Pencil,
  Power,
  X,
} from 'lucide-angular';
import {
  UnrecognizedPlateCapture,
  UnrecognizedStatus,
  VehicleInside,
  UnrecognizedCounts,
  VehicleStyle,
} from '../../models';
import { AnprApiService } from '../../services/anpr-api.service';
import { AuthService } from '../../services/auth.service';
import { AppStore, apiErrorMessage } from '../../services/app-store.service';
import { IstDateTimePipe, IstTimePipe, MinutesPipe } from '../../shared/ist.pipes';
import { SecureSrcDirective } from '../../shared/secure-src.directive';
import { StatCardComponent } from '../../components/stat-card/stat-card.component';
import { VehicleIllustrationComponent } from '../../components/vehicle-illustration/vehicle-illustration.component';

type AlertsSectionTab = 'unclear' | 'manual';

interface ManualPreview {
  movement: 'Entry' | 'Exit';
  insideId: number | null;
  vehicleNumber: string;
  vehicleStyle: VehicleStyle | null;
  minutesInside: number | null;
}

@Component({
  selector: 'app-alerts',
  standalone: true,
  imports: [
    CommonModule,
    FormsModule,
    RouterLink,
    LucideAngularModule,
    StatCardComponent,
    VehicleIllustrationComponent,
    SecureSrcDirective,
    IstDateTimePipe,
    IstTimePipe,
    MinutesPipe,
  ],
  templateUrl: './alerts.component.html',
  styleUrl: './alerts.component.scss',
})
export class AlertsComponent implements OnInit {
  readonly auth = inject(AuthService);
  readonly store = inject(AppStore);
  private readonly api = inject(AnprApiService);
  private readonly route = inject(ActivatedRoute);

  readonly sectionTab = signal<AlertsSectionTab>('unclear');
  readonly unrStatus = signal<UnrecognizedStatus>('Pending');
  readonly gateFilter = signal<string>('All');
  readonly reasonFilter = signal<string>('All');
  readonly movementFilter = signal<string>('All');
  readonly page = signal(1);
  readonly pageSize = 24;

  // server data
  readonly captures = signal<UnrecognizedPlateCapture[]>([]);
  readonly total = signal(0);
  readonly counts = signal<UnrecognizedCounts>({ pending: 0, resolved: 0, dismissed: 0 });
  readonly loading = signal(false);
  readonly loadError = signal('');
  readonly busy = signal(false);
  private loadSeq = 0;

  // Identify / Dismiss modals
  readonly identifyTarget = signal<UnrecognizedPlateCapture | null>(null);
  readonly identifyPlateInput = signal<string>('');
  readonly identifyError = signal<string>('');
  readonly dismissTarget = signal<UnrecognizedPlateCapture | null>(null);

  // Manual Entry / Exit state (Allowed for both ADMIN and SECURITY)
  readonly manualPlate = signal<string>('');
  readonly manualStyle = signal<VehicleStyle>('car');
  readonly manualGate = signal<string>('');
  readonly manualNotes = signal<string>('');

  readonly vehicleTypes: Array<{ key: VehicleStyle; label: string }> = [
    { key: 'car', label: 'Car' },
    { key: 'bike', label: 'Bike' },
    { key: 'auto', label: 'Auto' },
    { key: 'van', label: 'Van' },
    { key: 'bus', label: 'Bus' },
    { key: 'lorry', label: 'Lorry' },
  ];

  readonly icons = {
    AlertTriangle,
    ArrowDownLeft,
    ArrowUpRight,
    CheckCircle2,
    Clock,
    Keyboard,
    Pencil,
    Power,
    X,
  };

  readonly insideChips = signal<VehicleInside[]>([]);
  readonly preview = signal<ManualPreview | null>(null);
  private readonly previewInput$ = new Subject<string>();

  readonly pendingCount = computed(() => this.counts().pending);
  readonly resolvedCount = computed(() => this.counts().resolved);
  readonly dismissedCount = computed(() => this.counts().dismissed);
  readonly totalPages = computed(() => Math.max(1, Math.ceil(this.total() / this.pageSize)));
  readonly isExit = computed(() => this.preview()?.movement === 'Exit');
  readonly activeGates = this.store.activeGates;

  constructor() {
    syncQueryParam(this.sectionTab, 'tab', ['unclear', 'manual'] as const, 'unclear');
    syncQueryParam(this.unrStatus, 'status', ['Pending', 'Resolved', 'Dismissed'] as const, 'Pending', { Resolved: 'identified' });
    // (re)load the queue when the service is ready, a live push arrives, or a filter / page changes
    effect(() => {
      if (!this.store.ready()) return;
      this.store.unclearTick();
      this.unrStatus();
      this.gateFilter();
      this.reasonFilter();
      this.movementFilter();
      this.page();
      untracked(() => this.load());
    });
    effect(() => {
      if (!this.store.ready()) return;
      this.store.insideTick();
      untracked(() => this.loadChips());
    });
    // default gate = first active gate
    effect(() => {
      const gates = this.store.activeGates();
      const cur = untracked(() => this.manualGate());
      if (gates.length && !gates.some((g) => g.id === cur)) this.manualGate.set(gates[0].id);
    });
    // debounced Entry / Exit detection for the typed plate
    this.previewInput$
      .pipe(
        debounceTime(300),
        switchMap((plate) =>
          plate.trim() ? this.api.previewManualMovement(plate.trim()).pipe(catchError(() => of(null))) : of(null),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((p) => {
        this.preview.set(p);
        if (p?.movement === 'Exit' && p.vehicleStyle) this.manualStyle.set(this.mapStyle(p.vehicleStyle));
      });
  }

  ngOnInit(): void {
    this.route.queryParamMap.subscribe((params) => {
      const tab = params.get('tab');
      if (tab === 'manual' || tab === 'unclear') {
        this.sectionTab.set(tab);
      }
    });
  }

  private load(): void {
    const seq = ++this.loadSeq;
    this.loading.set(true);
    this.api
      .getUnrecognized({
        status: this.unrStatus(),
        gateId: this.gateFilter(),
        reason: this.reasonFilter(),
        movement: this.movementFilter(),
        page: this.page(),
        pageSize: this.pageSize,
      })
      .subscribe({
        next: (r) => {
          if (seq !== this.loadSeq) return;
          this.captures.set(r.items);
          this.total.set(r.total);
          this.counts.set(r.counts);
          this.loading.set(false);
          this.loadError.set('');
          if (r.items.length === 0 && r.total > 0 && this.page() > 1) this.page.set(Math.max(1, Math.ceil(r.total / this.pageSize)));
        },
        error: (err) => {
          if (seq !== this.loadSeq) return;
          this.loading.set(false);
          this.loadError.set('Could not load the captures.');
          this.store.showError(err);
        },
      });
  }

  private loadChips(): void {
    this.api.getVehiclesInside({ pageSize: 8 }).subscribe({
      next: (r) => this.insideChips.set(r.items),
      error: () => this.insideChips.set([]),
    });
  }

  private mapStyle(s: string): VehicleStyle {
    const styleMap: Record<string, VehicleStyle> = { sedan: 'car', suv: 'car', truck: 'lorry', pickup: 'van' };
    return styleMap[s] || (s as VehicleStyle);
  }

  setStatus(s: UnrecognizedStatus): void { this.unrStatus.set(s); this.page.set(1); }
  setGate(v: string): void { this.gateFilter.set(v); this.page.set(1); }
  setReason(v: string): void { this.reasonFilter.set(v); this.page.set(1); }
  setMovement(v: string): void { this.movementFilter.set(v); this.page.set(1); }
  goPage(p: number): void { this.page.set(Math.min(this.totalPages(), Math.max(1, p))); }

  nowIso(): string { return new Date().toISOString(); }

  // Manual Entry / Exit handlers (Allowed for both ADMIN and SECURITY)
  onManualPlateChange(v: string): void {
    this.manualPlate.set(v);
    if (!v.trim()) this.preview.set(null);
    this.previewInput$.next(v);
  }

  fillManualPlate(plate: string): void {
    this.onManualPlateChange(plate);
  }

  submitManualForm(): void {
    const raw = this.manualPlate().trim();
    if (!raw || !this.manualGate() || this.busy()) return;
    this.busy.set(true);
    this.api
      .submitManualMovement(raw, this.manualStyle(), this.manualGate(), this.manualNotes().trim())
      .subscribe({
        next: (r) => {
          this.busy.set(false);
          this.store.showToast(`${r.movement} recorded for ${r.vehicleNumber}`);
          this.clearManualForm();
          void this.store.refreshCounts();
          this.loadChips();
        },
        error: (err) => { this.busy.set(false); this.store.showError(err); },
      });
  }

  clearManualForm(): void {
    this.manualPlate.set('');
    this.preview.set(null);
    this.manualStyle.set('car');
    this.manualNotes.set('');
  }

  // Unclear Plate handlers (Allowed for both ADMIN and SECURITY)
  openIdentifyModal(capture: UnrecognizedPlateCapture): void {
    if (!this.auth.isAuthenticated()) return;
    this.identifyTarget.set(capture);
    const cleanGuess = capture.guess && !capture.guess.includes('?') ? capture.guess : '';
    this.identifyPlateInput.set(cleanGuess);
    this.identifyError.set('');
  }

  submitIdentify(): void {
    if (!this.auth.isAuthenticated() || this.busy()) return;
    const target = this.identifyTarget();
    if (!target) return;
    const plate = this.identifyPlateInput().trim();
    if (!plate) { this.identifyError.set('Type the vehicle number.'); return; }
    this.busy.set(true);
    this.api.identifyCapture(target.id, plate).subscribe({
      next: (r) => {
        this.busy.set(false);
        this.identifyTarget.set(null);
        this.store.showToast(`${r.movement} recorded for ${r.vehicleNumber}`);
        this.load();
        void this.store.refreshCounts();
      },
      error: (err) => { this.busy.set(false); this.identifyError.set(apiErrorMessage(err)); },
    });
  }

  confirmDismiss(): void {
    if (!this.auth.isAuthenticated() || this.busy()) return;
    const target = this.dismissTarget();
    if (!target) return;
    this.busy.set(true);
    this.api.dismissCapture(target.id).subscribe({
      next: () => {
        this.busy.set(false);
        this.dismissTarget.set(null);
        this.store.showToast('Capture removed');
        this.load();
        void this.store.refreshCounts();
      },
      error: (err) => { this.busy.set(false); this.dismissTarget.set(null); this.store.showError(err); },
    });
  }
}
