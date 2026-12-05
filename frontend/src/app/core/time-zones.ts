import { safeZone } from './time';

/** Zones offered in the schedule picker. The server accepts any valid IANA name; this list just keeps the menu short. */
const COMMON_ZONES = [
  'UTC',
  'America/New_York', 'America/Chicago', 'America/Denver', 'America/Phoenix', 'America/Los_Angeles', 'America/Anchorage', 'Pacific/Honolulu',
  'America/Toronto', 'America/Vancouver', 'America/Mexico_City', 'America/Bogota', 'America/Sao_Paulo', 'America/Argentina/Buenos_Aires',
  'Europe/London', 'Europe/Dublin', 'Europe/Lisbon', 'Europe/Paris', 'Europe/Berlin', 'Europe/Madrid', 'Europe/Rome', 'Europe/Amsterdam',
  'Europe/Athens', 'Europe/Istanbul', 'Europe/Moscow',
  'Africa/Cairo', 'Africa/Lagos', 'Africa/Nairobi', 'Africa/Johannesburg',
  'Asia/Dubai', 'Asia/Karachi', 'Asia/Kolkata', 'Asia/Dhaka', 'Asia/Bangkok', 'Asia/Jakarta', 'Asia/Singapore', 'Asia/Hong_Kong',
  'Asia/Shanghai', 'Asia/Manila', 'Asia/Tokyo', 'Asia/Seoul',
  'Australia/Perth', 'Australia/Sydney', 'Pacific/Auckland',
];

export interface ZoneOption {
  value: string;
  label: string;
}

/** The menu for the zone picker: the workspace zone first, then the rest. Extra ids (a post's own zone) are added if missing. */
export function zoneOptions(workspaceZone: string, ...extra: (string | null | undefined)[]): ZoneOption[] {
  const ids = new Set<string>([workspaceZone, ...extra.filter((z): z is string => !!z && safeZone(z) === z), ...COMMON_ZONES]);
  const known = [...ids].filter((z) => safeZone(z) === z);
  const rest = known.filter((z) => z !== workspaceZone).sort((a, b) => a.localeCompare(b));
  return [workspaceZone, ...rest].map((z) => ({ value: z, label: z === workspaceZone ? `${z.replace(/_/g, ' ')} (your workspace)` : z.replace(/_/g, ' ') }));
}
