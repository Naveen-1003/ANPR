import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  ActivityLogEntry,
  AppUser,
  BackupImportResult,
  CalendarDay,
  CameraConfig,
  CameraRequest,
  DashboardSummary,
  DayEvents,
  GateConfig,
  GateRequest,
  HistoryAnalytics,
  HistoryQuery,
  InsideListResponse,
  InsideQuery,
  LiveScanEvent,
  MovementResult,
  PagedResult,
  ScanLog,
  SystemSettings,
  UnrecognizedCounts,
  UnrecognizedListResponse,
  UnrecognizedQuery,
  VehicleStyle,
} from '../models';

/** Turns an object into query-string params, skipping empty values and the "All" placeholder. */
function toParams(obj: object): HttpParams {
  let p = new HttpParams();
  for (const [k, v] of Object.entries(obj as Record<string, unknown>)) {
    if (v === undefined || v === null || v === '' || v === 'All') continue;
    p = p.set(k, String(v));
  }
  return p;
}

/**
 * The only place that talks to the .NET backend (REST). Every filter / sort / page / aggregate is done by the
 * server; components just pass the options and show the result. Endpoint list: docs/backend-api.md.
 */
@Injectable({ providedIn: 'root' })
export class AnprApiService {
  private readonly http = inject(HttpClient);
  readonly apiBaseUrl = '/api/v1';
  private u(path: string): string {
    return `${this.apiBaseUrl}${path}`;
  }

  // ---- gates & cameras
  getGates(): Observable<GateConfig[]> { return this.http.get<GateConfig[]>(this.u('/gates')); }
  createGate(body: GateRequest): Observable<GateConfig> { return this.http.post<GateConfig>(this.u('/gates'), body); }
  updateGate(id: string, body: GateRequest): Observable<GateConfig> { return this.http.put<GateConfig>(this.u(`/gates/${id}`), body); }
  toggleGate(id: string): Observable<GateConfig> { return this.http.post<GateConfig>(this.u(`/gates/${id}/toggle-active`), {}); }
  deleteGate(id: string): Observable<void> { return this.http.delete<void>(this.u(`/gates/${id}`)); }

  getCameras(filter: { gateId?: string; status?: string; direction?: string; search?: string } = {}): Observable<CameraConfig[]> {
    return this.http.get<CameraConfig[]>(this.u('/cameras'), { params: toParams(filter) });
  }
  createCamera(body: CameraRequest): Observable<CameraConfig> { return this.http.post<CameraConfig>(this.u('/cameras'), body); }
  updateCamera(id: string, body: CameraRequest): Observable<CameraConfig> { return this.http.put<CameraConfig>(this.u(`/cameras/${id}`), body); }
  toggleCameraPower(id: string): Observable<CameraConfig> { return this.http.post<CameraConfig>(this.u(`/cameras/${id}/power`), {}); }
  checkCameraConnection(id: string): Observable<{ connected: boolean; latencyMs: number }> {
    return this.http.post<{ connected: boolean; latencyMs: number }>(this.u(`/cameras/${id}/ping`), {});
  }
  deleteCamera(id: string): Observable<void> { return this.http.delete<void>(this.u(`/cameras/${id}`)); }

  // ---- live
  getLiveEvents(gateId?: string, limit = 20): Observable<LiveScanEvent[]> {
    return this.http.get<LiveScanEvent[]>(this.u('/live/events'), { params: toParams({ gateId, limit }) });
  }

  // ---- vehicles inside
  getVehiclesInside(q: InsideQuery = {}): Observable<InsideListResponse> {
    return this.http.get<InsideListResponse>(this.u('/vehicles/inside'), { params: toParams(q) });
  }
  recordExit(insideId: number, gateId?: string): Observable<MovementResult> {
    return this.http.post<MovementResult>(this.u(`/vehicles/inside/${insideId}/exit`), {}, { params: toParams({ gateId }) });
  }
  deleteVehicleInside(insideId: number): Observable<void> { return this.http.delete<void>(this.u(`/vehicles/inside/${insideId}`)); }

