import { Component, computed, inject, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { firstValueFrom } from 'rxjs';
import { FormsModule } from '@angular/forms';
import {
  Check,
  Edit3,
  LucideAngularModule,
  Plus,
  Trash2,
  XCircle,
} from 'lucide-angular';
import { CameraConfig, CameraRequest, GateConfig, MovementDirection } from '../../models';
import { AnprApiService } from '../../services/anpr-api.service';
import { AuthService } from '../../services/auth.service';
import { AppStore } from '../../services/app-store.service';
import { StatCardComponent } from '../../components/stat-card/stat-card.component';

@Component({
  selector: 'app-gates',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule, StatCardComponent],
  templateUrl: './gates.component.html',
  styleUrl: './gates.component.scss',
})
export class GatesComponent {
  readonly auth = inject(AuthService);
  readonly store = inject(AppStore);
  private readonly api = inject(AnprApiService);
  readonly saving = signal<boolean>(false);

  readonly showGateModal = signal<boolean>(false);
  readonly editingGateId = signal<string | null>(null);
  readonly deleteConfirmGate = signal<GateConfig | null>(null);

  readonly showAttachCameraModal = signal<boolean>(false);

  // Gate form fields
  gateFormName = '';
  gateFormCode = '';
  gateFormLocation = '';
  gateFormNotes = '';

  // Attach Camera form fields
  camFormName = '';
  camFormGate = '';
  camFormGateId = '';
  camFormDirection: MovementDirection = 'Entry';
  camFormIp = '192.168.10.25';
  camFormConnType: CameraRequest['connType'] = 'RTSP Stream';
  camFormConfidence = 80;
  camFormNotes = '';

  readonly icons = { Plus, Edit3, Trash2, Check, XCircle };

  readonly activeGatesCount = computed(
    () => this.store.gates().filter((g) => g.active).length
  );


  getGateCameras(gateId: string, direction: MovementDirection): CameraConfig[] {
    return this.store.cameras().filter((c) => c.gateId === gateId && c.direction === direction);
  }

  hasAttachedCameras(gate: GateConfig): boolean {
    return gate.cameraCount > 0 || this.store.cameras().some((c) => c.gateId === gate.id);
  }

  openAddGate(): void {
    if (!this.auth.isAdmin()) return;
    this.editingGateId.set(null);
    this.gateFormName = '';
    this.gateFormCode = '';
    this.gateFormLocation = '';
    this.gateFormNotes = '';
    this.showGateModal.set(true);
  }

  openEditGate(gate: GateConfig): void {
    if (!this.auth.isAdmin()) return;
    this.editingGateId.set(gate.id);
    this.gateFormName = gate.name;
    this.gateFormCode = gate.id;
    this.gateFormLocation = gate.location;
    this.gateFormNotes = gate.notes;
    this.showGateModal.set(true);
  }

  async saveGate(): Promise<void> {
    if (!this.auth.isAdmin() || this.saving()) return;
    const name = this.gateFormName.trim().replace(/\s+/g, ' ');
    if (!name) return;

    const existingId = this.editingGateId();
    const existing = existingId ? this.store.gates().find((g) => g.id === existingId) : null;
    const body = {
      name,
      location: this.gateFormLocation.trim() || 'Campus perimeter',
      notes: this.gateFormNotes.trim(),
      active: existing ? existing.active : true,
    };

    this.saving.set(true);
    try {
      if (existingId) await firstValueFrom(this.api.updateGate(existingId, body));
      else await firstValueFrom(this.api.createGate(body));
      await Promise.all([this.store.refreshGates(), this.store.refreshCameras()]);
      this.showGateModal.set(false);
      this.store.showToast(existingId ? 'Gate updated' : 'Gate added');
    } catch (err) {
      this.store.showError(err);
    } finally {
      this.saving.set(false);
    }
  }

  async toggleGate(gate: GateConfig): Promise<void> {
    if (!this.auth.isAdmin()) return;
    try {
      const g = await firstValueFrom(this.api.toggleGate(gate.id));
      await this.store.refreshGates();
      this.store.showToast(g.active ? 'Gate enabled' : 'Gate disabled');
    } catch (err) {
      this.store.showError(err);
    }
  }

  async confirmDeleteGate(): Promise<void> {
    const target = this.deleteConfirmGate();
    if (!target || !this.auth.isAdmin()) return;
    try {
      await firstValueFrom(this.api.deleteGate(target.id));
      this.deleteConfirmGate.set(null);
      await Promise.all([this.store.refreshGates(), this.store.refreshCameras()]);
      this.store.showToast('Gate deleted');
    } catch (err) {
      this.deleteConfirmGate.set(null);
      this.store.showError(err);
    }
  }

  openAttachCamera(gate: GateConfig, direction: MovementDirection): void {
    if (!this.auth.isAdmin() || !gate.active) return;
    const sameDirCount = this.getGateCameras(gate.id, direction).length;
    this.camFormName = `${gate.name} ${direction} Camera${sameDirCount ? ' ' + (sameDirCount + 1) : ''}`;
    this.camFormGate = gate.name;
    this.camFormGateId = gate.id;
    this.camFormDirection = direction;
    this.camFormIp = `192.168.10.${20 + this.store.cameras().length + 1}`;
    this.camFormConnType = 'RTSP Stream';
    this.camFormConfidence = this.store.systemSettings().ocrConfidenceThreshold;
    this.camFormNotes = '';
    this.showAttachCameraModal.set(true);
  }

  async saveAttachedCamera(): Promise<void> {
    if (!this.auth.isAdmin() || this.saving()) return;
    const name = this.camFormName.trim();
    if (!name) return;
    const body: CameraRequest = {
      name,
      gateId: this.camFormGateId,
      direction: this.camFormDirection,
      ip: this.camFormIp.trim(),
      connType: this.camFormConnType,
      confidence: Number(this.camFormConfidence) || 80,
      notes: this.camFormNotes.trim() || `${this.camFormDirection} camera at ${this.camFormGate}`,
    };
    this.saving.set(true);
    try {
      await firstValueFrom(this.api.createCamera(body));
      await Promise.all([this.store.refreshCameras(), this.store.refreshGates()]);
      this.showAttachCameraModal.set(false);
      this.store.showToast('Camera added');
    } catch (err) {
      this.store.showError(err);
    } finally {
      this.saving.set(false);
    }
  }
}
