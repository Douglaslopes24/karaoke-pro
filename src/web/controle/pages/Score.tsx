import { useState } from 'preact/hooks';
import { ChevronLeft, ChevronRight, Mic, ShieldCheck, Trash2, TriangleAlert, Trophy, UserPen } from 'lucide-preact';
import { bestLine, useAnalysis } from '@/analysis';
import { api } from '@/api';
import { mustRepeat, outcomeText } from '@/competition';
import { ago, names, points } from '@/format';
import { useFresh } from '@/fresh';
import { modeText } from '@/lineup';
import type { AnalyzedVoice, BrokenRecord, Competition, Participant, PerformanceAnalysis, PerformanceResult, ScoreProof, VoiceResult } from '@/protocol';
import { realtime } from '@/realtime';
import { navigate } from '@/router';
import { absentees, centsText, issuesText, onsetText, previousText, proofText, rank, RECORDS, sharedText, singersOf, UNSCORED, usualCents, usualOnset } from '@/score';
import { isOperator } from '@/session';
import { TIME, TUNE } from '@/spread';
import { confirm, run, Segmented, Sheet, toast } from '@/ui/controls';
import { Avatar, inkFor, inkGradient } from '@/ui/visuals';
import { MelodyChart } from '../charts/MelodyChart';
import { SpreadChart } from '../charts/SpreadChart';
import { NotesTable, SpreadTable, VersesTable } from '../charts/tables';
import { VerseBars } from '../charts/VerseBars';
import { BackHeader } from '../parts/BackHeader';
import { CriteriaMeters } from '../parts/Criteria';
import { openSong } from '../state';
import { performances } from './Scores';

/** O resultado de uma apresentação: a nota e de onde ela saiu. */
export function ScorePage({ id }: { id: number }) {
  const latest = realtime.topic('score').value?.result;
  const { data, problem } = useFresh<PerformanceResult>(`/api/performances/${id}`, realtime.topic('scoreboard').value?.version);
  const result = data ?? (latest?.id === id ? latest : null);
  return (
    <>
      <BackHeader title="Resultado" detail={result ? ago(result.sungAt) : ' '}>
        {result?.song.available && (
          <button type="button" class="button small" onClick={() => openSong(result.song)}>
            <Mic size={17} /> Cantar esta
          </button>
        )}
      </BackHeader>
      {result ? (
        <Report result={result} />
      ) : (
        problem && (
          <div class="empty">
            <h2>Não deu para abrir</h2>
            <p>{problem}</p>
          </div>
        )
      )}
    </>
  );
}

function Report({ result }: { result: PerformanceResult }) {
  const [chosen, choose] = useState(0);
  const voice = result.voices[chosen];
  const hasAnalysis = voice !== undefined && voice.total !== null;
  const { analysis, problem } = useAnalysis(hasAnalysis ? result.id : undefined);
  const analyzed = analysis?.voices[chosen];
  const isVersus = result.voices.length === 2;
  return (
    <div class={isVersus ? 'report versus' : 'report'}>
      <Placard result={result} />
      {voice && (
        <section class="report-card" aria-label="As partes da nota">
          {isVersus && (
            <Segmented
              label="De quem"
              value={String(chosen)}
              options={result.voices.map((_, i) => ({ value: String(i), label: names(singersOf(result, i).map((p) => p.name)) }))}
              onChange={(value) => choose(Number(value))}
            />
          )}
          {voice.issues.length > 0 && (
            <p class={voice.total === null ? 'notice bad' : 'notice'}>
              <TriangleAlert size={18} />
              <span>{voice.total === null ? issuesText(voice) : `Nota com ressalva, fora dos recordes. ${issuesText(voice)}`}</span>
            </p>
          )}
          {voice.total !== null && <CriteriaList voice={voice} analyzed={analyzed} index={chosen} />}
        </section>
      )}
      {analysis && analyzed && <Comparison key={chosen} analysis={analysis} voice={analyzed} index={chosen} />}
      {problem && <p class="hint">{problem}</p>}
      {hasAnalysis && !problem && <Proof id={result.id} />}
      {isOperator.value && <Corrections result={result} />}
    </div>
  );
}