  // ---- history
  getHistory(q: HistoryQuery = {}): Observable<PagedResult<ScanLog>> {
    return this.http.get<PagedResult<ScanLog>>(this.u('/history'), { params: toParams(q) });
  }
  getHistoryAnalytics(q: HistoryQuery = {}): Observable<HistoryAnalytics> {
    return this.http.get<HistoryAnalytics>(this.u('/history/analytics'), { params: toParams(q) });
  }
  getHistoryCalendar(year: number, month: number, search?: string): Observable<CalendarDay[]> {
    return this.http.get<CalendarDay[]>(this.u('/history/calendar'), { params: toParams({ year, month, search }) });
  }
  getHistoryDay(date: string, search?: string): Observable<DayEvents> {
    return this.http.get<DayEvents>(this.u('/history/day'), { params: toParams({ date, search }) });
  }
  getPlateSuggestions(prefix: string): Observable<string[]> {
    return this.http.get<string[]>(this.u('/history/plates'), { params: toParams({ prefix }) });
  }
  /** CSV file of the filtered history (server-generated). */
  exportHistoryCsv(q: HistoryQuery = {}): Observable<Blob> {
    return this.http.get(this.u('/history/export'), { params: toParams({ ...q, page: undefined, pageSize: undefined }), responseType: 'blob' });
  }
  updateHistoryRecord(id: number, body: { vehicleNumber: string; status: string; notes?: string }): Observable<ScanLog> {
    return this.http.put<ScanLog>(this.u(`/history/${id}`), body);
  }
  deleteHistoryRecord(id: number): Observable<void> { return this.http.delete<void>(this.u(`/history/${id}`)); }

  // ---- unclear plates & manual entry / exit
  getUnrecognized(q: UnrecognizedQuery = {}): Observable<UnrecognizedListResponse> {
    return this.http.get<UnrecognizedListResponse>(this.u('/unrecognized'), { params: toParams(q) });
  }
  getUnrecognizedCounts(): Observable<UnrecognizedCounts> { return this.http.get<UnrecognizedCounts>(this.u('/unrecognized/counts')); }
  identifyCapture(id: string, plate: string): Observable<MovementResult> {
    return this.http.post<MovementResult>(this.u(`/unrecognized/${id}/identify`), { plate });
  }
  dismissCapture(id: string): Observable<void> { return this.http.post<void>(this.u(`/unrecognized/${id}/dismiss`), {}); }

  submitManualMovement(vehicleNumber: string, vehicleStyle: VehicleStyle, gateId: string, notes: string): Observable<MovementResult> {
    return this.http.post<MovementResult>(this.u('/movements/manual'), { vehicleNumber, vehicleStyle, gateId, notes });
  }
  previewManualMovement(plate: string): Observable<{ movement: 'Entry' | 'Exit'; insideId: number | null; vehicleNumber: string; vehicleStyle: VehicleStyle | null; minutesInside: number | null }> {
    return this.http.get<{ movement: 'Entry' | 'Exit'; insideId: number | null; vehicleNumber: string; vehicleStyle: VehicleStyle | null; minutesInside: number | null }>(
      this.u('/movements/manual/preview'), { params: toParams({ plate }) });
  }

  // ---- overview, settings, audit log, users
  getDashboard(range: 'today' | '7d' | '30d'): Observable<DashboardSummary> { return this.http.get<DashboardSummary>(this.u('/dashboard/summary'), { params: { range } }); }
  getSettings(): Observable<SystemSettings> { return this.http.get<SystemSettings>(this.u('/settings')); }
  updateSettings(body: SystemSettings): Observable<SystemSettings> { return this.http.put<SystemSettings>(this.u('/settings'), body); }
  getActivityLog(q: { user?: string; type?: string; date?: string; from?: string; to?: string; page?: number; pageSize?: number } = {}): Observable<PagedResult<ActivityLogEntry>> {
    return this.http.get<PagedResult<ActivityLogEntry>>(this.u('/activity-log'), { params: toParams(q) });
  }
  getActivityLogUsers(): Observable<string[]> { return this.http.get<string[]>(this.u('/activity-log/users')); }
  getUsers(): Observable<AppUser[]> { return this.http.get<AppUser[]>(this.u('/users')); }
  createUser(body: { username: string; displayName: string; password: string; role: 'Admin' | 'Security' }): Observable<AppUser> { return this.http.post<AppUser>(this.u('/users'), body); }
  resetUserPassword(id: number, newPassword: string): Observable<void> { return this.http.post<void>(this.u(`/users/${id}/reset-password`), { newPassword }); }
  deleteUser(id: number): Observable<void> { return this.http.delete<void>(this.u(`/users/${id}`)); }

  // ---- backup / restore (Admin)
  /** One-time download link for the full backup csv (the browser then downloads it directly, streamed). */
  getBackupTicket(): Observable<{ url: string }> { return this.http.post<{ url: string }>(this.u('/backup/ticket'), {}); }
  importBackup(file: File): Observable<BackupImportResult> {
    return this.http.post<BackupImportResult>(this.u('/backup/import'), file, { headers: { 'Content-Type': 'text/csv' } });
  }

  // ---- misc
  health(): Observable<{ status: string }> { return this.http.get<{ status: string }>('/health'); }
  /** Downloads a protected photo as a Blob (img tags cannot send the JWT, see SecureSrcDirective). */
  getImageBlob(url: string): Observable<Blob> { return this.http.get(url, { responseType: 'blob' }); }
}
