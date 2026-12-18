import { Component, effect, inject, signal, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { Download, LucideAngularModule, RotateCcw, Save } from 'lucide-angular';
import { ActivityLogEntry } from '../../models';
import { AnprApiService } from '../../services/anpr-api.service';
import { AuthService } from '../../services/auth.service';
import { AppStore } from '../../services/app-store.service';
import { formatIstDateTime } from '../../shared/ist';
import { IstDateTimePipe } from '../../shared/ist.pipes';

type SettingsTab = 'system' | 'audit';

@Component({
  selector: 'app-settings',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule, IstDateTimePipe],
  templateUrl: './settings.component.html',
  styleUrl: './settings.component.scss',
})
export class SettingsComponent {
  readonly auth = inject(AuthService);
  readonly store = inject(AppStore);
  private readonly api = inject(AnprApiService);

  readonly activeTab = signal<SettingsTab>('system');
  readonly showSaveConfirm = signal<boolean>(false);
  readonly saving = signal<boolean>(false);

  // System settings draft bound to inputs
  ocrConfidence = this.store.systemSettings().ocrConfidenceThreshold;
  repeatWindow = this.store.systemSettings().repeatWindowSeconds;
  longStayHours = this.store.systemSettings().longStayHours;
  photoRetention = this.store.systemSettings().photoRetentionDays;
  timeFormat: '12-hour' | '24-hour' = this.store.systemSettings().timeFormat;

  // Activity Log (server-side filters + paging)
  readonly auditUserFilter = signal<string>('All');
  readonly auditTypeFilter = signal<string>('All');
  readonly auditDateFilter = signal<string>('All');
  readonly auditPage = signal<number>(1);
  readonly auditPageSize = 50;
  readonly auditRows = signal<ActivityLogEntry[]>([]);
  readonly auditTotal = signal<number>(0);
  readonly auditUsers = signal<string[]>([]);
  readonly auditLoading = signal<boolean>(false);
  private auditSeq = 0;

  readonly icons = { Save, RotateCcw, Download };

  get auditTotalPages(): number {
    return Math.max(1, Math.ceil(this.auditTotal() / this.auditPageSize));
  }

  constructor() {
    // keep the draft in step with what the server holds (initial load, after save)
    effect(() => {
      const s = this.store.systemSettings();
      this.ocrConfidence = s.ocrConfidenceThreshold;
      this.repeatWindow = s.repeatWindowSeconds;
      this.longStayHours = s.longStayHours;
      this.photoRetention = s.photoRetentionDays;
      this.timeFormat = s.timeFormat;
    });
    // activity log: load when the tab is open (Admin only endpoint) and filters / page change
    effect(() => {
      if (!this.store.ready() || !this.auth.isAdmin() || this.activeTab() !== 'audit') return;
      const user = this.auditUserFilter();
      const type = this.auditTypeFilter();
      const date = this.auditDateFilter();
      const page = this.auditPage();
      untracked(() => this.loadAudit(user, type, date, page));
    });
    effect(() => {
      if (!this.store.ready() || !this.auth.isAdmin()) return;
      untracked(() => {
        this.api.getActivityLogUsers().subscribe({ next: (u) => this.auditUsers.set(u), error: () => this.auditUsers.set([]) });
        this.loadAuditCount();
      });
    });
  }

  private loadAuditCount(): void {
    this.api.getActivityLog({ pageSize: 1 }).subscribe({ next: (r) => { if (this.activeTab() !== 'audit') this.auditTotal.set(r.total); }, error: () => undefined });
  }

  private loadAudit(user: string, type: string, date: string, page: number): void {
    const seq = ++this.auditSeq;
    this.auditLoading.set(true);
    this.api.getActivityLog({ user, type, date, page, pageSize: this.auditPageSize }).subscribe({
      next: (r) => {
        if (seq !== this.auditSeq) return;
        this.auditRows.set(r.items);
        this.auditTotal.set(r.total);
        this.auditLoading.set(false);
      },
      error: (err) => {
        if (seq !== this.auditSeq) return;
        this.auditLoading.set(false);
        this.store.showError(err);
      },
    });
  }

  setAuditUser(v: string): void { this.auditUserFilter.set(v); this.auditPage.set(1); }
  setAuditType(v: string): void { this.auditTypeFilter.set(v); this.auditPage.set(1); }
  setAuditDate(v: string): void { this.auditDateFilter.set(v); this.auditPage.set(1); }
  goAuditPage(p: number): void { this.auditPage.set(Math.min(this.auditTotalPages, Math.max(1, p))); }

  restoreField(
    field: 'ocrConfidence' | 'repeatWindow' | 'longStayHours' | 'photoRetention'
  ): void {
    if (!this.auth.isAdmin()) return;
    if (field === 'ocrConfidence') this.ocrConfidence = 80;
    if (field === 'repeatWindow') this.repeatWindow = 30;
    if (field === 'longStayHours') this.longStayHours = 10;
    if (field === 'photoRetention') this.photoRetention = 90;
    this.store.showToast('Restored default value');
  }

  async confirmSaveSettings(): Promise<void> {
    if (!this.auth.isAdmin() || this.saving()) return;
    this.showSaveConfirm.set(false);
    this.saving.set(true);
    try {
      await firstValueFrom(
        this.api.updateSettings({
          ocrConfidenceThreshold: Number(this.ocrConfidence) || 80,
          repeatWindowSeconds: Number(this.repeatWindow) || 30,
          longStayHours: Number(this.longStayHours) || 10,
          photoRetentionDays: Number(this.photoRetention) || 90,
          timeFormat: this.timeFormat,
        })
      );
      await this.store.refreshSettings();
      this.store.showToast('Settings saved');
    } catch (err) {
      this.store.showError(err);
    } finally {
      this.saving.set(false);
    }
  }

  async exportActivityCsv(): Promise<void> {
    let rows: ActivityLogEntry[];
    try {
      const r = await firstValueFrom(
        this.api.getActivityLog({
          user: this.auditUserFilter(),
          type: this.auditTypeFilter(),
          date: this.auditDateFilter(),
          page: 1,
          pageSize: 200,
        })
      );
      rows = r.items;
    } catch (err) {
      this.store.showError(err);
      return;
    }
    const hour12 = this.store.systemSettings().timeFormat !== '24-hour';
    const headers = ['Date and time (IST)', 'User', 'Type', 'Action', 'Item changed', 'IP address'];
    const escape = (v: string) => (/[",\n]/.test(v) ? `"${v.replace(/"/g, '""')}"` : v);
    const csv = [
      headers.map(escape).join(','),
      ...rows.map((r) =>
        [formatIstDateTime(r.time, hour12), r.user, r.type, r.action, r.item, r.ip].map(escape).join(',')
      ),
    ].join('\n');

    const blob = new Blob([csv], { type: 'text/csv;charset=utf-8;' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = 'activity_log.csv';
    document.body.appendChild(a);
    a.click();
    document.body.removeChild(a);
    URL.revokeObjectURL(url);
    this.store.showToast(`Exported ${rows.length} activity log entries to CSV`);
  }
}