/** O cartaz com a nota: um só, ou meio para cada microfone. */
function Placard({ result }: { result: PerformanceResult }) {
  const { song, voices } = result;
  const people = result.singers.map((s) => s.participant);
  const isVersus = voices.length === 2;
  const only = voices[0];
  const sung = only ? singersOf(result, 0) : people;
  const absent = absentees(result);
  return (
    <section class="placard" style={isVersus ? undefined : { background: inkGradient(inkFor(song.artist || song.title), 118) }}>
      <header>
        <h2>{song.title}</h2>
        <p>{[song.artist, modeText(result.mode, result.duet)].filter(Boolean).join(' · ')}</p>
        {result.competition && <CompetitionLink id={result.competition.id} name={result.competition.name} result={result} />}
      </header>
      {isVersus ? (
        <div class="placard-sides">
          {voices.map((voice, i) => (
            <div key={i} class={`side voice-${i + 1}`}>
              <Total voice={voice} />
              {result.winner === i && <b class="won">Venceu</b>}
              <Feat record={result.records.find((r) => r.voice === i)} singers={singersOf(result, i)} />
              <People people={singersOf(result, i)} />
            </div>
          ))}
        </div>
      ) : (
        <div class="side">
          <Total voice={only} reason={result.unscored ? UNSCORED[result.unscored] : undefined} note={sharedText(result.mode, sung.length)} />
          <Feat record={result.records[0]} singers={singersOf(result, 0)} />
          <People people={sung} />
          {absent.length > 0 && <p class="absent">{names(absent.map((p) => p.name))} não cantou até o fim</p>}
        </div>
      )}
      {result.combined !== null && (
        <p class="placard-joint">
          <b>{points(result.combined)}</b> juntos
        </p>
      )}
      {result.mode === 'duel' && isVersus && result.winner === null && voices.every((v) => v.total !== null) && <p class="placard-joint">Empate</p>}
    </section>
  );
}

function Total({ voice, reason, note }: { voice: VoiceResult | undefined; reason?: string | undefined; note?: string | null }) {
  if (voice?.total == null) {
    return (
      <p class="no-total">
        <strong>Sem nota</strong>
        {reason}
      </p>
    );
  }

  const [units, tenth] = points(voice.total).split(',');
  return (
    <>
      <p class="total">
        {units}
        <small>,{tenth}</small>
      </p>
      <p class="rank">
        <strong>{rank(voice.total)}</strong>
        {note && <span>{note}</span>}
      </p>
    </>
  );
}

/** O carimbo de uma marca que caiu. */
function Feat({ record, singers }: { record: BrokenRecord | undefined; singers: readonly Participant[] }) {
  return record ? (
    <p class="feat-stamp">
      <strong>
        <Trophy size={20} aria-hidden="true" /> {RECORDS[record.kind]}
      </strong>
      {previousText(record, singers)}
    </p>
  ) : null;
}

/** Para o que valeu, e o que mudou para quem cantou. */
function CompetitionLink({ id, name, result }: { id: number; name: string; result: PerformanceResult }) {
  const competition = realtime.topic('scoreboard').value?.competitions.find((c) => c.id === id);
  const outcomes = !competition ? [] : mustRepeat(competition, result.id) ? ['Sem decisão: o duelo se repete'] : result.singers.flatMap(({ participant }) => outcomeOf(competition, result, participant));
  return (
    <button type="button" class="competition-link" onClick={() => navigate(`/placar/competicoes/${id}`)}>
      <Trophy size={16} aria-hidden="true" />
      <span>
        <strong>{name}</strong>
        {outcomes.length > 0 && <small>{outcomes.join(' · ')}</small>}
      </span>
      <ChevronRight size={18} aria-hidden="true" />
    </button>
  );
}

/** Sozinho, "2º lugar…"; com alguém, "Bia: 2º lugar…" ou "Bia vai à final". */
function outcomeOf(competition: Competition, result: PerformanceResult, person: Participant): string[] {
  const text = outcomeText(competition, result.id, person.id);
  return !text ? [] : [result.singers.length === 1 ? text : `${person.name}${competition.kind === 'league' ? ':' : ''} ${text[0]!.toLocaleLowerCase('pt-BR')}${text.slice(1)}`];
}

