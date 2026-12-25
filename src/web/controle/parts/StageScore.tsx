import { MicOff } from 'lucide-preact';
import { names, points } from '@/format';
import type { BrokenRecord, LiveScore, QueueItem, ScoreState, StageState } from '@/protocol';
import { realtime } from '@/realtime';
import { navigate } from '@/router';
import { CRITERIA, groupSingers, issuesText, rank, RECORDS, totalsText, UNSCORED } from '@/score';

const scoreTopic = realtime.topic('score');

/** A nota da apresentação que está no palco; nula quando ainda é a de outra, ou não há nenhuma. */
export function stageScore(stage: StageState): ScoreState | null {
  const score = scoreTopic.value;
  return score && score.take === stage.take ? score : null;
}

/** O que cabe numa linha: o número de agora, ou o resultado. */
export function stageTotals(stage: StageState): string | null {
  const score = stageScore(stage);
  return score?.result ? totalsText(score.result.voices) : score?.showScore ? totalsText(score.voices) : null;
}

/** A nota na folha do palco: por que não há, como vai indo, ou o resultado. */
export function StageScore({ stage, item, onLeave }: { stage: StageState; item: QueueItem; onLeave: () => void }) {
  const score = stageScore(stage);
  if (!score) {
    return null;
  }

  if (score.unscored) {
    return (
      <p class="scoring">
        <MicOff size={17} /> <span>Sem nota. {UNSCORED[score.unscored]}</span>
      </p>
    );
  }

  if (score.hasFailed) {
    return <p class="scoring">A conta da nota parou. O detalhe está no registro do computador.</p>;
  }

  const { result } = score;
  if (!result && !score.showScore) {
    return null;
  }

  const people = item.singers.map((s) => s.participant);
  return (
    <section class="stage-score" aria-label={result ? 'Resultado' : 'Nota até agora'}>
      {groupSingers(people.length, score.voices).map(
        (group) =>
          group.voice !== null && (
            <LiveCard
              key={group.voice}
              name={names(group.singers.map((i) => people[i]!.name))}
              index={group.voice}
              voice={score.voices[group.voice]!}
              final={result?.voices[group.voice]?.total}
              feat={result?.records.find((r) => r.voice === group.voice)}
            />
          ),
      )}
      {people.length === 0 && score.voices[0] && <LiveCard name="Até agora" index={0} voice={score.voices[0]} final={result?.voices[0]?.total} />}
      {!result && score.record && (
        <p class="hint">
          Recorde da casa: {points(score.record.total)}, de {score.record.participant.name}
        </p>
      )}
      {result && (
        <button
          type="button"
          class="button primary"
          onClick={() => {
            onLeave();
            navigate(`/placar/${result.id}`);
          }}
        >
          Ver o resultado
        </button>
      )}
    </section>
  );
}

/** @param final a nota definitiva, depois que a música acaba; indefinida enquanto ela toca. */
function LiveCard({ name, index, voice, final, feat }: { name: string; index: number; voice: LiveScore; final: number | null | undefined; feat?: BrokenRecord | undefined }) {
  const total = final !== undefined ? final : voice.total;
  return (
    <div class={`live-card voice-${index + 1}`}>
      <p>
        <strong class="ellipsis">{name}</strong>
        <span class="hint">{total === null ? (final === null ? issuesText(voice) : 'A nota aparece depois das primeiras notas cantadas.') : final !== undefined ? [rank(total), feat && RECORDS[feat.kind]].filter(Boolean).join(' · ') : ' '}</span>
      </p>
      <b>{total === null ? '–' : points(total)}</b>
      {voice.criteria && total !== null && (
        <dl>
          {CRITERIA.map(([key, label]) => (
            <div key={key}>
              <dt>{label}</dt>
              <dd>{voice.criteria![key] === null ? '–' : Math.round(voice.criteria![key]!)}</dd>
              <dd class="criteria-meter" aria-hidden="true">
                <span style={{ width: `${voice.criteria![key] ?? 0}%` }} />
              </dd>
            </div>
          ))}
        </dl>
      )}
    </div>
  );
}
