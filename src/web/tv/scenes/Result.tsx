import { TriangleAlert, Trophy } from 'lucide-preact';
import type { ComponentChildren } from 'preact';
import { useEffect, useRef } from 'preact/hooks';
import { bestLine, strokes, useAnalysis, verseSpan } from '@/analysis';
import { mustRepeat, occasionText, outcomeText } from '@/competition';
import { names, points } from '@/format';
import { useFresh } from '@/fresh';
import { modeText } from '@/lineup';
import type { AnalyzedVoice, BrokenRecord, Participant, PerformanceAnalysis, PerformanceResult, QueueItem, Ranking, StageState, VoiceResult } from '@/protocol';
import { realtime } from '@/realtime';
import { absentees, centsText, CRITERIA, issuesText, onsetText, previousText, rank, RECORDS, sharedText, singersOf, usualCents, usualOnset } from '@/score';
import { countdown, useServerClock } from '@/stage';
import { Avatar, inkFor, inkGradient } from '@/ui/visuals';
import { NIGHT } from './Boards';
import { Confetti } from './Confetti';
import { nextText } from './Idle';

/** A partir desta nota, chove papel picado. */
const PARTY = 85;
/** O cartaz é colado primeiro; depois a nota sobe até o valor dela. */
const REVEAL_AT = 700;
const REVEAL_TIME = 1500;

interface Props {
  item: QueueItem;
  stage: StageState;
  isLeaving: boolean;
}

/** O cartaz volta com a nota de quem cantou. */
export function Result({ item, stage, isLeaving }: Props) {
  const { song } = item;
  const score = realtime.topic('score').value;
  // Quando a próxima é chamada, este cartaz ainda está na parede por um instante.
  const kept = useRef<{ result: PerformanceResult | null; hasFailed: boolean }>({ result: null, hasFailed: false });
  if (score?.take === stage.take) {
    kept.current = score;
  }

  const { result, hasFailed } = kept.current;
  const { analysis } = useAnalysis(result?.id, '?as=tv');
  const isVersus = result?.voices.length === 2;
  const best = Math.max(0, ...(result?.voices.map((v) => v.total ?? 0) ?? []));
  const competitions = realtime.topic('scoreboard').value?.competitions ?? [];
  // Quem acabou de vencer a competição merece a festa, qualquer que seja a nota.
  const hasChampion = competitions.some((c) => c.id === result?.competition?.id && c.endedAt !== null && c.champions.length > 0);
  return (
    <section class={`result ${isVersus ? 'versus' : ''} ${isLeaving ? 'leaving' : ''}`} style={isVersus ? undefined : { background: inkGradient(inkFor(song.artist || song.title), 118) }}>
      <header>
        <span>Resultado</span>
        <i />
        <span class="ellipsis">{occasionText(item, competitions) ?? modeText(item.mode, item.duet)}</span>
      </header>
      {!result ? (
        <Message item={item} title={hasFailed ? 'Sem nota desta vez' : 'Apurando a nota'}>
          {hasFailed && 'A conta não pôde ser feita. O detalhe está no registro do computador.'}
        </Message>
      ) : isVersus ? (
        <Versus result={result} />
      ) : result.voices[0]?.total == null ? (
        <Message item={item} title="Sem nota desta vez">
          {result.voices[0] && issuesText(result.voices[0])}
        </Message>
      ) : (
        <Single result={result} total={result.voices[0].total} voice={analysis?.voices[0]} />
      )}
      <footer>
        {result && analysis && <Verses result={result} analysis={analysis} />}
        <NextUp stage={stage} />
      </footer>
      {(best >= PARTY || hasChampion) && <Confetti delay={REVEAL_AT + REVEAL_TIME} />}
    </section>
  );
}

