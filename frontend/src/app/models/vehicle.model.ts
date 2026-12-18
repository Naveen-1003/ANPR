/**
 * Types that mirror the JSON returned by the .NET API (see docs/backend-api.md).
 * All timestamps are ISO-8601 UTC strings; format them with the istDateTime / istTime / istDate pipes.
 */
export type VehicleStyle =
  | 'car'
  | 'sedan'
  | 'suv'
  | 'bike'
  | 'auto'
  | 'van'
  | 'bus'
  | 'lorry'
  | 'truck'
  | 'pickup';

export type MovementDirection = 'Entry' | 'Exit';
export type CameraStatus = 'Online' | 'Offline';
export type ServiceState = 'off' | 'connecting' | 'on';

/** Standard envelope of every paged list endpoint. */
export interface PagedResult<T> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
}

/** A vehicle currently inside the campus (GET /vehicles/inside). */
export interface VehicleInside {
  id: number;
  vehicleNumber: string;
  enteredAt: string;
  entryGate: string;
  entryCamera: string;
  minutesInside: number;
  manualEntry: boolean;
  vehicleStyle: VehicleStyle;
  imageUrl: string | null;
  isLongStay: boolean;
}

export interface InsideSummary {
  total: number;
  longStay: number;
  averageMinutes: number;
}

export interface InsideListResponse extends PagedResult<VehicleInside> {
  summary: InsideSummary;
}

export type InsideBand = 'all' | 'under1h' | '1to10h' | 'over10h';

export interface InsideQuery {
  search?: string;
  band?: InsideBand;
  gateId?: string;
  sortBy?: 'minutes' | 'vehicleNumber' | 'enteredAt';
  sortDir?: 'asc' | 'desc';
  page?: number;
  pageSize?: number;
}

/** Campus gate (GET /gates). */
export interface GateConfig {
  id: string;
  name: string;
  location: string;
  notes: string;
  active: boolean;
  cameraCount: number;
}

export interface GateRequest {
  name: string;
  location?: string;
  notes?: string;
  active: boolean;
}

/** ANPR camera attached to a gate (GET /cameras). */
export interface CameraConfig {
  id: string;
  name: string;
  gateId: string;
  gate: string;
  direction: MovementDirection;
  ip: string;
  connType: 'RTSP Stream' | 'ONVIF' | 'HTTPS Push';
  status: CameraStatus;
  lastSeenAt: string | null;
  confidence: number;
  notes: string;
  streamUrl: string | null;
}

export interface CameraRequest {
  name: string;
  gateId: string;
  direction: MovementDirection;
  ip: string;
  connType: string;
  confidence: number;
  notes?: string;
  streamUrl?: string | null;
}
