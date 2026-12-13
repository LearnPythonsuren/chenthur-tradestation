import { useQueryClient } from '@tanstack/react-query';
import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react';
import { authApi } from '../../services/api';
import { onSessionExpired, refreshSession, setAccessToken } from '../../services/http';
import type { LoginResponse, MeResponse } from '../../types/api';

export type AuthStatus = 'loading' | 'anonymous' | 'authenticated';

export type LoginOutcome = { kind: 'signed-in' } | { kind: 'mfa-required'; challengeToken: string };

interface AuthContextValue {
  status: AuthStatus;
  me: MeResponse | null;
  login: (email: string, password: string) => Promise<LoginOutcome>;
  completeMfa: (challengeToken: string, input: { code?: string; recoveryCode?: string }) => Promise<void>;
  logout: () => Promise<void>;
  reloadMe: () => Promise<void>;
}

const AuthContext = createContext<AuthContextValue | null>(null);

export function AuthProvider({ children }: { children: ReactNode }) {
  const [status, setStatus] = useState<AuthStatus>('loading');
  const [me, setMe] = useState<MeResponse | null>(null);
  const queryClient = useQueryClient();

  const signOutLocally = useCallback(() => {
    setAccessToken(null);
    setMe(null);
    setStatus('anonymous');
    queryClient.clear();
  }, [queryClient]);

  const loadMe = useCallback(async () => {
    const profile = await authApi.me();
    setMe(profile);
    setStatus('authenticated');
  }, []);

  // Restore the session from the HttpOnly refresh cookie on start-up.
  useEffect(() => {
    let cancelled = false;
    void (async () => {
      const tokens = await refreshSession();
      if (cancelled) return;
      if (!tokens) {
        setStatus('anonymous');
        return;
      }
      try {
        await loadMe();
      } catch {
        if (!cancelled) signOutLocally();
      }
    })();
    return () => {
      cancelled = true;
    };
  }, [loadMe, signOutLocally]);

  useEffect(() => onSessionExpired(signOutLocally), [signOutLocally]);

  const acceptTokens = useCallback(
    async (response: LoginResponse) => {
      if (!response.tokens) throw new Error('The server did not return a session.');
      setAccessToken(response.tokens.accessToken);
      await loadMe();
    },
    [loadMe],
  );

  const login = useCallback(
    async (email: string, password: string): Promise<LoginOutcome> => {
      const response = await authApi.login(email, password);
      if (response.mfaRequired && response.mfaChallengeToken) {
        return { kind: 'mfa-required', challengeToken: response.mfaChallengeToken };
      }
      await acceptTokens(response);
      return { kind: 'signed-in' };
    },
    [acceptTokens],
  );

  const completeMfa = useCallback(
    async (challengeToken: string, input: { code?: string; recoveryCode?: string }) => {
      await acceptTokens(await authApi.verifyMfa(challengeToken, input));
    },
    [acceptTokens],
  );

  const logout = useCallback(async () => {
    try {
      await authApi.logout();
    } finally {
      signOutLocally();
    }
  }, [signOutLocally]);

  const value = useMemo<AuthContextValue>(
    () => ({ status, me, login, completeMfa, logout, reloadMe: loadMe }),
    [status, me, login, completeMfa, logout, loadMe],
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}

export function useAuth(): AuthContextValue {
  const ctx = useContext(AuthContext);
  if (!ctx) throw new Error('useAuth must be used inside AuthProvider');
  return ctx;
}

/** Use inside authenticated routes only. */
export function useMe(): MeResponse {
  const { me } = useAuth();
  if (!me) throw new Error('useMe used outside an authenticated route');
  return me;
}
