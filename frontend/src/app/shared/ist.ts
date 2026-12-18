/** Date helpers. The API sends UTC ISO strings; everything on screen is Indian Standard Time (IST). */
const IST = 'Asia/Kolkata';

function parts(iso: string | null | undefined, hour12: boolean) {
  if (!iso) return null;
  const d = new Date(iso);
  if (isNaN(d.getTime())) return null;
  const f = new Intl.DateTimeFormat('en-GB', {
    timeZone: IST, day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12,
  });
  const m: Record<string, string> = {};
  for (const p of f.formatToParts(d)) m[p.type] = p.value;
  return m;
}

export function formatIstTime(iso: string | null | undefined, hour12 = true): string {
  const p = parts(iso, hour12);
  if (!p) return '—';
  return hour12 ? `${p['hour']}:${p['minute']} ${(p['dayPeriod'] ?? '').toUpperCase()}`.trim() : `${p['hour']}:${p['minute']}`;
}

export function formatIstDate(iso: string | null | undefined): string {
  const p = parts(iso, true);
  return p ? `${p['day']} ${p['month']} ${p['year']}` : '—';
}

export function formatIstDateTime(iso: string | null | undefined, hour12 = true): string {
  const p = parts(iso, hour12);
  return p ? `${p['day']} ${p['month']} ${p['year']}, ${formatIstTime(iso, hour12)}` : '—';
}

/** "18 Dec, 10:06 AM" : compact form for narrow table cells. */
export function formatIstShort(iso: string | null | undefined, hour12 = true): string {
  const p = parts(iso, hour12);
  return p ? `${p['day']} ${p['month']}, ${formatIstTime(iso, hour12)}` : '—';
}

/** yyyy-MM-dd of the IST calendar day that contains the instant (or of "now"). */
export function istDateKey(iso?: string | Date | null): string {
  const d = iso ? new Date(iso) : new Date();
  const f = new Intl.DateTimeFormat('en-CA', { timeZone: IST, year: 'numeric', month: '2-digit', day: '2-digit' });
  return f.format(d);
}

export function formatMinutes(totalMins: number): string {
  const h = Math.floor(totalMins / 60);
  const m = totalMins % 60;
  return h > 0 ? `${h} h ${m} m` : `${m} m`;
}

export function normalizePlate(plate: string): string {
  return String(plate || '').replace(/[^A-Za-z0-9]/g, '').toUpperCase();
}

export function vehicleTypeLabel(style: string): string {
  const map: Record<string, string> = { sedan: 'Car', suv: 'Car', car: 'Car', bike: 'Bike', auto: 'Auto', van: 'Van', pickup: 'Van', bus: 'Bus', lorry: 'Lorry', truck: 'Lorry' };
  return map[style] ?? 'Car';
}