/** Uma nota só: de quem cantou sozinho ou de um grupo no mesmo microfone. */
function Single({ result, total, voice }: { result: PerformanceResult; total: number; voice: AnalyzedVoice | undefined }) {
  const people = singersOf(result, 0);
  const own = result.voices[0]!;
  const absent = names(absentees(result).map((p) => p.name));
  const outcome = useOutcome(result, people);
  return (
    <div class="result-single">
      <div class="result-who">
        <Who people={people} />
        <p class="result-song ellipsis">
          {result.song.title}
          <span>{result.song.artist}</span>
        </p>
        <Total value={total} />
        <Stamp total={total} note={absent ? `${absent} não cantou até o fim` : [sharedText(result.mode, people.length), outcome].filter(Boolean).join(' · ')} />
        <Feat record={result.records[0]} singers={people} />
        <Reservation voice={own} />
      </div>
      <aside class="bulletin">
        <Criteria voice={own} analyzed={voice} />
        {voice && <BestVerse voice={voice} />}
      </aside>
    </div>
  );
}

/** Duas notas, uma de cada lado, como num cartaz de luta. */
function Versus({ result }: { result: PerformanceResult }) {
  const isDuel = result.mode === 'duel';
  const isTied = isDuel && result.winner === null && result.voices.every((v) => v.total !== null);
  const competition = realtime.topic('scoreboard').value?.competitions.find((c) => c.id === result.competition?.id);
  return (
    <div class="result-versus">
      {result.voices.map((voice, i) => (
        <Corner key={i} result={result} voice={voice} index={i} />
      ))}
      {(result.combined !== null || isTied) && (
        <p class="result-joint">
          {result.combined !== null ? (
            <>
              <b>{Math.round(result.combined)}</b>juntos
            </>
          ) : (
            <strong>Empate</strong>
          )}
        </p>
      )}
      {competition && mustRepeat(competition, result.id) && (
        <p class="result-repeat">
          O duelo
          <br />
          se repete
        </p>
      )}
    </div>
  );
}

function Corner({ result, voice, index }: { result: PerformanceResult; voice: VoiceResult; index: number }) {
  const people = singersOf(result, index);
  const outcome = useOutcome(result, people);
  const isBeaten = result.mode === 'duel' && result.winner !== null && result.winner !== index;
  return (
    <div class={`corner ink-${index === 0 ? 'first' : 'second'} ${isBeaten ? 'beaten' : ''}`}>
      <Who people={people} />
      {voice.total === null ? (
        <p class="corner-silent">
          <strong>Sem nota</strong>
          {issuesText(voice)}
        </p>
      ) : (
        <>
          <Total value={voice.total} />
          <Stamp total={voice.total} note={outcome} />
          <Feat record={result.records.find((r) => r.voice === index)} singers={people} />
          {result.winner === index && <b class="winner">Venceu</b>}
          <Criteria voice={voice} />
          <Reservation voice={voice} />
        </>
      )}
    </div>
  );
}

/** O cartaz sem número: enquanto a nota não sai, ou quando não vai sair. */
function Message({ item, title, children }: { item: QueueItem; title: string; children?: ComponentChildren }) {
  return (
    <div class="result-message">
      <Who people={item.singers.map((s) => s.participant)} />
      <h1>{title}</h1>
      {children && <p>{children}</p>}
    </div>
  );
}

function Who({ people }: { people: readonly Participant[] }) {
  return (
    <div class="result-people">
      {people.slice(0, 4).map((person) => (
        <Avatar key={person.id} person={person} />
      ))}
      <strong class="ellipsis">{people.length > 4 ? `${people.length} pessoas` : names(people.map((p) => p.name)) || 'Quem quis cantar'}</strong>
    </div>
  );
}

