import { useEffect, useState } from 'preact/hooks';
import { ShieldCheck } from 'lucide-preact';
import { api } from '@/api';
import { ago } from '@/format';
import { lineupText } from '@/lineup';
import type { Page as Portion, PerformanceResult, ScoreProof } from '@/protocol';
import { realtime } from '@/realtime';
import { issuesText, proofText, totalsText, UNSCORED } from '@/score';
import { run } from '@/ui/controls';
import { ScoringModules } from '@/ui/scoring';
import { Module, Page } from '../layout';

export function ScoringPage() {
  return (
    <Page title="Pontuação" intro="Como a nota é dada, e o que a televisão mostra dela.">
      <ScoringModules />
      <Latest />
    </Page>
  );
}

const SHOWN = 12;

/** As últimas notas, com a prova: refazer a conta de cada uma. */
function Latest() {
  const latest = realtime.topic('score').value?.result?.id;
  const [performances, setPerformances] = useState<PerformanceResult[] | null>(null);
  useEffect(() => {
    void run(async () => setPerformances((await api.get<Portion<PerformanceResult>>(`/api/performances?limit=${SHOWN}`)).items));
  }, [latest]);
  return (
    <Module label="Últimas apresentações">
      {performances?.length === 0 && <p class="hint">Ninguém cantou ainda. Cada música cantada até o fim aparece aqui.</p>}
      <ul class="rows">
        {performances?.map((performance) => (
          <Row key={performance.id} performance={performance} />
        ))}
      </ul>
      <p class="hint">De cada apresentação ficam as medidas da voz, a melodia e as regras do dia, nunca uma gravação. Conferir refaz a conta com elas.</p>
    </Module>
  );
}

function Row({ performance }: { performance: PerformanceResult }) {
  const [proof, setProof] = useState<ScoreProof | null>(null);
  const [isBusy, setBusy] = useState(false);
  const { song, singers, mode, duet, voices, unscored } = performance;
  const totals = totalsText(voices);
  const remarks = unscored ? UNSCORED[unscored] : voices.map(issuesText).filter(Boolean).join(' ');
  const verify = async () => {
    setBusy(true);
    await run(async () => setProof(await api.post<ScoreProof>(`/api/performances/${performance.id}/verify`)));
    setBusy(false);
  };
  return (
    <li class="score-line">
      <div>
        <strong>{song.title}</strong>
        <span class="hint">
          {lineupText(singers.map((s) => s.participant), mode, duet)} · {ago(performance.sungAt)}
        </span>
        {remarks && <span class="hint">{remarks}</span>}
        {proof && (
          <span class={proof.matches ? 'proof-line' : 'proof-line warn'} role="status">
            <span class={proof.matches ? 'led on' : 'led warn'} /> {proofText(proof)}
          </span>
        )}
      </div>
      <b>{totals ?? 'Sem nota'}</b>
      {voices.length > 0 && (
        <button type="button" class="button small" disabled={isBusy} aria-label={`Conferir a nota de ${song.title}`} onClick={() => void verify()}>
          <ShieldCheck size={16} /> Conferir
        </button>
      )}
    </li>
  );
}
