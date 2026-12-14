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

// ---- Data connections (spec §3.3, §7.3) ----------------------------------------------------------
// Secret field values are write-only: they are sent in requests and never appear in any response.

export type ProviderEnvironment = 'Sandbox' | 'Live';

export type ConnectionStatus =
  | 'Untested'
  | 'Verified'
  | 'TestFailed'
  | 'Connecting'
  | 'Connected'
  | 'Reconnecting'
  | 'Disconnecting'
  | 'Disconnected'
  | 'Failed';

export interface ProviderFieldDto {
  key: string;
  label: string;
  /** "text" values are returned to the client; "secret" values are write-only. */
  kind: 'text' | 'secret';
  required: boolean;
  minLength: number | null;
  maxLength: number;
  help: string | null;
}

export interface ProviderDto {
  code: string;
  displayName: string;
  type: string;
  description: string;
  /** Unverified: built from the vendor's public documentation, not yet tested against the live service. */
  availability: 'Available' | 'DocumentationRequired' | 'Unverified';
  availabilityNote: string | null;
  enabled: boolean;
  /** Simulators that never deliver real market data. */
  synthetic: boolean;
  documentationUrl: string | null;
  environments: ProviderEnvironment[];
  fields: ProviderFieldDto[];
  /** One session per key: a test would end the live session, so the API refuses tests while connected. */
  testRequiresDisconnect: boolean;
}

export interface SegmentCapabilityDto {
  code: string;
  name: string;
  dataTypes: string[];
}

export interface ExchangeCapabilityDto {
  code: string;
  name: string;
  segments: SegmentCapabilityDto[];
}

/** Null means the vendor does not publish that limit. */
export interface ProviderLimitsDto {
  maxSessionsPerConnection: number | null;
  maxSubscriptions: number | null;
  maxSubscriptionsPerRequest: number | null;
  requestsPerSecond: number | null;
}

export interface ProviderCapabilitiesDto {
  providerCode: string;
  synthetic: boolean;
  dataTypes: string[];
  exchanges: ExchangeCapabilityDto[];
  limits: ProviderLimitsDto;
  supportsMultiplexedSession: boolean;
  providesExchangeTimestamps: boolean;
  providesSequenceNumbers: boolean;
}

export interface ConnectionTestSummaryDto {
  testedAt: string;
  succeeded: boolean;
  errorCode: string | null;
  message: string | null;
  latencyMs: number | null;
}

export interface ConnectionErrorDto {
  code: string;
  message: string | null;
  at: string;
}

export interface RateLimitDto {
  scope: string;
  limit: number | null;
  remaining: number | null;
  resetsAt: string | null;
}

export interface ProviderConnectionDto {
  id: string;
  providerCode: string;
  providerName: string;
  synthetic: boolean;
  displayName: string;
  environment: ProviderEnvironment;
  status: ConnectionStatus;
  desiredState: 'Connected' | 'Disconnected';
  settings: Record<string, string>;
  /** Masked hints by secret key, such as "…a1b2" (empty for short values). Never the values. */
  credentialHints: Record<string, string>;
  credentialsUpdatedAt: string;
  selectedSegments: Record<string, string[]>;
  lastTest: ConnectionTestSummaryDto | null;
  lastConnectedAt: string | null;
  lastDisconnectedAt: string | null;
  lastError: ConnectionErrorDto | null;
  createdAt: string;
  updatedAt: string;
}

export interface CreateProviderConnectionRequest {
  providerCode: string;
  displayName: string;
  environment: ProviderEnvironment;
  settings: Record<string, string>;
  secrets: Record<string, string>;
}

export interface UpdateProviderConnectionRequest {
  displayName?: string;
  /** Exchange code to segment codes. An empty object means "every segment the account is entitled to". */
  selectedSegments?: Record<string, string[]>;
}

export interface ReplaceProviderCredentialsRequest {
  settings: Record<string, string>;
  secrets: Record<string, string>;
}

export interface ConnectionTestResponse {
  succeeded: boolean;
  errorCode: string | null;
  message: string | null;
  latencyMs: number;
  entitlementCount: number;
  rateLimit: RateLimitDto | null;
  connection: ProviderConnectionDto;
}

