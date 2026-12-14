import type {
  AdminTenantDto,
  AuditEventDto,
  ConnectionTestResponse,
  CreateProviderConnectionRequest,
  DeviceDto,
  EntitlementsDto,
  ExchangeDto,
  InstrumentDto,
  InstrumentSearchResponse,
  InstrumentType,
  IssueLicenceRequest,
  IssueLicenceResponse,
  LicenceDto,
  LoginResponse,
  MarketQuoteDto,
  MeResponse,
  MemberDto,
  MfaConfirmResponse,
  MfaEnrollResponse,
  PagedResult,
  PlanDto,
  ProviderCapabilitiesDto,
  ProviderConnectionDto,
  ProviderConnectionHealthDto,
  ProviderDto,
  ProviderEntitlementDto,
  ReplaceProviderCredentialsRequest,
  SessionDto,
  SystemInfo,
  TenantDto,
  TokenResponse,
  UpdateProviderConnectionRequest,
  UpsertPlanRequest,
} from '../types/api';
import { describeBrowser, getDeviceId } from './device';
import { request } from './http';

const anon = { auth: false } as const;

export const systemApi = {
  info: () => request<SystemInfo>('/system/info', anon),
};

export const authApi = {
  register: (body: { email: string; password: string; displayName: string; tenantName?: string; timezone?: string }) =>
    request<{ message: string }>('/auth/register', { ...anon, method: 'POST', body }),
  login: (email: string, password: string) =>
    request<LoginResponse>('/auth/login', {
      ...anon,
      method: 'POST',
      body: { email, password, deviceId: getDeviceId(), deviceName: describeBrowser(), tokenDelivery: 'cookie' },
    }),
  verifyMfa: (challengeToken: string, code: { code?: string; recoveryCode?: string }) =>
    request<LoginResponse>('/auth/mfa/verify', {
      ...anon,
      method: 'POST',
      body: { challengeToken, ...code, tokenDelivery: 'cookie' },
    }),
  logout: () => request<undefined>('/auth/logout', { ...anon, method: 'POST', body: {} }),
  verifyEmail: (token: string) =>
    request<undefined>('/auth/verify-email', { ...anon, method: 'POST', body: { token } }),
  resendVerification: (email: string) =>
    request<{ message: string }>('/auth/resend-verification', { ...anon, method: 'POST', body: { email } }),
  forgotPassword: (email: string) =>
    request<{ message: string }>('/auth/forgot-password', { ...anon, method: 'POST', body: { email } }),
  resetPassword: (token: string, newPassword: string) =>
    request<undefined>('/auth/reset-password', { ...anon, method: 'POST', body: { token, newPassword } }),
  changePassword: (currentPassword: string, newPassword: string) =>
    request<undefined>('/auth/change-password', { method: 'POST', body: { currentPassword, newPassword } }),
  me: () => request<MeResponse>('/auth/me'),
  sessions: () => request<SessionDto[]>('/auth/sessions'),
  revokeSession: (id: string) => request<undefined>(`/auth/sessions/${encodeURIComponent(id)}`, { method: 'DELETE' }),
  mfaEnroll: () => request<MfaEnrollResponse>('/auth/mfa/enroll', { method: 'POST' }),
  mfaConfirm: (code: string) =>
    request<MfaConfirmResponse>('/auth/mfa/enroll/confirm', { method: 'POST', body: { code } }),
  mfaDisable: (password: string, code: string) =>
    request<undefined>('/auth/mfa/disable', { method: 'POST', body: { password, code } }),
};

export type { TokenResponse };

export const tenantApi = {
  get: () => request<TenantDto>('/tenant'),
  update: (body: { name?: string; timezone?: string }) => request<TenantDto>('/tenant', { method: 'PATCH', body }),
  members: () => request<MemberDto[]>('/tenant/members'),
  auditEvents: (page = 1, pageSize = 50) =>
    request<PagedResult<AuditEventDto>>(`/tenant/audit-events?page=${page}&pageSize=${pageSize}`),
};

export const licenceApi = {
  list: () => request<LicenceDto[]>('/licences'),
  current: () => request<LicenceDto>('/licences/current'),
  features: () => request<EntitlementsDto>('/licences/features'),
  devices: () => request<DeviceDto[]>('/licences/devices'),
  deactivateDevice: (activationId: string) =>
    request<undefined>('/licences/deactivate-device', { method: 'POST', body: { activationId } }),
};

