import { MovementDirection, VehicleStyle } from './vehicle.model';
import { PagedResult } from './vehicle.model';

export type UnrecognizedReason =
  | 'Blurred image'
  | 'Low confidence'
  | 'Glare'
  | 'Plate partly hidden'
  | 'No plate found';

export type UnrecognizedStatus = 'Pending' | 'Resolved' | 'Dismissed';

/** Camera capture the plate reader could not read with enough confidence (GET /unrecognized). */
export interface UnrecognizedPlateCapture {
  id: string; // e.g. UNR-0026
  time: string;
  minutesAgo: number;
  gate: string;
  camera: string;
  direction: MovementDirection;
  confidence: number | null;
  reason: UnrecognizedReason;
  guess: string;
  style: VehicleStyle;
  status: UnrecognizedStatus;
  resolvedPlate: string | null;
  resolvedBy: string | null;
  dismissedBy: string | null;
  imageUrl: string | null;
}

export interface UnrecognizedCounts {
  pending: number;
  resolved: number;
  dismissed: number;
}

export interface UnrecognizedListResponse extends PagedResult<UnrecognizedPlateCapture> {
  counts: UnrecognizedCounts;
}

export interface UnrecognizedQuery {
  status?: UnrecognizedStatus;
  gateId?: string;
  reason?: string;
  movement?: string;
  page?: number;
  pageSize?: number;
}
