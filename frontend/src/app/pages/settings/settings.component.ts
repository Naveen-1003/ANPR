import { Component, effect, inject, signal, untracked } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { Download, LucideAngularModule, RotateCcw, Save, Upload, UserPlus } from 'lucide-angular';
import { ActivityLogEntry, AppUser, BackupImportResult } from '../../models';
import { AnprApiService } from '../../services/anpr-api.service';
import { AuthService } from '../../services/auth.service';
import { AppStore, apiErrorMessage } from '../../services/app-store.service';
import { formatIstDateTime } from '../../shared/ist';
import { IstDateTimePipe, IstShortPipe } from '../../shared/ist.pipes';
import { syncQueryParam } from '../../shared/url-state';

type SettingsTab = 'system' | 'audit' | 'users';

@Component({
  selector: 'app-settings',
  standalone: true,
  imports: [CommonModule, FormsModule, LucideAngularModule, IstDateTimePipe, IstShortPipe],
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

  // Users (read-only list, Admin only)
  readonly users = signal<AppUser[]>([]);
  readonly usersLoading = signal<boolean>(false);

  // Add user dialog
  readonly showAddUser = signal<boolean>(false);
  readonly creatingUser = signal<boolean>(false);
  readonly newUserError = signal<string>('');
  newUser = { displayName: '', username: '', role: 'Security' as 'Admin' | 'Security', password: '', confirm: '' };

  // Change password / delete user dialogs
  readonly pwTarget = signal<AppUser | null>(null);
  readonly pwBusy = signal<boolean>(false);
  readonly pwError = signal<string>('');
  pw = { next: '', confirm: '' };
  readonly deleteTarget = signal<AppUser | null>(null);
  readonly deleteBusy = signal<boolean>(false);

  // Backup & restore
  readonly backupBusy = signal<boolean>(false);
  readonly importFile = signal<File | null>(null);
  readonly importBusy = signal<boolean>(false);
  readonly importResult = signal<BackupImportResult | null>(null);
  readonly importError = signal<string>('');

  readonly icons = { Save, RotateCcw, Download, UserPlus, Upload };

  get auditTotalPages(): number {
    return Math.max(1, Math.ceil(this.auditTotal() / this.auditPageSize));
  }

  constructor() {
    syncQueryParam(this.activeTab, 'tab', ['system', 'audit', 'users'] as const, 'system');
    // opened (or refreshed) straight on the Users tab: load the list; non-admins fall back to System Settings
    effect(() => {
      if (this.activeTab() !== 'users' || !this.store.ready()) return;
      untracked(() => (this.auth.isAdmin() ? this.loadUsers() : this.activeTab.set('system')));
    });
    // keep the draft in step with what the server holds (initial load, after save)
    effect(() => {
      const s = this.store.systemSettings();
      this.ocrConfidence = s.ocrConfidenceThreshold;
      this.repeatWindow = s.repeatWindowSeconds;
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

  openUsers(): void {
    this.activeTab.set('users'); // the effect in the constructor loads the list
  }

  loadUsers(): void {
    if (!this.auth.isAdmin()) return;
    this.usersLoading.set(true);
    this.api.getUsers().subscribe({
      next: (u) => { this.users.set(u); this.usersLoading.set(false); },
      error: (err) => { this.usersLoading.set(false); this.store.showError(err); },
    });
  }

  openAddUser(): void {
    this.newUser = { displayName: '', username: '', role: 'Security', password: '', confirm: '' };
    this.newUserError.set('');
    this.showAddUser.set(true);
  }

  async submitNewUser(): Promise<void> {
    if (this.creatingUser()) return;
    const n = this.newUser;
    const username = n.username.trim().toLowerCase();
    const name = n.displayName.trim();
    if (!name) return this.newUserError.set('Enter the person\'s full name.');
    if (!/^[a-z0-9._-]{3,60}$/.test(username)) return this.newUserError.set('Username must be 3–60 characters: letters, numbers, dot, dash or underscore.');
    if (n.password.length < 6) return this.newUserError.set('Password must be at least 6 characters.');
    if (n.password !== n.confirm) return this.newUserError.set('The two passwords do not match.');
    this.creatingUser.set(true);
    try {
      await firstValueFrom(this.api.createUser({ username, displayName: name, password: n.password, role: n.role }));
      this.showAddUser.set(false);
      this.store.showToast(`User "${username}" created`);
      this.loadUsers();
    } catch (err) {
      this.newUserError.set(apiErrorMessage(err, 'Could not create the user.'));
    } finally {
      this.creatingUser.set(false);
    }
  }

  /** Take backup: ask for a one-time link, then let the browser download the (large, streamed) csv itself. */
  async takeBackup(): Promise<void> {
    if (this.backupBusy()) return;
    this.backupBusy.set(true);
    try {
      const { url } = await firstValueFrom(this.api.getBackupTicket());
      const a = document.createElement('a');
      a.href = url;
      a.rel = 'noopener';
      document.body.appendChild(a);
      a.click();
      a.remove();
      this.store.showToast('Backup is downloading. Large backups with photos can take a while.');
    } catch (err) {
      this.store.showError(err);
    } finally {
      setTimeout(() => this.backupBusy.set(false), 2500);
    }
  }

  onBackupFileChosen(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0] ?? null;
    input.value = '';
    if (!file) return;
    this.importResult.set(null);
    this.importError.set('');
    this.importFile.set(file);
  }

  cancelImport(): void {
    if (this.importBusy()) return;
    this.importFile.set(null);
  }

  async confirmImport(): Promise<void> {
    const file = this.importFile();
    if (!file || this.importBusy() || !this.auth.isAdmin()) return;
    this.importBusy.set(true);
    this.importError.set('');
    try {
      const res = await firstValueFrom(this.api.importBackup(file));
      this.importResult.set(res);
      this.importFile.set(null);
      this.store.showToast(`Backup imported: ${res.totalImported} record(s) added, ${res.totalSkipped} already present`);
      await this.store.refreshAll();
      this.loadAuditCount();
      if (this.activeTab() === 'users') this.loadUsers();
    } catch (err) {
      this.importError.set(apiErrorMessage(err, 'The backup could not be imported.'));
      this.importFile.set(null);
    } finally {
      this.importBusy.set(false);
    }
  }

  formatBytes(n: number): string {
    if (n < 1024 * 1024) return `${Math.max(1, Math.round(n / 1024))} KB`;
    if (n < 1024 * 1024 * 1024) return `${(n / (1024 * 1024)).toFixed(1)} MB`;
    return `${(n / (1024 * 1024 * 1024)).toFixed(2)} GB`;
  }

  tableLabel(t: string): string {
    return ({ system_settings: 'Settings', users: 'Users', gates: 'Gates', cameras: 'Cameras', vehicle_images: 'Photos',
      scan_events: 'Camera reads', vehicle_sessions: 'Entry / exit records', activity_logs: 'Activity log' } as Record<string, string>)[t] ?? t;
  }

  isSelf(u: AppUser): boolean { return u.username === this.auth.currentUser()?.username; }

  openChangePassword(u: AppUser): void {
    this.pw = { next: '', confirm: '' };
    this.pwError.set('');
    this.pwTarget.set(u);
  }

  async submitChangePassword(): Promise<void> {
    const u = this.pwTarget();
    if (!u || this.pwBusy()) return;
    if (this.pw.next.length < 6) return this.pwError.set('Password must be at least 6 characters.');
    if (this.pw.next !== this.pw.confirm) return this.pwError.set('The two passwords do not match.');
    this.pwBusy.set(true);
    try {
      await firstValueFrom(this.api.resetUserPassword(u.id, this.pw.next));
      this.pwTarget.set(null);
      this.store.showToast(`Password changed for "${u.username}"`);
    } catch (err) {
      this.pwError.set(apiErrorMessage(err, 'Could not change the password.'));
    } finally {
      this.pwBusy.set(false);
    }
  }

  async confirmDeleteUser(): Promise<void> {
    const u = this.deleteTarget();
    if (!u || this.deleteBusy()) return;
    this.deleteBusy.set(true);
    try {
      await firstValueFrom(this.api.deleteUser(u.id));
      this.deleteTarget.set(null);
      this.store.showToast(`User "${u.username}" deleted`);
      this.loadUsers();
    } catch (err) {
      this.deleteTarget.set(null);
      this.store.showError(err);
    } finally {
      this.deleteBusy.set(false);
    }
  }

  countRole(role: string): number { return this.users().filter((u) => u.role === role).length; }
  countActive(): number { return this.users().filter((u) => u.isActive).length; }

  restoreField(field: 'ocrConfidence' | 'repeatWindow'): void {
    if (!this.auth.isAdmin()) return;
    if (field === 'ocrConfidence') this.ocrConfidence = 80;
    if (field === 'repeatWindow') this.repeatWindow = 30;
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