export const adminApi = {
  plans: () => request<PlanDto[]>('/admin/plans'),
  createPlan: (body: UpsertPlanRequest) => request<PlanDto>('/admin/plans', { method: 'POST', body }),
  updatePlan: (id: string, body: UpsertPlanRequest) => request<PlanDto>(`/admin/plans/${id}`, { method: 'PUT', body }),
  tenants: (search: string, page = 1) =>
    request<PagedResult<AdminTenantDto>>(
      `/admin/tenants?search=${encodeURIComponent(search)}&page=${page}&pageSize=25`,
    ),
  tenantLicences: (tenantId: string) => request<LicenceDto[]>(`/admin/tenants/${tenantId}/licences`),
  issueLicence: (body: IssueLicenceRequest) =>
    request<IssueLicenceResponse>('/admin/licences', { method: 'POST', body }),
  suspend: (id: string, reason: string) =>
    request<LicenceDto>(`/admin/licences/${id}/suspend`, { method: 'POST', body: { reason } }),
  reinstate: (id: string) => request<LicenceDto>(`/admin/licences/${id}/reinstate`, { method: 'POST' }),
  revoke: (id: string, reason: string) =>
    request<LicenceDto>(`/admin/licences/${id}/revoke`, { method: 'POST', body: { reason } }),
  extend: (id: string, expiresAt: string, graceDays?: number) =>
    request<LicenceDto>(`/admin/licences/${id}/extend`, { method: 'POST', body: { expiresAt, graceDays } }),
  auditEvents: (tenantId?: string, page = 1) =>
    request<PagedResult<AuditEventDto>>(
      `/admin/audit-events?page=${page}&pageSize=50${tenantId ? `&tenantId=${encodeURIComponent(tenantId)}` : ''}`,
    ),
};

export const providerApi = {
  list: () => request<ProviderDto[]>('/providers'),
  capabilities: (code: string) =>
    request<ProviderCapabilitiesDto>(`/providers/${encodeURIComponent(code)}/capabilities`),
};

const connectionPath = (id: string) => `/provider-connections/${encodeURIComponent(id)}`;

/** Secrets go out in create and replace requests only; no response ever carries them back. */
export const connectionApi = {
  list: () => request<ProviderConnectionDto[]>('/provider-connections'),
  get: (id: string) => request<ProviderConnectionDto>(connectionPath(id)),
  create: (body: CreateProviderConnectionRequest) =>
    request<ProviderConnectionDto>('/provider-connections', { method: 'POST', body }),
  update: (id: string, body: UpdateProviderConnectionRequest) =>
    request<ProviderConnectionDto>(connectionPath(id), { method: 'PATCH', body }),
  replaceCredentials: (id: string, body: ReplaceProviderCredentialsRequest) =>
    request<ProviderConnectionDto>(`${connectionPath(id)}/credentials`, { method: 'PUT', body }),
  test: (id: string) => request<ConnectionTestResponse>(`${connectionPath(id)}/test`, { method: 'POST' }),
  connect: (id: string) => request<ProviderConnectionDto>(`${connectionPath(id)}/connect`, { method: 'POST' }),
  disconnect: (id: string) => request<ProviderConnectionDto>(`${connectionPath(id)}/disconnect`, { method: 'POST' }),
  remove: (id: string) => request<undefined>(connectionPath(id), { method: 'DELETE' }),
  health: (id: string) => request<ProviderConnectionHealthDto>(`${connectionPath(id)}/health`),
  entitlements: (id: string) => request<ProviderEntitlementDto[]>(`${connectionPath(id)}/entitlements`),
};

export interface InstrumentSearchParams {
  q: string;
  exchange?: string;
  segment?: string;
  type?: InstrumentType;
  limit?: number;
}

/** Instruments and quotes the tenant's own data connections are entitled to. */
export const marketApi = {
  exchanges: () => request<ExchangeDto[]>('/exchanges'),
  search: (params: InstrumentSearchParams, signal?: AbortSignal) => {
    const query = new URLSearchParams({ q: params.q });
    if (params.exchange) query.set('exchange', params.exchange);
    if (params.segment) query.set('segment', params.segment);
    if (params.type) query.set('type', params.type);
    if (params.limit) query.set('limit', String(params.limit));
    return request<InstrumentSearchResponse>(`/instruments/search?${query.toString()}`, { signal });
  },
  instrument: (id: string) => request<InstrumentDto>(`/instruments/${encodeURIComponent(id)}`),
  /** At most 200 ids per call. */
  instruments: (ids: readonly string[]) =>
    request<InstrumentDto[]>(`/instruments?ids=${ids.map(encodeURIComponent).join(',')}`),
  quote: (instrumentId: string) => request<MarketQuoteDto>(`/market/quote/${encodeURIComponent(instrumentId)}`),
};
