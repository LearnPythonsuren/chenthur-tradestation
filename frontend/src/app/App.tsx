import { QueryClientProvider } from '@tanstack/react-query';
import { useState } from 'react';
import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom';
import { AppShell } from '../components/AppShell';
import { AdminAuditPage } from '../features/admin/AdminAuditPage';
import { AdminPlansPage } from '../features/admin/AdminPlansPage';
import { AdminTenantsPage } from '../features/admin/AdminTenantsPage';
import { AuthProvider } from '../features/auth/AuthProvider';
import {
  CheckEmailPage,
  ForgotPasswordPage,
  ResetPasswordPage,
  VerifyEmailPage,
} from '../features/auth/EmailFlowPages';
import { LoginPage } from '../features/auth/LoginPage';
import { RegisterPage } from '../features/auth/RegisterPage';
import { OverviewPage } from '../features/dashboard/OverviewPage';
import { AddConnectionPage } from '../features/data-connections/AddConnectionPage';
import { ConnectionDetailPage } from '../features/data-connections/ConnectionDetailPage';
import { DataConnectionsPage } from '../features/data-connections/DataConnectionsPage';
import { PlannedPage } from '../features/planned/PlannedPage';
import { WorkspacePage } from '../features/workspace/WorkspacePage';
import { AccountSettings } from '../features/settings/AccountSettings';
import { AuditLog } from '../features/settings/AuditLog';
import { LicenceSettings } from '../features/settings/LicenceSettings';
import { OrganizationSettings } from '../features/settings/OrganizationSettings';
import { SecuritySettings } from '../features/settings/SecuritySettings';
import { SettingsLayout } from '../features/settings/SettingsLayout';
import { tenantApi } from '../services/api';
import { ThemeProvider } from '../theme/ThemeProvider';
import { RequireAuth, RequireGuest, RequirePlatformOwner } from './guards';
import { MAIN_NAV } from './navigation';
import { createQueryClient } from './queryClient';

export function AppRoutes() {
  return (
    <Routes>
      <Route element={<RequireGuest />}>
        <Route path="/login" element={<LoginPage />} />
        <Route path="/register" element={<RegisterPage />} />
      </Route>
      <Route path="/check-email" element={<CheckEmailPage />} />
      <Route path="/verify-email" element={<VerifyEmailPage />} />
      <Route path="/forgot-password" element={<ForgotPasswordPage />} />
      <Route path="/reset-password" element={<ResetPasswordPage />} />

      <Route element={<RequireAuth />}>
        <Route element={<AppShell />}>
          <Route index element={<WorkspacePage />} />
          <Route path="/getting-started" element={<OverviewPage />} />
          <Route path="/data-connections" element={<DataConnectionsPage />} />
          <Route path="/data-connections/new" element={<AddConnectionPage />} />
          <Route path="/data-connections/:id" element={<ConnectionDetailPage />} />
          {MAIN_NAV.filter((item) => item.phase).map((item) => (
            <Route key={item.path} path={item.path} element={<PlannedPage item={item} />} />
          ))}
          <Route path="/settings" element={<SettingsLayout />}>
            <Route index element={<Navigate to="account" replace />} />
            <Route path="account" element={<AccountSettings />} />
            <Route path="security" element={<SecuritySettings />} />
            <Route path="licence" element={<LicenceSettings />} />
            <Route path="organization" element={<OrganizationSettings />} />
            <Route path="audit" element={<AuditLog scope="tenant" load={(page) => tenantApi.auditEvents(page)} />} />
          </Route>
          <Route path="/admin" element={<RequirePlatformOwner />}>
            <Route index element={<Navigate to="tenants" replace />} />
            <Route path="tenants" element={<AdminTenantsPage />} />
            <Route path="plans" element={<AdminPlansPage />} />
            <Route path="audit" element={<AdminAuditPage />} />
          </Route>
          <Route path="*" element={<Navigate to="/" replace />} />
        </Route>
      </Route>
    </Routes>
  );
}

export function App() {
  const [queryClient] = useState(createQueryClient);
  return (
    <ThemeProvider>
      <QueryClientProvider client={queryClient}>
        <BrowserRouter>
          <AuthProvider>
            <AppRoutes />
          </AuthProvider>
        </BrowserRouter>
      </QueryClientProvider>
    </ThemeProvider>
  );
}
