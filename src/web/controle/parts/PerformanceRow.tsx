import { Trophy } from 'lucide-preact';
import { ago, points } from '@/format';
import { lineupText } from '@/lineup';
import type { PerformanceResult } from '@/protocol';
import { navigate } from '@/router';
import { Poster } from '@/ui/visuals';

/** Uma apresentação do histórico: a música, quem cantou, quando e as notas. */
export function PerformanceRow({ performance }: { performance: PerformanceResult }) {
  const { song, singers, voices, winner, competition } = performance;
  const isHouseRecord = performance.records.some((r) => r.kind === 'song');
  return (
    <li class="song-row">
      <button type="button" class="song-main" onClick={() => navigate(`/placar/${performance.id}`)}>
        <span class="song-cover">
          <Poster title={song.title} artist={song.artist} cover={song.cover} />
        </span>
        <span class="song-text">
          <strong class="ellipsis">{song.title}</strong>
          <span class="ellipsis">{lineupText(singers.map((s) => s.participant), performance.mode, performance.duet)}</span>
          <small class="hint ellipsis">
            {isHouseRecord && (
              <span class="feat">
                <Trophy size={13} aria-hidden="true" /> recorde da casa
              </span>
            )}
            {[ago(performance.sungAt), competition?.name].filter(Boolean).join(' · ')}
          </small>
        </span>
        <span class="row-totals">
          {voices.some((v) => v.total !== null) ? (
            voices.map((v, i) => (
              <b key={i} class={voices.length === 2 ? `voice-${i + 1} ${winner !== null && winner !== i ? 'beaten' : ''}` : ''}>
                {v.total === null ? '–' : points(v.total)}
              </b>
            ))
          ) : (
            <span class="hint">sem nota</span>
          )}
        </span>
      </button>
    </li>
  );
}
