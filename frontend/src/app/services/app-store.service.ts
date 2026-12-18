import { Injectable, computed, inject, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { firstValueFrom } from 'rxjs';
import { CameraConfig, DashboardSummary, GateConfig, ServiceState, SystemSettings, VehicleStyle } from '../models';
import { AnprApiService } from './anpr-api.service';
import { AuthService } from './auth.service';
import { formatMinutes, normalizePlate, vehicleTypeLabel } from '../shared/ist';

export type PortalRoleMode = 'Administrator' | 'Security';
export type BootState = 'idle' | 'loading' | 'error';

/** What is kept between visits (per signed-in user, cleared on sign-out). */
interface CacheShape {
  at: number;
  gates: GateConfig[];
  cameras: CameraConfig[];
  settings: SystemSettings;
  insideCount: number;
  pending: number;
  dashboard: Record<string, DashboardSummary>;
}
const CACHE_PREFIX = 'srm_anpr_cache_v1_';
const REFRESH_MS = 30_000; // how often the cached data is refreshed in the background

const DEFAULT_SETTINGS: SystemSettings = {
  ocrConfidenceThreshold: 80,
  repeatWindowSeconds: 30,
  longStayHours: 10,
  photoRetentionDays: 90,
  timeFormat: '12-hour',
};

/** Best readable message from an API error (RFC 7807 "title") or a network failure. */
export function apiErrorMessage(err: unknown, fallback = 'Something went wrong. Please try again.'): string {
  if (err instanceof HttpErrorResponse) {
    if (err.status === 0) return 'Cannot reach the server. Check that the backend is running.';
    const title = (err.error as { title?: string } | null)?.title;
    if (title) return title;
    if (err.status === 403) return 'You do not have permission to do this.';
  }
  return fallback;
}

/**
 * Small shared state for the whole app: reference data every page needs (gates, cameras, rules), the two
 * numbers shown in the sidebar, the live-service switch, toasts and the SignalR live-push connection.
 * Page data (history, vehicles inside, captures...) is NOT kept here: each page asks the server for exactly
 * the filtered / paged slice it shows (see AnprApiService).
 */
@Injectable({ providedIn: 'root' })
export class AppStore {
  private readonly api = inject(AnprApiService);
  private readonly auth = inject(AuthService);

  // ---- session / portal mode
  readonly currentUser = computed(() => this.auth.currentUser()?.displayName || 'System');
  readonly portalMode = computed<PortalRoleMode>(() => (this.auth.isSecurity() ? 'Security' : 'Administrator'));

  // ---- live service (security guards switch it on after sign-in; admins are connected automatically)
  readonly serviceState = signal<ServiceState>('off');
  readonly serviceStepsDone = signal<number>(0);
  readonly serviceSteps = ['Cameras', 'Database', 'Photos'] as const;
  readonly serviceError = signal<string>('');
  readonly ready = computed(() => this.serviceState() === 'on');

  /** Admin first load: 'loading' shows the full-screen loader until everything is fetched. */
  readonly bootState = signal<BootState>('idle');
  /** 0-100 for the loader's progress bar (3 service steps + the dashboard prefetch). */
  readonly bootProgress = computed(() => Math.min(100, Math.round((this.serviceStepsDone() / 4) * 100)));
  /** bumped by the background refresh so pages that show cached data can update themselves */
  readonly refreshTick = signal(0);

  // ---- reference data
  readonly systemSettings = signal<SystemSettings>({ ...DEFAULT_SETTINGS });
  /** alias used by the date pipes */
  readonly settings = this.systemSettings;
  readonly gates = signal<GateConfig[]>([]);
  readonly cameras = signal<CameraConfig[]>([]);
  readonly insideCount = signal<number>(0);
  readonly pendingUnrecognizedCount = signal<number>(0);

  readonly onlineCamerasCount = computed(() => this.cameras().filter((c) => c.status === 'Online').length);
  readonly activeGates = computed(() => this.gates().filter((g) => g.active));

  readonly globalSearchQuery = signal<string>('');

  // ---- toast
  readonly toastMessage = signal<string | null>(null);
  private toastTimer: ReturnType<typeof setTimeout> | null = null;
  showToast(message: string): void {
    this.toastMessage.set(message);
    if (this.toastTimer) clearTimeout(this.toastTimer);
    this.toastTimer = setTimeout(() => this.toastMessage.set(null), 3000);
  }
  showError(err: unknown, fallback?: string): void {
    this.showToast(apiErrorMessage(err, fallback));
  }

  // ---- live push: pages watch these counters (effect(() => store.scanTick())) and reload their data
  readonly scanTick = signal(0);
  readonly unclearTick = signal(0);
  readonly insideTick = signal(0);
  private hub: HubConnection | null = null;

  // =====================================================================================================
  // start / stop
  // =====================================================================================================
  /** Admin portal: connect straight away (no start button). Security: waits for startService(). */
  async autoStartForRole(): Promise<void> {
    if (!this.auth.isAuthenticated()) return;
    if (this.auth.isAdmin() && this.serviceState() === 'off') await this.startService();
  }

  /** Runs the real start-up checks in order (cameras, database, photos/settings), then opens the live channel. */
  async startService(): Promise<void> {
    if (!this.auth.isAuthenticated() || this.serviceState() !== 'off') return;
    const admin = this.auth.isAdmin();

    // Returning admin: show the cached data instantly and refresh it in the background (no loader).
    const cached = admin ? this.loadCache() : null;
    if (cached) {
      this.hydrate(cached);
      this.serviceStepsDone.set(3);
      this.serviceState.set('on');
      void this.connectHub();
      this.startPolling();
      void this.refreshAll();
      return;
    }

    this.serviceState.set('connecting');
    this.serviceStepsDone.set(0);
    this.serviceError.set('');
    if (admin) this.bootState.set('loading');
    try {
      const minStep = () => new Promise((r) => setTimeout(r, admin ? 0 : 350)); // guards see each step tick
      // 1. Cameras (+ gates)
      const [gates, cameras] = await Promise.all([firstValueFrom(this.api.getGates()), firstValueFrom(this.api.getCameras()), minStep()]);
      this.gates.set(gates);
      this.cameras.set(cameras);
      this.serviceStepsDone.set(1);
      // 2. Database
      await Promise.all([firstValueFrom(this.api.health()), minStep()]);
      this.serviceStepsDone.set(2);
      // 3. Photos / rules
      const [settings] = await Promise.all([firstValueFrom(this.api.getSettings()), this.refreshCounts(), minStep()]);
      this.systemSettings.set(settings);
      this.serviceStepsDone.set(3);
      // 4. (admin) the overview numbers, so the first page is ready the moment the loader goes away
      if (admin) {
        try { this.cacheDashboard('today', await firstValueFrom(this.api.getDashboard('today'))); } catch { /* the page will retry */ }
        this.serviceStepsDone.set(4);
      }
      await this.connectHub();
      this.saveCache();
      this.startPolling();
      this.serviceState.set('on');
      this.bootState.set('idle');
      this.showToast(this.auth.isSecurity() ? 'Gate ANPR service is now live' : 'Connected');
    } catch (err) {
      this.serviceState.set('off');
      this.serviceStepsDone.set(0);
      this.serviceError.set(apiErrorMessage(err, 'Could not connect to the service.'));
      this.bootState.set(admin ? 'error' : 'idle');
      this.showToast(this.serviceError());
    }
  }

  /** Loader "Try again" button. */
  retryStart(): void {
    this.bootState.set('idle');
    void this.startService();
  }

  stopService(): void {
    if (!this.auth.isAuthenticated()) return;
    void this.disconnectHub();
    this.stopPolling();
    this.serviceState.set('off');
    this.serviceStepsDone.set(0);
    this.showToast('Gate ANPR service stopped');
  }

  /** Called on sign-out: forget everything about the previous user. */
  reset(): void {
    this.stopPolling();
    this.clearCache();
    this.bootState.set('idle');
    this.dashboardCache = {};
    void this.disconnectHub();
    this.serviceState.set('off');
    this.serviceStepsDone.set(0);
    this.gates.set([]);
    this.cameras.set([]);
    this.insideCount.set(0);
    this.pendingUnrecognizedCount.set(0);
    this.systemSettings.set({ ...DEFAULT_SETTINGS });
    this.globalSearchQuery.set('');
  }

  // =====================================================================================================
  // cache (stale-while-revalidate): show what we had instantly, refresh it in the background
  // =====================================================================================================
  private dashboardCache: Record<string, DashboardSummary> = {};
  private pollTimer: ReturnType<typeof setInterval> | null = null;

  cachedDashboard(range: string): DashboardSummary | null { return this.dashboardCache[range] ?? null; }
  cacheDashboard(range: string, s: DashboardSummary): void {
    this.dashboardCache[range] = s;
    this.saveCache();
  }

  private cacheKey(): string | null {
    const u = this.auth.currentUser()?.username;
    return u ? CACHE_PREFIX + u : null;
  }
  private loadCache(): CacheShape | null {
    const key = this.cacheKey();
    if (!key) return null;
    try {
      const raw = sessionStorage.getItem(key);
      if (!raw) return null;
      const c = JSON.parse(raw) as CacheShape;
      return c?.gates && c?.cameras && c?.settings ? c : null;
    } catch { return null; }
  }
  private saveCache(): void {
    const key = this.cacheKey();
    if (!key) return;
    const c: CacheShape = {
      at: Date.now(), gates: this.gates(), cameras: this.cameras(), settings: this.systemSettings(),
      insideCount: this.insideCount(), pending: this.pendingUnrecognizedCount(), dashboard: this.dashboardCache,
    };
    try { sessionStorage.setItem(key, JSON.stringify(c)); } catch { /* storage full or blocked: cache is optional */ }
  }
  private clearCache(): void {
    try { for (const k of Object.keys(sessionStorage)) if (k.startsWith(CACHE_PREFIX)) sessionStorage.removeItem(k); } catch { /* ignore */ }
  }
  private hydrate(c: CacheShape): void {
    this.gates.set(c.gates);
    this.cameras.set(c.cameras);
    this.systemSettings.set(c.settings);
    this.insideCount.set(c.insideCount);
    this.pendingUnrecognizedCount.set(c.pending);
    this.dashboardCache = c.dashboard ?? {};
  }

  /** Re-fetches the shared data and updates the cache. Failures are ignored: the old data stays on screen. */
  async refreshAll(): Promise<void> {
    try {
      const [gates, cameras, settings] = await Promise.all([
        firstValueFrom(this.api.getGates()), firstValueFrom(this.api.getCameras()), firstValueFrom(this.api.getSettings()),
      ]);
      this.gates.set(gates);
      this.cameras.set(cameras);
      this.systemSettings.set(settings);
      await this.refreshCounts();
      this.saveCache();
      this.refreshTick.update((n) => n + 1);
    } catch { /* keep showing the cached data */ }
  }

  private startPolling(): void {
    this.stopPolling();
    this.pollTimer = setInterval(() => { if (!document.hidden && this.serviceState() === 'on') void this.refreshAll(); }, REFRESH_MS);
  }
  private stopPolling(): void {
    if (this.pollTimer) { clearInterval(this.pollTimer); this.pollTimer = null; }
  }

  // =====================================================================================================
  // reference data refresh helpers (pages call these after they change something)
  // =====================================================================================================
  async refreshGates(): Promise<void> { this.gates.set(await firstValueFrom(this.api.getGates())); }
  async refreshCameras(): Promise<void> { this.cameras.set(await firstValueFrom(this.api.getCameras())); }
  async refreshSettings(): Promise<void> { this.systemSettings.set(await firstValueFrom(this.api.getSettings())); }

  /** Sidebar badges: vehicles inside + unclear plates waiting. Two tiny queries (counts only). */
  async refreshCounts(): Promise<void> {
    try {
      const [inside, unclear] = await Promise.all([
        firstValueFrom(this.api.getVehiclesInside({ pageSize: 1 })),
        firstValueFrom(this.api.getUnrecognizedCounts()),
      ]);
      this.insideCount.set(inside.summary.total);
      this.pendingUnrecognizedCount.set(unclear.pending);
    } catch {
      /* badges are cosmetic */
    }
  }

  // =====================================================================================================
  // SignalR live push
  // =====================================================================================================
  private async connectHub(): Promise<void> {
    await this.disconnectHub();
    const hub = new HubConnectionBuilder()
      .withUrl('/hubs/live', { accessTokenFactory: () => this.auth.token() ?? '' })
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build();
    hub.on('scan', () => { this.scanTick.update((n) => n + 1); void this.refreshCounts(); });
    hub.on('unclearChanged', () => { this.unclearTick.update((n) => n + 1); void this.refreshCounts(); });
    hub.on('insideChanged', () => { this.insideTick.update((n) => n + 1); void this.refreshCounts(); });
    // after a dropped connection the page data may be stale: make every page reload
    hub.onreconnected(() => { this.scanTick.update((n) => n + 1); this.unclearTick.update((n) => n + 1); this.insideTick.update((n) => n + 1); void this.refreshCounts(); });
    this.hub = hub;
    try { await hub.start(); } catch { /* live push is optional; pages still work with manual refresh */ }
  }

  private async disconnectHub(): Promise<void> {
    const hub = this.hub;
    this.hub = null;
    if (hub && hub.state !== HubConnectionState.Disconnected) { try { await hub.stop(); } catch { /* ignore */ } }
  }

  // =====================================================================================================
  // small helpers kept for templates
  // =====================================================================================================
  normalizePlate(plate: string): string { return normalizePlate(plate); }
  formatMinutes(mins: number): string { return formatMinutes(mins); }
  getVehicleTypeLabel(style: VehicleStyle | string): string { return vehicleTypeLabel(style); }
}
