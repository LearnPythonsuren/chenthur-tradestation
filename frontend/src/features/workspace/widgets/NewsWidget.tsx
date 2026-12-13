import { useState } from 'react';
import { fmtTime } from '../format';
import { useMarket } from '../market/MarketProvider';
import { Panel, Unavailable, type FrameProps } from '../Panel';
import { useWorkspace } from '../WorkspaceContext';

/** Placeholder lines that show the layout in demo mode. They are not news and say so. */
const SAMPLES = [
  { minutesAgo: 4, text: 'Sample headline: DEMOTECH volume picks up in the simulated session' },
  { minutesAgo: 19, text: 'Sample headline: Demo 50 Index moves within its simulated range' },
  { minutesAgo: 42, text: 'Sample headline: DEMOPOWER added to a sample watchlist' },
  { minutesAgo: 75, text: 'Sample headline: simulated session opened' },
];

export function NewsWidget({ frame }: { frame: FrameProps }) {
  const market = useMarket();
  const ws = useWorkspace();
  const [now] = useState(() => Date.now());
  return (
    <Panel title="News" demo={market.mode === 'demo'} {...frame}>
      {market.mode === 'demo' ? (
        <div className="news">
          <p className="news-note">Sample text to preview the layout. Not news.</p>
          <ul>
            {SAMPLES.map((s) => (
              <li key={s.text}>
                <span className="muted">{fmtTime(now - s.minutesAgo * 60_000, ws.timeZone, false)} · Sample</span>
                <span>{s.text}</span>
              </li>
            ))}
          </ul>
        </div>
      ) : (
        <Unavailable title="No news source">
          <p>No news feed is bundled. News will come from a licensed provider you connect.</p>
        </Unavailable>
      )}
    </Panel>
  );
}
