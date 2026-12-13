import { useQuery } from '@tanstack/react-query';
import { useEffect, useRef, useState } from 'react';
import { Link, NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom';
import { ADMIN_NAV, MAIN_NAV } from '../app/navigation';
import { useAuth, useMe } from '../features/auth/AuthProvider';
import { AccountFigures } from '../features/workspace/AccountFigures';
import { Icon } from '../features/workspace/Icon';
import { MarketProvider, useMarket } from '../features/workspace/market/MarketProvider';
import { licenceApi, systemApi } from '../services/api';
import { useTheme } from '../theme/ThemeProvider';
import { Logo } from './ui';

function useClock(timeZone: string): string {
  const format = () =>
    new Intl.DateTimeFormat('en-IN', {
      timeZone,
      hour: '2-digit',
      minute: '2-digit',
      second: '2-digit',
      hour12: false,
      timeZoneName: 'short',
    }).format(new Date());
  const [now, setNow] = useState(format);
  useEffect(() => {
    const id = window.setInterval(() => setNow(format()), 1000);
    return () => window.clearInterval(id);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [timeZone]);
  return now;
}

export function TopBar({ navOpen, onToggleNav }: { navOpen: boolean; onToggleNav(): void }) {
  const me = useMe();
  const { logout } = useAuth();
  const { theme, toggleTheme } = useTheme();
  const navigate = useNavigate();
  const clock = useClock(me.timezone);
  const system = useQuery({ queryKey: ['system-info'], queryFn: systemApi.info, refetchInterval: 60_000, retry: 1 });
  const [menuOpen, setMenuOpen] = useState(false);
  const menuRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!menuOpen) return;
    const close = (e: MouseEvent | KeyboardEvent) => {
      if (e instanceof KeyboardEvent ? e.key === 'Escape' : !menuRef.current?.contains(e.target as Node)) {
        setMenuOpen(false);
      }
    };
    document.addEventListener('mousedown', close);
    document.addEventListener('keydown', close);
    return () => {
      document.removeEventListener('mousedown', close);
      document.removeEventListener('keydown', close);
    };
  }, [menuOpen]);

  const apiOnline = system.isSuccess;
  const market = useMarket();
  const initials = me.displayName
    .split(/\s+/)
    .map((part) => part[0] ?? '')
    .join('')
    .slice(0, 2)
    .toUpperCase();
  return (
    <header className="topbar">
      <button
        type="button"
        className="icon-btn"
        onClick={onToggleNav}
        aria-expanded={navOpen}
        aria-controls="sidenav"
        aria-label={navOpen ? 'Hide navigation' : 'Show navigation'}
        title={navOpen ? 'Hide navigation' : 'Show navigation'}
      >
        <Icon name="menu" size={18} />
      </button>
      <Link to="/" className="brand" aria-label="Chenthur TradeStation, workspace">
        <Logo />
        <span className="brand-name">Chenthur TradeStation</span>
      </Link>
      {system.data?.demoMode && (
        <span className="badge badge-demo" title="Demo mode: simulated data only. Nothing on screen is live.">
          DEMO
        </span>
      )}
      <AccountFigures />
      <div className="status-group" aria-label="Status">
        <span className="status" title="Selected market">
          <span className="sr-only">Market: </span>
          <strong>India · NSE/BSE</strong>
        </span>
        <span
          className="status"
          title="Session state comes from an authorized exchange calendar via your data connection. None is configured."
        >
          Session: <strong>unavailable</strong>
        </span>
        <span className="status mono" title={`Your timezone: ${me.timezone}`}>
          {clock}
        </span>
        <span className="status" style={{ color: apiOnline ? 'var(--success)' : 'var(--danger)' }}>
          <span className="dot" aria-hidden="true" /> {apiOnline ? 'Server connected' : 'Server unreachable'}
        </span>
        {market.mode === 'demo' ? (
          <span className="status" style={{ color: 'var(--demo)' }} title="Simulated in this browser. Not market data.">
            <span className="dot" aria-hidden="true" /> Demo data
          </span>
        ) : (
          <span className="status" title="Connect your own authorized provider under Data Connections (Phase 2).">
            <span className="dot" aria-hidden="true" /> No data connection
          </span>
        )}
      </div>
      <span
        className="badge badge-paper"
        title="Live trading is off. Paper trading arrives in Phase 5; live execution needs explicit opt-in (Phase 6)."
      >
        PAPER
      </span>
      <Link to="/alerts" className="icon-btn" aria-label="Alerts: none" title="Alerts">
        <Icon name="bell" size={17} />
      </Link>
      <button
        type="button"
        className="icon-btn"
        onClick={toggleTheme}
        aria-label={theme === 'dark' ? 'Switch to light theme' : 'Switch to dark theme'}
        title={theme === 'dark' ? 'Switch to light theme' : 'Switch to dark theme'}
      >
        <Icon name={theme === 'dark' ? 'sun' : 'moon'} size={17} />
      </button>
      <div className="menu" ref={menuRef}>
        <button
          type="button"
          className="user-btn"
          aria-haspopup="menu"
          aria-expanded={menuOpen}
          onClick={() => setMenuOpen((o) => !o)}
        >
          <span className="avatar" aria-hidden="true">
            {initials}
          </span>
          {me.displayName}
        </button>
        {menuOpen && (
          <div className="menu-panel" role="menu">
            <div style={{ padding: '0.45rem 0.6rem' }}>
              <div style={{ fontWeight: 600 }}>{me.displayName}</div>
              <div className="muted">{me.email}</div>
              <div className="muted">
                {me.tenantName} · {me.tenantRole}
              </div>
            </div>
            <Link role="menuitem" className="menu-item" to="/settings/account" onClick={() => setMenuOpen(false)}>
              Settings
            </Link>
            {me.platformRole === 'PlatformOwner' && (
              <Link role="menuitem" className="menu-item" to="/admin/tenants" onClick={() => setMenuOpen(false)}>
                Administration
              </Link>
            )}
            <button
              role="menuitem"
              type="button"
              className="menu-item"
              onClick={async () => {
                setMenuOpen(false);
                await logout();
                navigate('/login');
              }}
            >
              Sign out
            </button>
          </div>
        )}
      </div>
    </header>
  );
}