function People({ people }: { people: readonly Participant[] }) {
  return people.length > 0 ? (
    <p class="placard-people">
      {people.slice(0, 5).map((person) => (
        <Avatar key={person.id} person={person} size={32} />
      ))}
      <strong>{names(people.map((p) => p.name))}</strong>
    </p>
  ) : null;
}

function CriteriaList({ voice, analyzed, index }: { voice: VoiceResult; analyzed: AnalyzedVoice | undefined; index: number }) {
  const cents = analyzed ? usualCents(analyzed.notes) : null;
  const onset = analyzed ? usualOnset(analyzed.notes) : null;
  return (
    <>
      <CriteriaMeters criteria={voice.criteria} index={index} remarks={{ pitch: cents !== null ? centsText(cents) : null, rhythm: onset !== null ? onsetText(onset) : null }} />
      {voice.criteria.rhythm === null && <p class="hint">Houve poucas entradas para medir o ritmo; ele ficou fora da conta.</p>}
    </>
  );
}

const VIEWS = [
  { value: 'charts', label: 'Gráficos' },
  { value: 'tables', label: 'Tabelas' },
] as const;

/** A comparação com a melodia: verso a verso, e a distância do tom e da hora na música inteira. */
function Comparison({ analysis, voice, index }: { analysis: PerformanceAnalysis; voice: AnalyzedVoice; index: number }) {
  const lines = voice.lines;
  const [view, setView] = useState<'charts' | 'tables'>('charts');
  const [chosen, choose] = useState(() => Math.max(0, lines.indexOf(bestLine(voice) ?? lines[0]!)));
  const line = lines[chosen];
  if (!line) {
    return null;
  }

  const sung = voice.notes.filter((n) => n.heard);
  const cents = sung.flatMap((n) => (n.cents !== null ? [n.cents] : []));
  const onsets = sung.flatMap((n) => (n.onsetMs !== null ? [n.onsetMs] : []));
  const [usual, onset] = [usualCents(voice.notes), usualOnset(voice.notes)];
  const isTable = view === 'tables';
  const spreads = [
    { title: 'Altura da voz', values: cents, summary: usual !== null ? centsText(usual) : null, scale: TUNE, tolerance: analysis.pitchTolerance },
    { title: 'Entradas', values: onsets, summary: onset !== null ? onsetText(onset) : null, scale: TIME, tolerance: analysis.rhythmTolerance },
  ].filter((s) => s.values.length >= LEAST);
  return (
    <section class={`comparison voice-${index + 1}`}>
      <header class="comparison-header">
        <h2>Verso a verso</h2>
        <Segmented label="Mostrar em" value={view} options={VIEWS} onChange={setView} />
      </header>
      {isTable ? <VersesTable lines={lines} chosen={chosen} onChoose={choose} /> : <VerseBars lines={lines} chosen={chosen} onChoose={choose} />}
      <figure class="verse">
        <figcaption>
          <button type="button" class="icon-button" aria-label="Verso anterior" disabled={chosen === 0} onClick={() => choose(chosen - 1)}>
            <ChevronLeft size={26} />
          </button>
          <p aria-live="polite">
            <strong>{line.text || `Verso ${chosen + 1}`}</strong>
            <span class="hint">
              verso {chosen + 1} de {lines.length}
            </span>
          </p>
          <b>{Math.round(line.score)}</b>
          <button type="button" class="icon-button" aria-label="Próximo verso" disabled={chosen === lines.length - 1} onClick={() => choose(chosen + 1)}>
            <ChevronRight size={26} />
          </button>
        </figcaption>
        {isTable ? <NotesTable key={line.line} notes={voice.notes.filter((n) => n.line === line.line)} /> : <MelodyChart key={line.line} voice={voice} line={line} />}
        {!isTable && (
          <p class="key">
            <span class="key-note">
              <i /> melodia escrita
            </span>
            <span class="key-voice">
              <i /> voz
            </span>
          </p>
        )}
      </figure>
      {spreads.length > 0 && (
        <>
          <h2>Na música inteira</h2>
          <div class="spreads">{spreads.map((s) => (isTable ? <SpreadTable key={s.title} {...s} /> : <SpreadChart key={s.title} {...s} />))}</div>
          <p class="hint">100 centésimos são um semitom: a distância de uma tecla à vizinha, no piano.</p>
        </>
      )}
    </section>
  );
}

