import { decodeJwtPayload } from './jwt';

const ROLE_CLAIM = 'http://schemas.microsoft.com/ws/2008/06/identity/claims/role';

function encodeSegment(payload: unknown): string {
  const json = JSON.stringify(payload);
  return btoa(unescape(encodeURIComponent(json))).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

function fakeJwt(payload: unknown): string {
  return `${encodeSegment({ alg: 'HS256', typ: 'JWT' })}.${encodeSegment(payload)}.fake-signature`;
}

describe('decodeJwtPayload', () => {
  it('returns null for a malformed token', () => {
    expect(decodeJwtPayload('not-a-jwt')).toBeNull();
  });

  it('normalizes a single role/permission claim into an array', () => {
    const token = fakeJwt({
      email: 'admin@acme.test',
      tenant_id: 'tenant-1',
      [ROLE_CLAIM]: 'TenantAdmin',
      permission: 'tickets.delete',
    });

    const user = decodeJwtPayload(token);

    expect(user).toEqual({
      email: 'admin@acme.test',
      tenantId: 'tenant-1',
      roles: ['TenantAdmin'],
      permissions: ['tickets.delete'],
    });
  });

  it('preserves multiple role/permission claims already shaped as arrays', () => {
    const token = fakeJwt({
      email: 'agent@acme.test',
      tenant_id: 'tenant-1',
      [ROLE_CLAIM]: ['Agent', 'Billing'],
      permission: ['tickets.read', 'customers.read'],
    });

    const user = decodeJwtPayload(token);

    expect(user?.roles).toEqual(['Agent', 'Billing']);
    expect(user?.permissions).toEqual(['tickets.read', 'customers.read']);
  });

  it('defaults to empty arrays when role/permission claims are absent', () => {
    const token = fakeJwt({ email: 'nobody@acme.test', tenant_id: 'tenant-1' });

    const user = decodeJwtPayload(token);

    expect(user?.roles).toEqual([]);
    expect(user?.permissions).toEqual([]);
  });
});
