import { syllables } from '@/analysis';
import type { AnalyzedLine, AnalyzedNote } from '@/protocol';
import { noteName, verdict } from '@/score';
import { bands, bandText, type Scale } from '@/spread';

/** O mesmo que as barras dizem, em números. */
export function VersesTable({ lines, chosen, onChoose }: { lines: readonly AnalyzedLine[]; chosen: number; onChoose: (index: number) => void }) {
  return (
    <div class="table">
      <table>
        <thead>
          <tr>
            <th scope="col">Verso</th>
            <th scope="col" class="number">
              Nota
            </th>
          </tr>
        </thead>
        <tbody>
          {lines.map((line, i) => (
            <tr key={line.line} class={i === chosen ? 'chosen' : ''}>
              <th scope="row">
                <button type="button" aria-pressed={i === chosen} onClick={() => onChoose(i)}>
                  {line.text || `Verso ${i + 1}`}
                </button>
              </th>
              <td class="number">{Math.round(line.score)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

/** Nota por nota de um verso. */
export function NotesTable({ notes }: { notes: readonly AnalyzedNote[] }) {
  const words = syllables(notes);
  return (
    <>
      <div class="table">
        <table>
          <thead>
            <tr>
              <th scope="col">Sílaba</th>
              <th scope="col">Nota</th>
              <th scope="col">Como foi</th>
              <th scope="col" class="number">
                Tom <small>centésimos</small>
              </th>
              <th scope="col" class="number">
                Entrada <small>ms</small>
              </th>
            </tr>
          </thead>
          <tbody>
            {notes.map((note, i) => (
              <tr key={`${note.start}/${note.midi}`}>
                <th scope="row">{words[i]}</th>
                <td>{noteName(note.midi)}</td>
                <td>
                  {verdict(note)}
                  {note.kind === 'golden' && <small>vale o dobro</small>}
                </td>
                <td class="number">{note.heard ? signed(note.cents) : '–'}</td>
                <td class="number">{signed(note.onsetMs)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <p class="hint">Com + a voz ficou acima do tom ou entrou depois da hora; com −, abaixo ou antes.</p>
    </>
  );
}

function signed(value: number | null): string {
  const rounded = value === null ? null : Math.round(value);
  return rounded === null ? '–' : rounded > 0 ? `+${rounded}` : String(rounded).replace('-', '−');
}

export function SpreadTable({ title, values, scale }: { title: string; values: readonly number[]; scale: Scale }) {
  return (
    <div class="table">
      <table>
        <caption>{title}</caption>
        <thead>
          <tr>
            <th scope="col">Distância</th>
            <th scope="col" class="number">
              Notas
            </th>
          </tr>
        </thead>
        <tbody>
          {bands(values, scale)
            .filter((band) => band.count > 0)
            .map((band) => (
              <tr key={band.middle}>
                <th scope="row">{bandText(band.middle, scale)}</th>
                <td class="number">{band.count}</td>
              </tr>
            ))}
        </tbody>
      </table>
    </div>
  );
}
