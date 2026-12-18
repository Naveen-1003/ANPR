import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Check, LucideAngularModule, Power, VideoOff } from 'lucide-angular';
import { CameraConfig, LiveScanEvent } from '../../models';
import { AnprApiService } from '../../services/anpr-api.service';
import { AuthService } from '../../services/auth.service';
import { AppStore } from '../../services/app-store.service';
import { PlateBadgeComponent } from '../../components/plate-badge/plate-badge.component';
import { VehicleIllustrationComponent } from '../../components/vehicle-illustration/vehicle-illustration.component';
import { IstDateTimePipe, IstTimePipe } from '../../shared/ist.pipes';
import { SecureSrcDirective } from '../../shared/secure-src.directive';

@Component({
  selector: 'app-live-monitoring',
  standalone: true,
  imports: [
    CommonModule,
    FormsModule,
    RouterLink,
    LucideAngularModule,
    PlateBadgeComponent,
    VehicleIllustrationComponent,
    IstDateTimePipe,
    IstTimePipe,
    SecureSrcDirective,
  ],
  templateUrl: './live-monitoring.component.html',
  styleUrl: './live-monitoring.component.scss',
})
export class LiveMonitoringComponent {
  readonly auth = inject(AuthService);
  readonly store = inject(AppStore);
  private readonly api = inject(AnprApiService);

  /** Selected gate id (GATE-01 ...). Empty until the gate list is loaded. */
  readonly selectedGateId = signal<string>('');
  readonly showStopConfirm = signal<boolean>(false);
  readonly events = signal<LiveScanEvent[]>([]);
  readonly loadError = signal<string>('');

  readonly icons = { Power, Check, VideoOff };

  readonly selectedGate = computed(() => this.store.gates().find((g) => g.id === this.selectedGateId()) ?? null);
  readonly selectedGateName = computed(() => this.selectedGate()?.name ?? '');

  readonly gateCameras = computed(() => this.store.cameras().filter((c) => c.gateId === this.selectedGateId()));
  readonly entryCamera = computed<CameraConfig | null>(() => this.gateCameras().find((c) => c.direction === 'Entry') ?? null);
  readonly exitCamera = computed<CameraConfig | null>(() => this.gateCameras().find((c) => c.direction === 'Exit') ?? null);
  readonly onlineCountForGate = computed(() => this.gateCameras().filter((c) => c.status === 'Online').length);

  private requestId = 0;

  constructor() {
    // pick the first gate once the list is there
    effect(() => {
      const gates = this.store.gates();
      const current = this.selectedGateId();
      if (gates.length && !gates.some((g) => g.id === current)) {
        const first = gates.find((g) => g.active) ?? gates[0];
        untracked(() => this.selectedGateId.set(first.id));
      }
    });

    // load / reload latest captures when ready, the gate changes or a new scan arrives
    effect(() => {
      const ready = this.store.ready();
      const gateId = this.selectedGateId();
      this.store.scanTick();
      if (ready && gateId) untracked(() => this.loadEvents(gateId));
    });
  }

  private loadEvents(gateId: string): void {
    const id = ++this.requestId;
    this.api.getLiveEvents(gateId, 20).subscribe({
      next: (list) => {
        if (id !== this.requestId) return;
        this.events.set(list);
        this.loadError.set('');
      },
      error: (err) => {
        if (id !== this.requestId) return;
        this.store.showError(err);
        this.loadError.set('Could not load the latest vehicles.');
      },
    });
  }

  getLatestForCamera(cam: CameraConfig | null): LiveScanEvent | null {
    if (!cam) return null;
    return this.events().find((e) => e.camera === cam.name && e.movement === cam.direction) ?? null;
  }

  onGateChange(gateId: string): void {
    this.events.set([]);
    this.selectedGateId.set(gateId);
  }

  onStartService(): void {
    void this.store.startService();
  }

  onConfirmStopService(): void {
    this.showStopConfirm.set(false);
    this.store.stopService();
  }
}
