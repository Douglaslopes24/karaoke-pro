import type { ComponentChildren } from 'preact';
import { useEffect } from 'preact/hooks';
import { signal } from '@preact/signals';
import { count, points } from '@/format';
import { useFresh } from '@/fresh';
import type { PerformanceResult, RankedSinger, Ranking, RankingOrder, RankingPeriod } from '@/protocol';
import { realtime } from '@/realtime';
import { navigate, path } from '@/router';
import { Segmented } from '@/ui/controls';
import { Avatar, inkGradient } from '@/ui/visuals';
import { Listing } from '../listing';
import { Endless } from '../parts/Endless';
import { PerformanceRow } from '../parts/PerformanceRow';

const scoreboard = realtime.topic('scoreboard');

const TABS = [
  { value: '/placar', label: 'Ranking' },
  { value: '/placar/apresentacoes', label: 'Apresentações' },
  { value: '/placar/competicoes', label: 'Competições' },
] as const;

/** O alto das três partes do placar. Trocar de uma para outra não enche o caminho de volta. */
export function ScoresHeader({ children }: { children?: ComponentChildren }) {
  return (
    <header class="scores-header">
      <h1>Placar</h1>
      {children}
      <Segmented label="Parte do placar" value={TABS.find((t) => t.value === path.value)?.value ?? null} options={TABS} onChange={(to) => navigate(to, true)} />
    </header>
  );
}

const PERIODS: readonly { value: RankingPeriod; label: string }[] = [
  { value: 'night', label: 'Hoje' },
  { value: 'month', label: '30 dias' },
  { value: 'all', label: 'Sempre' },
];

const ORDERS: readonly { value: RankingOrder; label: string }[] = [
  { value: 'best', label: 'Maior nota' },
  { value: 'average', label: 'Média' },
  { value: 'duels', label: 'Duelos' },
];

/** O que a pessoa escolheu ver continua lá quando ela volta. */
const view = signal<{ period: RankingPeriod; order: RankingOrder }>({ period: 'night', order: 'best' });

/** Quem está na frente, de hoje ou de sempre. */
export function RankingPage() {
  const { period, order } = view.value;
  const { data, problem } = useFresh<Ranking>(`/api/ranking?period=${period}&by=${order}`, scoreboard.value?.version);
  return (
    <>
      <ScoresHeader />
      <div class="toolbar">
        <Segmented
          label="De quando"
          value={period}
          options={PERIODS}
          onChange={(value) => {
            view.value = { period: value, order };
          }}
        />
        <Segmented
          label="Pelo quê"
          value={order}
          options={ORDERS}
          onChange={(value) => {
            view.value = { period, order: value };
          }}
        />
      </div>
      {problem && !data && <p class="hint">{problem}</p>}
      {data?.singers.length === 0 && <NobodyYet period={period} order={order} />}
      <ol class="ranking">
        {data?.singers.map((singer) => (
          <RankingRow key={singer.participant.id} singer={singer} order={order} />
        ))}
      </ol>
    </>
  );
}

function RankingRow({ singer, order }: { singer: RankedSinger; order: RankingOrder }) {
  const { participant, position, scores, best, average, duels, wins } = singer;
  const isFirst = position === 1;
  const sung = count(scores, 'nota', 'notas');
  const detail = {
    best: scores > 1 ? `${sung} · média ${points(average)}` : sung,
    average: scores > 1 ? `${sung} · a maior, ${points(best)}` : sung,
    duels: `${wins === 1 ? 'vitória' : 'vitórias'} em ${count(duels, 'duelo', 'duelos')}`,
  }[order];
  const value = order === 'best' ? best : average;
  return (
    <li class={isFirst ? 'first' : ''} style={isFirst ? { background: inkGradient(participant.color, 118) } : undefined}>
      <button type="button" onClick={() => navigate(`/cantores/${participant.id}`)}>
        <span class="place">{position}º</span>
        <Avatar person={participant} size={isFirst ? 76 : 48} />
        <span class="ranked">
          <strong class="ellipsis">{participant.name}</strong>
          <span class="ellipsis">{detail}</span>
        </span>
        <b>{order === 'duels' ? wins : points(value)}</b>
        {!isFirst && order !== 'duels' && (
          <span class="criteria-meter" aria-hidden="true">
            <span style={{ width: `${value}%` }} />
          </span>
        )}
      </button>
    </li>
  );
}

function NobodyYet({ period, order }: { period: RankingPeriod; order: RankingOrder }) {
  const what = order === 'duels' ? 'Nenhum duelo com nota' : 'Ninguém pontuou';
  return (
    <div class="empty">
      <h2>{period === 'all' ? `${what} ainda` : `${what} ${period === 'night' ? 'hoje' : 'nestes 30 dias'}`}</h2>
      <p>
        {order === 'duels'
          ? 'Ao pôr uma música na fila, escolha duas pessoas e “Duelo”: a maior nota vence.'
          : 'Entra aqui quem canta, até o fim, uma música que vale pontos.'}
      </p>
      {period !== 'all' && (
        <button
          type="button"
          class="button"
          onClick={() => {
            view.value = { period: 'all', order };
          }}
        >
          Ver o de sempre
        </button>
      )}
    </div>
  );
}

/** Fica guardada: voltar de um resultado cai no mesmo lugar da lista. */
export const performances = new Listing<PerformanceResult>('/api/performances');

/** Quem cantou o quê e com que nota, do mais recente para o mais antigo. */
export function PerformancesPage() {
  const version = scoreboard.value?.version;
  useEffect(() => {
    void performances.refresh();
  }, [version]);
  return (
    <>
      <ScoresHeader />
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
        {(performance) => <PerformanceRow key={performance.id} performance={performance} />}
      </Endless>
    </>
  );
}
