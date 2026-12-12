// Mirrors backend/src/TradeStation.Contracts. Timestamps are ISO-8601 UTC strings; render them with utils/time.

export interface ErrorBody {
  code: string;
  message: string;
  correlationId: string;
  details?: Record<string, string[]> | null;
}

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  total: number;
}

export interface SystemInfo {
  product: string;
  vendor: string;
  version: string;
  deploymentMode: string;
  defaultTimezone: string;
  demoMode: boolean;
  liveTradingAvailable: boolean;
  paperTradingAvailable: boolean;
}

export interface TokenResponse {
  accessToken: string;
  accessTokenExpiresAt: string;
  refreshToken: string | null;
  refreshTokenExpiresAt: string;
  sessionId: string;
}

export interface LoginResponse {
  mfaRequired: boolean;
  mfaChallengeToken: string | null;
  tokens: TokenResponse | null;
}

export type PlatformRole = 'None' | 'PlatformOwner' | 'SupportOperator';
export type TenantRole = 'TenantOwner' | 'IndividualClient' | 'Trader' | 'StrategyOperator' | 'ReadOnly';

export interface MeResponse {
  userId: string;
  email: string;
  displayName: string;
  emailVerified: boolean;
  mfaEnabled: boolean;
  platformRole: PlatformRole;
  tenantId: string;
  tenantName: string;
  tenantRole: TenantRole;
  timezone: string;
  authMethods: string[];
}

export interface SessionDto {
  id: string;
  deviceName: string | null;
  userAgent: string | null;
  startedAt: string;
  lastActiveAt: string;
  expiresAt: string;
  current: boolean;
}

export interface MfaEnrollResponse {
  secret: string;
  otpAuthUri: string;
}

export interface MfaConfirmResponse {
  recoveryCodes: string[];
}

export interface TenantDto {
  id: string;
  name: string;
  tenantType: string;
  deploymentMode: string;
  status: string;
  timezone: string;
  createdAt: string;
}

export interface MemberDto {
  userId: string;
  email: string;
  displayName: string;
  role: TenantRole;
  status: string;
  joinedAt: string;
}

export interface AuditEventDto {
  id: string;
  tenantId: string | null;
  actorUserId: string | null;
  action: string;
  resourceType: string;
  resourceId: string | null;
  correlationId: string;
  metadata: Record<string, string | null>;
  createdAt: string;
}

export type LicenceStatus = 'Pending' | 'Active' | 'Grace' | 'Suspended' | 'Expired' | 'Revoked';

export interface LicenceDto {
  id: string;
  planCode: string;
  planName: string;
  status: LicenceStatus;
  isTrial: boolean;
  startsAt: string;
  expiresAt: string | null;
  graceUntil: string | null;
  maxDevices: number;
  activeDevices: number;
  keyHint: string;
  statusReason: string | null;
}

export interface EntitlementsDto {
  licenceStatus: LicenceStatus | 'None';
  planCode: string | null;
  features: Record<string, boolean>;
  limits: Record<string, number>;
  notice: string;
}

export interface DeviceDto {
  id: string;
  deviceName: string;
  activatedAt: string;
  lastSeenAt: string;
  deactivatedAt: string | null;
}

/** Prices are exact decimals on the server. The UI only displays them; it never calculates with them. */
export interface PlanDto {
  id: string;
  code: string;
  name: string;
  billingPeriod: string;
  price: number;
  currency: string;
  taxRatePercent: number;
  priceIncludesTax: boolean;
  features: Record<string, boolean>;
  limits: Record<string, number>;
  active: boolean;
  updatedAt: string;
}

export type UpsertPlanRequest = Omit<PlanDto, 'id' | 'updatedAt'>;

export interface AdminTenantDto {
  id: string;
  name: string;
  tenantType: string;
  deploymentMode: string;
  status: string;
  ownerEmail: string;
  createdAt: string;
  currentLicence: LicenceDto | null;
}

export interface IssueLicenceRequest {
  tenantId: string;
  planCode: string;
  startsAt?: string | null;
  expiresAt?: string | null;
  graceDays?: number | null;
  maxDevices?: number | null;
  isTrial?: boolean;
}

export interface IssueLicenceResponse {
  licence: LicenceDto;
  licenceKey: string;
}