/** A nota sobe de zero até o valor dela, uma vez. */
function Total({ value }: { value: number }) {
  const whole = useRef<HTMLElement>(null);
  const rest = useRef<HTMLElement>(null);
  useEffect(() => {
    const [first, second] = [whole.current!, rest.current!];
    const started = performance.now() + (matchMedia('(prefers-reduced-motion: reduce)').matches ? -REVEAL_TIME : REVEAL_AT);
    let request = 0;
    const step = (now: number) => {
      const progress = Math.min(1, Math.max(0, (now - started) / REVEAL_TIME));
      const [units, tenth] = points(value * (1 - (1 - progress) ** 3)).split(',');
      first.textContent = units!;
      second.textContent = `,${tenth}`;
      request = progress < 1 ? requestAnimationFrame(step) : 0;
    };
    step(performance.now());
    return () => cancelAnimationFrame(request);
  }, [value]);
  return (
    <p class="total" role="img" aria-label={`${points(value)} pontos`}>
      <b ref={whole} />
      <i ref={rest} />
    </p>
  );
}

function Stamp({ total, note = null }: { total: number; note?: string | null }) {
  return (
    <p class="rank">
      <strong>{rank(total)}</strong>
      {note && <span>{note}</span>}
    </p>
  );
}

/** O carimbo da marca que caiu. */
function Feat({ record, singers }: { record: BrokenRecord | undefined; singers: readonly Participant[] }) {
  return record ? (
    <p class="feat">
      <strong>
        <Trophy /> {RECORDS[record.kind]}
      </strong>
      <span>{previousText(record, singers)}</span>
    </p>
  ) : null;
}

/** O que a nota mudou para quem cantou: o caminho na competição ou, sem ela, o lugar na noite. */
function useOutcome(result: PerformanceResult, singers: readonly Participant[]): string | null {
  const scoreboard = realtime.topic('scoreboard').value;
  const { data: night } = useFresh<Ranking>(NIGHT, scoreboard?.version);
  const singer = singers.length === 1 ? singers[0] : undefined;
  if (!singer) {
    return null;
  }

  if (result.competition) {
    const competition = scoreboard?.competitions.find((c) => c.id === result.competition!.id);
    return competition ? outcomeText(competition, result.id, singer.id) : null;
  }

  const place = night?.singers.find((s) => s.participant.id === singer.id);
  return place && night!.singers.length > 1 ? `${place.position}º lugar na noite` : null;
}

/** Há nota, mas algo atrapalhou: quem vê precisa saber. */
function Reservation({ voice }: { voice: VoiceResult }) {
  return voice.total !== null && voice.issues.length > 0 ? (
    <p class="reservation">
      <TriangleAlert /> <span>Nota com ressalva. {issuesText(voice)}</span>
    </p>
  ) : null;
}

function Criteria({ voice, analyzed }: { voice: VoiceResult; analyzed?: AnalyzedVoice | undefined }) {
  const cents = analyzed && usualCents(analyzed.notes);
  const onset = analyzed && usualOnset(analyzed.notes);
  const remarks: Partial<Record<string, string | null | undefined>> = {
    pitch: cents != null ? centsText(cents) : null,
    rhythm: onset != null ? onsetText(onset) : null,
  };
  return (
    <dl class="criteria">
      {CRITERIA.map(([key, label], i) => {
        const value = voice.criteria[key];
        return (
          <div key={key} style={{ '--order': i }}>
            <dt>
              {label}
              {remarks[key] && <small>{remarks[key]}</small>}
            </dt>
            <dd class="meter">
              <span style={{ transform: `scaleX(${(value ?? 0) / 100})` }} />
            </dd>
            <dd class="criteria-value">{value === null ? '–' : Math.round(value)}</dd>
          </div>
        );
      })}
    </dl>
  );
}

const VERSE = { width: 640, height: 168, note: 13, room: 2.5 };

