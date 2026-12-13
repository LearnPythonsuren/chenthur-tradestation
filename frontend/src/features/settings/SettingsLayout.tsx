import { NavLink, Outlet } from 'react-router-dom';
import { PageHeader } from '../../components/ui';

const TABS = [
  { to: 'account', label: 'Account' },
  { to: 'security', label: 'Security' },
  { to: 'licence', label: 'Licence & devices' },
  { to: 'organization', label: 'Organization' },
  { to: 'audit', label: 'Audit log' },
];

export function SettingsLayout() {
  return (
    <>
      <PageHeader title="Settings" />
      <nav className="tabs" aria-label="Settings">
        {TABS.map((t) => (
          <NavLink key={t.to} to={t.to}>
            {t.label}
          </NavLink>
        ))}
      </nav>
      <Outlet />
    </>
  );
}
