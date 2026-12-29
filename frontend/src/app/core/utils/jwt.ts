import { CurrentUser } from '../models/auth.model';

// ASP.NET Core's JwtBearer maps the plain "role" claim type to this full URI by default
// (ClaimTypes.Role) - confirmed directly against a real decoded token from this API, not assumed.
const ROLE_CLAIM = 'http://schemas.microsoft.com/ws/2008/06/identity/claims/role';

function base64UrlDecode(segment: string): string {
  const padded = segment.replace(/-/g, '+').replace(/_/g, '/').padEnd(segment.length + ((4 - (segment.length % 4)) % 4), '=');
  return decodeURIComponent(
    atob(padded)
      .split('')
      .map((c) => '%' + c.charCodeAt(0).toString(16).padStart(2, '0'))
      .join(''),
  );
}

// A JWT claim that appears exactly once comes back as a single string; the same claim type
// appearing more than once (e.g. several "permission" claims) comes back as an array instead -
// normalized to always be an array here so callers never have to check which shape they got.
function asArray(value: unknown): string[] {
  if (value == null) return [];
  return Array.isArray(value) ? value : [value as string];
}

export function decodeJwtPayload(token: string): CurrentUser | null {
  const parts = token.split('.');
  if (parts.length !== 3) return null;

  try {
    const payload = JSON.parse(base64UrlDecode(parts[1]));
    return {
      email: payload.email ?? '',
      tenantId: payload.tenant_id ?? '',
      roles: asArray(payload[ROLE_CLAIM]),
      permissions: asArray(payload.permission),
    };
  } catch {
    return null;
  }
}
