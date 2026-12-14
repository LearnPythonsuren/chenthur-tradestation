import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import type { NavItem } from '../../app/navigation';
import { PageHeader } from '../../components/ui';
import { licenceApi } from '../../services/api';

/** Honest placeholder for modules on the roadmap: no sample prices, no fake widgets. */
export function PlannedPage({ item }: { item: NavItem }) {
  const entitlements = useQuery({ queryKey: ['entitlements'], queryFn: licenceApi.features });
  const inPlan = item.feature ? entitlements.data?.features[item.feature] : undefined;
  return (
    <>
      <PageHeader title={item.label} description={item.summary} />
      <div className="card">
        <h2>Planned for Phase {item.phase}</h2>
        <p>
          This module is not built yet. It will show real data only from a market-data provider or broker that you have
          connected with your own credentials; it never displays simulated prices as live.
        </p>
        {item.phase && item.phase > 2 && (
          <p className="muted">
            It builds on your <Link to="/data-connections">data connection</Link> and the unified market-data engine,
            which streams live quotes to the workspace watchlist today.
          </p>
        )}
        {item.feature && inPlan === false && (
          <div className="alert alert-warning">
            Your current plan does not include this module (<span className="mono">{item.feature}</span>).
          </div>
        )}
      </div>
    </>
  );
}
