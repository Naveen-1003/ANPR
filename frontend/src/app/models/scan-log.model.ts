import { MovementDirection, VehicleStyle } from './vehicle.model';

export type ScanRecordStatus = 'Completed' | 'Still inside' | 'Needs review' | 'Manual entry';

/** One visit (entry + exit) in Entry / Exit History (GET /history). */
export interface ScanLog {
  id: number;
  recordId: string;
  vehicleNumber: string;
  enteredAt: string | null;
  leftAt: string | null;
  entryGate: string;
  entryCamera: string;
  exitGate: string;
  exitCamera: string;
  totalTimeMinutes: number;
  status: ScanRecordStatus;
  entryImageUrl: string | null;
  exitImageUrl: string | null;
  manualEntry: boolean;
  addedBy: string;
  notes: string;
  vehicleStyle: VehicleStyle;
}

/** Filters / sorting / paging sent to the server (GET /history, /history/analytics, /history/export). */
export interface HistoryQuery {
  search?: string;
  from?: string; // yyyy-MM-dd (IST)
  to?: string; // yyyy-MM-dd (IST)
  vehicleType?: string; // All | car | bike | auto | van | bus | lorry
  gateId?: string;
  movement?: 'All' | 'Entry' | 'Exit';
  status?: string; // All | Completed | Still inside | Manual entry | Needs review
  sortBy?: 'enteredAt' | 'leftAt' | 'vehicleNumber' | 'entryGate' | 'exitGate' | 'totalTimeMinutes' | 'status';
  sortDir?: 'asc' | 'desc';
  page?: number;
  pageSize?: number;
}

export interface DurationBand {
  key: 'quick' | 'half' | 'full' | 'long';
  label: string;
  count: number;
  percent: number;
}

export interface HistoryAnalytics {
  total: number;
  uniqueVehicles: number;
  averageMinutes: number;
  stillInside: number;
  overstayCount: number;
  peakHour: number | null;
  peakHourCount: number;
  hoursHistogram: number[]; // 24 values, IST hours
  durationBands: DurationBand[];
  manualCount: number;
  autoPercent: number;
  topPlates: Array<{ name: string; count: number }>;
  daily: Array<{ date: string; entries: number; exits: number }>;
}

export interface CalendarDay {
  date: string; // yyyy-MM-dd
  entries: number;
  exits: number;
}

export interface CalendarEvent {
  type: 'Entry' | 'Exit';
  time: string;
  vehicleNumber: string;
}

export interface DayEvents {
  date: string;
  events: CalendarEvent[];
}

export interface ImportRow {
  vehicleNumber: string;
  enteredAt?: string | null;
  leftAt?: string | null;
  entryGate?: string | null;
  exitGate?: string | null;
  status?: string | null;
  notes?: string | null;
  vehicleStyle?: string | null;
}

export interface ImportResult {
  imported: number;
  skipped: number;
  errors: string[];
}

/** Real-time recognition event shown on Live Gate (GET /live/events). */
export interface LiveScanEvent {
  id: number;
  vehicleNumber: string;
  time: string;
  gate: string;
  camera: string;
  movement: MovementDirection;
  confidence: number | null;
  status: 'Recorded' | 'Needs review';
  reason: string;
  vehicleStyle: VehicleStyle;
  imageUrl: string | null;
}

/** Audit trail entry (GET /activity-log). */
export interface ActivityLogEntry {
  id: number;
  time: string;
  user: string;
  type: string;
  action: string;
  item: string;
  ip: string;
}

/** System rules configurable by administrators (GET/PUT /settings). */
export interface SystemSettings {
  ocrConfidenceThreshold: number;
  repeatWindowSeconds: number;
  longStayHours: number;
  photoRetentionDays: number;
  timeFormat: '12-hour' | '24-hour';
}

export interface MovementResult {
  movement: MovementDirection;
  vehicleNumber: string;
  sessionId: number;
}

export interface DashboardSummary {
  range: string;
  totalEntries: number;
  totalExits: number;
  insideCount: number;
  longStayCount: number;
  camerasOnline: number;
  camerasTotal: number;
  pendingUnclear: number;
  longStayHours: number;
  chart: { labels: string[]; entries: number[]; exits: number[] };
  recentEntries: Array<{ vehicleNumber: string; time: string; gate: string }>;
  recentExits: Array<{ vehicleNumber: string; time: string; gate: string }>;
}