/** Com menos medidas que isto, um gráfico só confundiria. */
const LEAST = 6;

/** A nota pode ser refeita a qualquer hora, e tem de dar igual. */
function Proof({ id }: { id: number }) {
  const [isBusy, setBusy] = useState(false);
  const verify = async () => {
    setBusy(true);
    await run(async () => {
      const proof = await api.post<ScoreProof>(`/api/performances/${id}/verify`);
      toast(proofText(proof), !proof.matches && proof.engine.stored === proof.engine.current);
    });
    setBusy(false);
  };
  return (
    <footer class="proof">
      <p class="hint">A nota compara a voz com a melodia escrita, sem sorteio. O karaokê guarda as medidas, nunca a gravação da voz.</p>
      {isOperator.value && (
        <button type="button" class="button small" disabled={isBusy} onClick={() => void verify()}>
          <ShieldCheck size={18} /> Conferir a nota
        </button>
      )}
    </footer>
  );
}

/** Quem opera a festa corrige o nome de quem cantou, ou apaga o que foi só um teste. */
function Corrections({ result }: { result: PerformanceResult }) {
  const [isNaming, setNaming] = useState(false);
  const remove = async () => {
    const effects = ['A nota sai do histórico, dos rankings e dos recordes', result.competition && `deixa de valer para ${result.competition.name}`].filter(Boolean).join(', e ');
    if (await confirm('Apagar esta apresentação?', `${effects}. Não dá para desfazer.`, 'Apagar')) {
      if (await run(() => api.delete(`/api/performances/${result.id}`))) {
        performances.clear();
        navigate('/placar/apresentacoes', true);
      }
    }
  };
  return (
    <footer class="toolbar corrections">
      <button type="button" class="button small" onClick={() => setNaming(true)}>
        <UserPen size={17} /> Trocar quem cantou
      </button>
      <button type="button" class="button small quiet" onClick={() => void remove()}>
        <Trash2 size={16} /> Apagar
      </button>
      {isNaming && <SungBy result={result} onClose={() => setNaming(false)} />}
    </footer>
  );
}

/** O lugar de cada um não muda, porque a voz é a mesma: só o nome. */
function SungBy({ result, onClose }: { result: PerformanceResult; onClose: () => void }) {
  const people = realtime.topic('participants').value ?? [];
  const before = result.singers.map((s) => s.participant);
  const [chosen, choose] = useState<(number | null)[]>(before.length > 0 ? before.map((p) => p.id) : [null]);
  const isReady = chosen.every((id) => id !== null) && new Set(chosen).size === chosen.length;
  const save = async () => {
    if (await run(() => api.put(`/api/performances/${result.id}/singers`, { participants: chosen }), 'Nome corrigido')) {
      performances.clear();
      onClose();
    }
  };
  return (
    <Sheet
      title="Quem cantou?"
      onClose={onClose}
      footer={
        <button type="button" class="button primary" disabled={!isReady} onClick={() => void save()}>
          Salvar
        </button>
      }
    >
      <div class="sung-by">
        {chosen.map((id, i) => (
          <label key={before[i]?.id ?? i} class="field">
            <span>{before[i] ? `No lugar de ${before[i].name}` : 'Quem cantou'}</span>
            <select class="select" value={id ?? ''} onChange={(event) => choose(chosen.map((old, n) => (n === i ? Number(event.currentTarget.value) : old)))}>
              {id === null && <option value="" disabled />}
              {before[i] && !people.some((p) => p.id === before[i]!.id) && <option value={before[i].id}>{before[i].name}</option>}
              {people.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.name}
                </option>
              ))}
            </select>
          </label>
        ))}
        <p class="hint">A nota passa para o nome certo. Rankings, recordes e competições se refazem sozinhos.</p>
      </div>
    </Sheet>
  );
}