function SideNav() {
  const me = useMe();
  const entitlements = useQuery({ queryKey: ['entitlements'], queryFn: licenceApi.features });
  const features = entitlements.data?.features;
  return (
    <nav className="sidenav" id="sidenav" aria-label="Main">
      {MAIN_NAV.map((item) => {
        const notInPlan = item.feature && features ? !features[item.feature] : false;
        return (
          <NavLink key={item.path} to={item.path} end={item.path === '/'} title={item.summary}>
            <span>{item.label}</span>
            {notInPlan ? (
              <span className="tag">Upgrade</span>
            ) : item.phase ? (
              <span className="tag">P{item.phase}</span>
            ) : null}
          </NavLink>
        );
      })}
      {me.platformRole === 'PlatformOwner' && (
        <>
          <h2>Administration</h2>
          {ADMIN_NAV.map((item) => (
            <NavLink key={item.path} to={item.path} title={item.summary}>
              {item.label}
            </NavLink>
          ))}
        </>
      )}
    </nav>
  );
}

type NavPreference = 'auto' | 'open' | 'closed';
const NAV_KEY = 'ts.nav';

/** The navigation starts hidden on the workspace (which needs the width) and shown elsewhere. */
function useNavPreference(onWorkspace: boolean) {
  const [pref, setPref] = useState<NavPreference>(() => {
    const stored = localStorage.getItem(NAV_KEY);
    return stored === 'open' || stored === 'closed' ? stored : 'auto';
  });
  const open = pref === 'auto' ? !onWorkspace : pref === 'open';
  const toggle = () => {
    const next = open ? 'closed' : 'open';
    localStorage.setItem(NAV_KEY, next);
    setPref(next);
  };
  return [open, toggle] as const;
}

export function AppShell() {
  const onWorkspace = useLocation().pathname === '/';
  const [navOpen, toggleNav] = useNavPreference(onWorkspace);
  return (
    <MarketProvider>
      <div className={`shell${navOpen ? '' : ' nav-closed'}`}>
        <TopBar navOpen={navOpen} onToggleNav={toggleNav} />
        {navOpen && <SideNav />}
        <main className={`main${onWorkspace ? ' main-flush' : ''}`} id="main">
          <Outlet />
        </main>
      </div>
    </MarketProvider>
  );
}
