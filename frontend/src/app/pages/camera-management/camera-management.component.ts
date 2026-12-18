import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import {
  Camera,
  Check,
  LucideAngularModule,
  Plus,
  XCircle,
} from 'lucide-angular';
import { CameraConfig, CameraRequest, MovementDirection } from '../../models';
import { AnprApiService } from '../../services/anpr-api.service';
import { AuthService } from '../../services/auth.service';
import { AppStore } from '../../services/app-store.service';
import { IstShortPipe } from '../../shared/ist.pipes';
import { StatCardComponent } from '../../components/stat-card/stat-card.component';

@Component({
  selector: 'app-camera-management',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule, StatCardComponent, IstShortPipe],
  templateUrl: './camera-management.component.html',
  styleUrl: './camera-management.component.scss',
})
export class CameraManagementComponent {
  readonly auth = inject(AuthService);
  readonly store = inject(AppStore);
  private readonly api = inject(AnprApiService);

  // Filters (gate / status / search are sent to the server)
  readonly gateFilter = signal<string>('All');
  readonly directionFilter = signal<string>('All');
  readonly statusFilter = signal<string>('All');
  readonly searchText = signal<string>('');
  private readonly searchDebounced = signal<string>('');
  private searchTimer: ReturnType<typeof setTimeout> | null = null;

  readonly cameras = signal<CameraConfig[]>([]);
  readonly loading = signal(false);
  readonly saving = signal(false);
  private seq = 0;

  // Connection ping feedback
  readonly checkingCameraId = signal<string | null>(null);
  readonly checkResults = signal<Record<string, string>>({});

  // Add / Edit / Delete modals
  readonly showCameraDrawer = signal<boolean>(false);
  readonly editingCameraId = signal<string | null>(null);
  readonly deleteConfirmCamera = signal<CameraConfig | null>(null);

  camFormId = '';
  camFormName = '';
  camFormGateId = '';
  camFormDirection: MovementDirection = 'Entry';
  camFormIp = '192.168.10.23';
  camFormConnType: CameraRequest['connType'] = 'RTSP Stream';
  camFormConfidence = 80;
  camFormNotes = '';
  camFormStreamUrl = '';

  readonly icons = { Camera, Plus, Check, XCircle };

  readonly offlineCount = computed(
    () => this.store.cameras().filter((c) => c.status === 'Offline').length
  );

  /** Server already applied gate / status / search; the movement direction is a tiny local filter (the API has no such parameter). */
  readonly filteredCameras = computed(() => {
    const dir = this.directionFilter();
    return dir === 'All' ? this.cameras() : this.cameras().filter((c) => c.direction === dir);
  });

  constructor() {
    effect(() => {
      if (!this.store.ready()) return;
      const gateId = this.gateFilter();
      const status = this.statusFilter();
      const search = this.searchDebounced();
      this.store.cameras(); // reload when cameras changed elsewhere
      untracked(() => this.load(gateId, status, search));
    });
  }

  onSearch(v: string): void {
    this.searchText.set(v);
    if (this.searchTimer) clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => this.searchDebounced.set(v.trim()), 300);
  }

  private load(gateId: string, status: string, search: string): void {
    const seq = ++this.seq;
    this.loading.set(true);
    this.api.getCameras({ gateId, status, search }).subscribe({
      next: (list) => {
        if (seq !== this.seq) return;
        this.cameras.set(list);
        this.loading.set(false);
      },
      error: (err) => {
        if (seq !== this.seq) return;
        this.loading.set(false);
        this.store.showError(err);
      },
    });
  }

  private async refreshAll(): Promise<void> {
    await Promise.all([this.store.refreshCameras(), this.store.refreshGates()]);
  }

  pingCamera(cam: CameraConfig): void {
    this.checkingCameraId.set(cam.id);
    this.api.checkCameraConnection(cam.id).subscribe({
      next: (res) => {
        this.checkingCameraId.set(null);
        this.checkResults.update((map) => ({
          ...map,
          [cam.id]: res.connected ? `Connected (${res.latencyMs} ms)` : 'Could not connect',
        }));
        setTimeout(() => {
          this.checkResults.update((map) => {
            const copy = { ...map };
            delete copy[cam.id];
            return copy;
          });
        }, 2400);
      },
      error: (err) => {
        this.checkingCameraId.set(null);
        this.store.showError(err);
      },
    });
  }

  async togglePower(cam: CameraConfig): Promise<void> {
    if (!this.auth.isAdmin()) return;
    try {
      const c = await firstValueFrom(this.api.toggleCameraPower(cam.id));
      await this.refreshAll();
      this.store.showToast(c.status === 'Online' ? 'Camera turned on' : 'Camera turned off');
    } catch (err) {
      this.store.showError(err);
    }
  }

  openAddCamera(): void {
    if (!this.auth.isAdmin()) return;
    const first = this.store.gates().find((g) => g.active);
    if (!first) {
      this.store.showToast('Add an active gate first before adding cameras.');
      return;
    }
    this.editingCameraId.set(null);
    this.camFormId = '';
    this.camFormName = `${first.name} Camera`;
    this.camFormGateId = first.id;
    this.camFormDirection = 'Entry';
    this.camFormIp = `192.168.10.${20 + this.store.cameras().length + 1}`;
    this.camFormConnType = 'RTSP Stream';
    this.camFormConfidence = this.store.systemSettings().ocrConfidenceThreshold;
    this.camFormNotes = '';
    this.camFormStreamUrl = '';
    this.showCameraDrawer.set(true);
  }

  openEditCamera(cam: CameraConfig): void {
    if (!this.auth.isAdmin()) return;
    this.editingCameraId.set(cam.id);
    this.camFormId = cam.id;
    this.camFormName = cam.name;
    this.camFormGateId = cam.gateId;
    this.camFormDirection = cam.direction;
    this.camFormIp = cam.ip;
    this.camFormConnType = cam.connType;
    this.camFormConfidence = cam.confidence;
    this.camFormNotes = cam.notes;
    this.camFormStreamUrl = cam.streamUrl ?? '';
    this.showCameraDrawer.set(true);
  }

  async saveCamera(): Promise<void> {
    if (!this.auth.isAdmin() || this.saving()) return;
    const name = this.camFormName.trim();
    if (!name || !this.camFormGateId) return;

    const body: CameraRequest = {
      name,
      gateId: this.camFormGateId,
      direction: this.camFormDirection,
      ip: this.camFormIp.trim(),
      connType: this.camFormConnType,
      confidence: Number(this.camFormConfidence) || 80,
      notes: this.camFormNotes.trim(),
      streamUrl: this.camFormStreamUrl.trim() || null,
    };
    const existingId = this.editingCameraId();
    this.saving.set(true);
    try {
      if (existingId) await firstValueFrom(this.api.updateCamera(existingId, body));
      else await firstValueFrom(this.api.createCamera(body));
      await this.refreshAll();
      this.showCameraDrawer.set(false);
      this.store.showToast(existingId ? 'Camera updated' : 'Camera added');
    } catch (err) {
      this.store.showError(err);
    } finally {
      this.saving.set(false);
    }
  }

  async confirmDeleteCamera(): Promise<void> {
    const target = this.deleteConfirmCamera();
    if (!target || !this.auth.isAdmin()) return;
    try {
      await firstValueFrom(this.api.deleteCamera(target.id));
      this.deleteConfirmCamera.set(null);
      await this.refreshAll();
      this.store.showToast('Camera removed');
    } catch (err) {
      this.deleteConfirmCamera.set(null);
      this.store.showError(err);
    }
  }
}
