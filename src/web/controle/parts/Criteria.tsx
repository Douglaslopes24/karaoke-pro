import type { Criteria } from '@/protocol';
import { CRITERIA, MEANINGS } from '@/score';

/** As quatro partes da nota, cada uma com o medidor e o que dizer dela. */
export function CriteriaMeters({ criteria, index, remarks = {} }: { criteria: Criteria; index: number; remarks?: Partial<Record<keyof Criteria, string | null>> }) {
  return (
    <dl class={`criteria-list voice-${index + 1}`}>
      {CRITERIA.map(([key, label]) => {
        const value = criteria[key];
        return (
          <div key={key}>
            <dt>
              {label}
              <small>{remarks[key] ?? MEANINGS[key]}</small>
            </dt>
            <dd>{value === null ? '–' : Math.round(value)}</dd>
            <dd class="criteria-meter" aria-hidden="true">
              <span style={{ width: `${value ?? 0}%` }} />
            </dd>
          </div>
        );
      })}
    </dl>
  );
}