export interface ProviderConnectionHealthDto {
  connectionId: string;
  status: ConnectionStatus;
  desiredState: 'Connected' | 'Disconnected';
  /** Connect was requested but no market-data worker has picked the session up yet. */
  waitingForWorker: boolean;
  /** The session should be live but no worker has reported within the stale threshold. */
  stale: boolean;
  staleAfterSeconds: number;
  lastHeartbeatAt: string | null;
  heartbeatAgeSeconds: number | null;
  lastConnectedAt: string | null;
  lastDisconnectedAt: string | null;
  eventsReceived: number;
  lastEventAt: string | null;
  reconnectAttempts: number;
  nextRetryAt: string | null;
  lastError: ConnectionErrorDto | null;
  rateLimit: RateLimitDto | null;
  lastTest: ConnectionTestSummaryDto | null;
  accountCapabilities: ProviderCapabilitiesDto | null;
  checkedAt: string;
}

export interface ProviderEntitlementDto {
  id: string;
  exchangeCode: string;
  segmentCode: string;
  dataType: string;
  status: 'Active' | 'Inactive';
  validFrom: string;
  validTo: string | null;
  source: 'ProviderReported' | 'Declared';
  verifiedAt: string | null;
  effective: boolean;
}

// Instruments and market data (Phase 3). Prices and quantities are decimal strings; times are UTC ISO-8601.

export interface ExchangeSegmentDto {
  code: string;
  name: string;
}

export interface ExchangeDto {
  code: string;
  name: string;
  countryCode: string | null;
  timezone: string;
  synthetic: boolean;
  /** Segments the tenant's own data connections are entitled to. */
  segments: ExchangeSegmentDto[];
}

export type InstrumentType = 'Equity' | 'Index' | 'Future' | 'Option' | 'Other';

export interface InstrumentDto {
  id: string;
  exchangeCode: string;
  segmentCode: string;
  symbol: string;
  name: string;
  assetClass: string;
  instrumentType: InstrumentType;
  quoteCurrency: string;
  /** yyyy-MM-dd in the exchange's calendar. */
  expiryDate: string | null;
  strikePrice: string | null;
  optionType: 'Call' | 'Put' | null;
  lotSize: string | null;
  tickSize: string | null;
  isin: string | null;
  underlying: string | null;
  active: boolean;
  synthetic: boolean;
}

export interface InstrumentSearchResponse {
  items: InstrumentDto[];
  truncated: boolean;
}

/** Quality flags the platform attaches to a quote. */
export type QuoteQuality =
  'Synthetic' | 'NoExchangeTimestamp' | 'NoSequenceNumber' | 'SequenceGap' | 'Delayed' | string;

export interface MarketQuoteDto {
  instrumentId: string;
  providerConnectionId: string;
  providerCode: string;
  last: string | null;
  lastQuantity: string | null;
  bid: string | null;
  bidQuantity: string | null;
  ask: string | null;
  askQuantity: string | null;
  open: string | null;
  high: string | null;
  low: string | null;
  close: string | null;
  previousClose: string | null;
  change: string | null;
  changePercent: string | null;
  volume: string | null;
  turnover: string | null;
  averagePrice: string | null;
  openInterest: string | null;
  openInterestChange: string | null;
  /** Provider-reported exchange time; null when the provider sends none. Never the receive time. */
  exchangeTimestampUtc: string | null;
  providerTimestampUtc: string | null;
  receivedAtUtc: string;
  publishedAtUtc: string;
  sequenceNumber: number | null;
  quality: QuoteQuality[];
}

export type FeedState = 'Connected' | 'Stale' | 'Reconnecting' | 'Disconnected' | string;

export interface FeedStatusDto {
  providerConnectionId: string;
  providerCode: string;
  state: FeedState;
  lastEventAtUtc: string | null;
  subscriptions: number;
  pendingSubscriptions: number;
  staleInstruments: number;
  sequenceGaps: number;
  notice: string | null;
  atUtc: string;
}

export interface SubscriptionRejectionDto {
  instrumentId: string;
  code: string;
  message: string;
}

export interface SubscribeResultDto {
  accepted: string[];
  snapshots: MarketQuoteDto[];
  rejected: SubscriptionRejectionDto[];
  subscribed: number;
  limit: number;
}

export interface PingResultDto {
  serverTimeUtc: string;
  subscriptions: number;
  limit: number;
}
