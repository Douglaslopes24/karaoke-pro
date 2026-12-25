import { useEffect } from 'preact/hooks';
import { ago, points } from '@/format';
import { lineupText } from '@/lineup';
import type { PerformanceResult } from '@/protocol';
import { realtime } from '@/realtime';
import { navigate } from '@/router';
import { Poster } from '@/ui/visuals';
import { Listing } from '../listing';
import { Endless } from '../parts/Endless';

/** Fica guardada: voltar de um resultado cai no mesmo lugar da lista. */
const performances = new Listing<PerformanceResult>('/api/performances');

/** Quem cantou o quê e com que nota, do mais recente para o mais antigo. */
export function ScoresPage() {
  const latest = realtime.topic('score').value?.result?.id;
  useEffect(() => {
    void performances.refresh();
  }, [latest]);
  return (
    <>
      <header class="page-title">
        <h1>Placar</h1>
      </header>
      <Endless
        list={performances}
        class="song-rows"
        empty={
          <div class="empty">
            <h2>Ninguém cantou ainda</h2>
            <p>Cada música cantada até o fim aparece aqui, com a nota e a comparação com a melodia.</p>
          </div>
        }
      >
        {(performance) => <ScoreRow key={performance.id} performance={performance} />}
      </Endless>
    </>
  );
}

function ScoreRow({ performance }: { performance: PerformanceResult }) {
  const { song, singers, voices, winner } = performance;
  return (
    <li class="song-row">
      <button type="button" class="song-main" onClick={() => navigate(`/placar/${performance.id}`)}>
        <span class="song-cover">
          <Poster title={song.title} artist={song.artist} cover={song.cover} />
        </span>
        <span class="song-text">
          <strong class="ellipsis">{song.title}</strong>
          <span class="ellipsis">{lineupText(singers.map((s) => s.participant), performance.mode, performance.duet)}</span>
          <small class="hint">{ago(performance.sungAt)}</small>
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
