import { Navigate, Outlet, useLocation } from 'react-router-dom';
import { Loading } from '../components/ui';
import { useAuth } from '../features/auth/AuthProvider';

export function RequireAuth() {
  const { status } = useAuth();
  const location = useLocation();
  if (status === 'loading') return <Loading label="Restoring your session…" />;
  if (status === 'anonymous') {
    return <Navigate to="/login" replace state={{ from: location.pathname + location.search }} />;
  }
  return <Outlet />;
}

export function RequireGuest() {
  const { status } = useAuth();
  if (status === 'loading') return <Loading label="Restoring your session…" />;
  if (status === 'authenticated') return <Navigate to="/" replace />;
  return <Outlet />;
}

/** Client-side convenience only: the API enforces platform roles and MFA on every admin call. */
export function RequirePlatformOwner() {
  const { me } = useAuth();
  if (me?.platformRole !== 'PlatformOwner') return <Navigate to="/" replace />;
  if (!me.authMethods.includes('mfa')) {
    return (
      <div className="card" role="alert">
        <h2>Multi-factor sign-in required</h2>
        <p>
          Administration requires a session signed in with multi-factor authentication. Enable MFA under{' '}
          <a href="/settings/security">Settings → Security</a>, then sign out and sign in again.
        </p>
      </div>
    );
  }
  return <Outlet />;
}
