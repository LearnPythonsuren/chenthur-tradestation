import type {
  AdminTenantDto,
  AuditEventDto,
  DeviceDto,
  EntitlementsDto,
  IssueLicenceRequest,
  IssueLicenceResponse,
  LicenceDto,
  LoginResponse,
  MeResponse,
  MemberDto,
  MfaConfirmResponse,
  MfaEnrollResponse,
  PagedResult,
  PlanDto,
  SessionDto,
  SystemInfo,
  TenantDto,
  TokenResponse,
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