/** A linha mais bem cantada, com a voz desenhada sobre a melodia. */
function BestVerse({ voice }: { voice: AnalyzedVoice }) {
  const line = bestLine(voice);
  if (!line) {
    return null;
  }

  const notes = voice.notes.filter((n) => n.line === line.line);
  const [from, to] = verseSpan(voice, line);
  const heights = notes.map((n) => n.midi);
  const [low, high] = [Math.min(...heights) - VERSE.room, Math.max(...heights) + VERSE.room];
  const x = (ms: number) => ((ms - from) / (to - from)) * VERSE.width;
  const y = (midi: number) => VERSE.height - ((Math.min(high, Math.max(low, midi)) - low) / (high - low)) * VERSE.height;
  return (
    <figure class="verse">
      <figcaption>
        <strong>O melhor verso</strong>
        <span class="ellipsis">{line.text}</span>
      </figcaption>
      <svg viewBox={`0 0 ${VERSE.width} ${VERSE.height}`} role="img" aria-label={`A voz sobre a melodia em “${line.text}”`}>
        {notes.map((n) => (
          <rect key={`${n.start}/${n.midi}`} x={x(n.start)} y={y(n.midi) - VERSE.note / 2} width={Math.max(5, x(n.end) - x(n.start) - 2)} height={VERSE.note} rx={4} />
        ))}
        {strokes(voice, from, to).map((stroke) => (
          <polyline key={stroke[0]!.ms} points={stroke.map((p) => `${x(p.ms).toFixed(1)},${y(p.note).toFixed(1)}`).join(' ')} />
        ))}
      </svg>
      <p class="verse-key">
        <i class="key-note" /> melodia <i class="key-voice" /> voz
      </p>
    </figure>
  );
}

/** Uma barra para cada linha da letra, na ordem da música; no dueto, uma de cada voz. */
function Verses({ result, analysis }: { result: PerformanceResult; analysis: PerformanceAnalysis }) {
  // Onde a captura falhou não há nota, nem pedaço de nota.
  const scored = analysis.voices.map((voice, i) => ({ voice, i })).filter(({ i }) => result.voices[i]!.total !== null);
  const verses = new Map<number, { start: number; bars: { voice: number; score: number }[] }>();
  for (const { voice, i } of scored) {
    for (const { line, start, score } of voice.lines) {
      const verse = verses.get(line) ?? { start, bars: [] };
      verse.bars.push({ voice: i, score });
      verses.set(line, verse);
    }
  }

  if (verses.size === 0) {
    return null;
  }

  const isVersus = analysis.voices.length === 2;
  const best = isVersus ? undefined : bestLine(analysis.voices[0]!)?.line;
  const inOrder = [...verses].sort(([, a], [, b]) => a.start - b.start);
  return (
    <div class="verses">
      <p>
        <strong>Verso a verso</strong>
        {isVersus &&
          scored.map(({ i }) => (
            <span key={i} class={`verses-key ink-${i === 0 ? 'first' : 'second'}`}>
              <i /> {names(singersOf(result, i).map((p) => p.name))}
            </span>
          ))}
      </p>
      <div class="verses-bars" style={{ '--bars': verses.size }} role="img" aria-label={`Da primeira à última linha: ${inOrder.map(([, { bars }]) => bars.map((b) => Math.round(b.score)).join(' e ')).join(', ')}`}>
        {inOrder.map(([line, { bars }]) => (
          <span key={line}>
            {bars.map((bar) => (
              <i key={bar.voice} class={isVersus ? `ink-${bar.voice === 0 ? 'first' : 'second'}` : line === best ? 'best' : ''} style={{ '--score': Math.max(2, bar.score) / 100 }} />
            ))}
          </span>
        ))}
      </div>
    </div>
  );
}

function NextUp({ stage }: { stage: StageState }) {
  const next = realtime.topic('queue').value?.items.find((i) => i.song.available);
  const seconds = countdown(stage, useServerClock(stage.continuesAt !== null, 200));
  return next ? (
    <p class="next-up">
      <span>
        <small>A seguir</small>
        {nextText(next)}
      </span>
      {seconds > 0 && <b class="numbers">{seconds}</b>}
    </p>
  ) : null;
}
