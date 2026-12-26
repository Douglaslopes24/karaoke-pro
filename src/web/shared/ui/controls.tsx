import type { ComponentChildren } from 'preact';
import { useEffect, useId, useRef, useState } from 'preact/hooks';
import { signal } from '@preact/signals';
import { X } from 'lucide-preact';
import { message } from '../session';

interface SwitchProps {
  label: string;
  hint?: ComponentChildren;
  checked: boolean;
  disabled?: boolean;
  onChange: (value: boolean) => void;
}

export function Switch({ label, hint, checked, disabled, onChange }: SwitchProps) {
  return (
    <button type="button" class="switch" role="switch" aria-checked={checked} disabled={disabled} onClick={() => onChange(!checked)}>
      <span class="switch-text">
        <strong>{label}</strong>
        {hint && <span class="hint">{hint}</span>}
      </span>
      <span class="track" aria-hidden="true" />
    </button>
  );
}

interface SegmentedProps<T extends string> {
  label: string;
  /** Nulo quando nenhuma das opções é a de agora. */
  value: T | null;
  options: readonly { value: T; label: string }[];
  onChange: (value: T) => void;
}

export function Segmented<T extends string>({ label, value, options, onChange }: SegmentedProps<T>) {
  return (
    <div class="segmented" role="group" aria-label={label}>
      {options.map((option) => (
        <button key={option.value} type="button" aria-pressed={option.value === value} onClick={() => onChange(option.value)}>
          {option.label}
        </button>
      ))}
    </div>
  );
}

interface SliderProps {
  class?: string;
  label: string;
  value: number;
  min?: number;
  max?: number;
  step?: number;
  disabled?: boolean;
  text?: string;
  onInput: (value: number) => void;
  onChange?: (value: number) => void;
}

/** A tinta vai do zero até o valor: num ajuste que sobe e desce, o meio é o repouso. */
export function Slider({ class: extra = '', label, value, min = 0, max = 100, step = 1, disabled, text, onInput, onChange }: SliderProps) {
  const at = (level: number) => (max > min ? ((level - min) / (max - min)) * 100 : 0);
  const zero = Math.min(Math.max(min, 0), max);
  return (
    <input
      type="range"
      class={`slider ${extra}`}
      aria-label={label}
      aria-valuetext={text}
      min={min}
      max={max}
      step={step}
      value={value}
      disabled={disabled}
      style={{ '--from': `${at(Math.min(zero, value))}%`, '--to': `${at(Math.max(zero, value))}%` }}
      onInput={(event) => onInput(Number(event.currentTarget.value))}
      onChange={(event) => onChange?.(Number(event.currentTarget.value))}
    />
  );
}

interface DialProps extends SliderProps {
  hint?: ComponentChildren;
  /** O valor em destaque. */
  text: string;
  /** Como o valor é lido em voz alta, quando o texto é abreviado. */
  spoken?: string;
}

/** Um ajuste com nome, o que ele faz e o valor grande ao lado. */
export function Dial({ label, hint, text, spoken = text, ...slider }: DialProps) {
  return (
    <div class="dial">
      <span>
        {label} {hint && <small>{hint}</small>}
      </span>
      <b>{text}</b>
      <Slider {...slider} label={label} text={spoken} />
    </div>
  );
}

interface SheetProps {
  title: string;
  onClose: () => void;
  footer?: ComponentChildren;
  children: ComponentChildren;
  class?: string;
}

/** Janelas abertas, a de cima por último. */
const openSheets: HTMLElement[] = [];

const FOCUSABLE = 'button:not(:disabled), input:not(:disabled), select:not(:disabled), a[href], [tabindex="0"]';

/** Janela sobre a tela. Prende o foco, fecha com Esc e devolve o foco a quem a abriu. */
export function Sheet({ title, onClose, footer, children, class: extra }: SheetProps) {
  const panel = useRef<HTMLDivElement>(null);
  const titleId = useId();
  const close = useRef(onClose);
  close.current = onClose;

  useEffect(() => {
    const opener = document.activeElement as HTMLElement | null;
    const box = panel.current!;
    // Um campo com autofocus dentro da janela tem preferência.
    (box.querySelector<HTMLElement>('[autofocus]') ?? box).focus();
    openSheets.push(box);

    // Ouve o documento: o botão que tinha o foco pode ter saído da tela, e a tecla iria para o nada.
    const onKeyDown = (event: KeyboardEvent) => {
      if (openSheets[openSheets.length - 1] !== box) {
        return;
      }

      if (event.key === 'Escape') {
        event.stopImmediatePropagation();
        close.current();
      } else if (event.key === 'Tab') {
        keepFocus(event, box);
      }
    };
    document.addEventListener('keydown', onKeyDown);
    return () => {
      document.removeEventListener('keydown', onKeyDown);
      openSheets.splice(openSheets.indexOf(box), 1);
      opener?.focus?.();
    };
  }, []);

  return (
    <div class="overlay" onClick={(event) => event.target === event.currentTarget && onClose()}>
      <div class={`sheet ${extra ?? ''}`} role="dialog" aria-modal="true" aria-labelledby={titleId} tabIndex={-1} ref={panel}>
        <header>
          <h2 id={titleId}>{title}</h2>
          <button type="button" class="icon-button" aria-label="Fechar" onClick={onClose}>
            <X size={22} />
          </button>
        </header>
        <div class="sheet-body">{children}</div>
        {footer && <footer>{footer}</footer>}
      </div>
    </div>
  );
}

/** Tab dá a volta dentro da janela. */
function keepFocus(event: KeyboardEvent, box: HTMLElement): void {
  const items = [...box.querySelectorAll<HTMLElement>(FOCUSABLE)];
  const first = items[0];
  const last = items[items.length - 1];
  const isOutside = !box.contains(document.activeElement);
  if (event.shiftKey && (isOutside || document.activeElement === first || document.activeElement === box)) {
    event.preventDefault();
    last?.focus();
  } else if (!event.shiftKey && (isOutside || document.activeElement === last)) {
    event.preventDefault();
    first?.focus();
  }
}

interface ConfirmRequest {
  title: string;
  text: string;
  action: string;
  resolve: (ok: boolean) => void;
}

const pendingConfirm = signal<ConfirmRequest | null>(null);

/** Pergunta antes de uma ação sem volta. */
export function confirm(title: string, text: string, action: string): Promise<boolean> {
  return new Promise((resolve) => {
    pendingConfirm.value = { title, text, action, resolve };
  });
}

interface TextRequest {
  title: string;
  label: string;
  value: string;
  action: string;
  resolve: (text: string | null) => void;
}

const pendingText = signal<TextRequest | null>(null);

/** Pede um texto curto, como o nome de uma lista. Nulo quando a pessoa desiste. */
export function askText(title: string, label: string, action: string, value = ''): Promise<string | null> {
  return new Promise((resolve) => {
    pendingText.value = { title, label, value, action, resolve };
  });
}

function TextDialog({ request }: { request: TextRequest }) {
  const [text, setText] = useState(request.value);
  const formId = useId();
  const answer = (value: string | null) => {
    pendingText.value = null;
    request.resolve(value);
  };
  return (
    <Sheet
      title={request.title}
      onClose={() => answer(null)}
      footer={
        <button type="submit" form={formId} class="button primary" disabled={!text.trim()}>
          {request.action}
        </button>
      }
    >
      <form
        id={formId}
        onSubmit={(event) => {
          event.preventDefault();
          answer(text.trim());
        }}
      >
        <label class="field">
          <span>{request.label}</span>
          <input class="input" autofocus maxLength={40} value={text} onInput={(event) => setText(event.currentTarget.value)} />
        </label>
      </form>
    </Sheet>
  );
}

interface Toast {
  id: number;
  text: string;
  error: boolean;
}

const toasts = signal<Toast[]>([]);
let nextToast = 1;

export function toast(text: string, error = false): void {
  const id = nextToast++;
  toasts.value = [...toasts.value.slice(-2), { id, text, error }];
  setTimeout(() => {
    toasts.value = toasts.value.filter((t) => t.id !== id);
  }, error ? 5200 : 2600);
}

/** Executa uma ação do usuário; se falhar, mostra o motivo que o servidor deu. */
export async function run(action: () => Promise<unknown>, success?: string): Promise<boolean> {
  try {
    await action();
    if (success) {
      toast(success);
    }

    return true;
  } catch (error) {
    toast(message(error), true);
    return false;
  }
}

/** Avisos e confirmações: um por tela, no fim da árvore. */
export function Overlays() {
  const asking = pendingConfirm.value;
  const answer = (ok: boolean) => {
    asking?.resolve(ok);
    pendingConfirm.value = null;
  };
  return (
    <>
      {pendingText.value && <TextDialog key={pendingText.value.title} request={pendingText.value} />}
      {asking && (
        <Sheet
          title={asking.title}
          onClose={() => answer(false)}
          footer={
            <>
              <button type="button" class="button" onClick={() => answer(false)}>
                Cancelar
              </button>
              <button type="button" class="button danger" onClick={() => answer(true)}>
                {asking.action}
              </button>
            </>
          }
        >
          <p>{asking.text}</p>
        </Sheet>
      )}
      <div class="toasts" role="status" aria-live="polite">
        {toasts.value.map((t) => (
          <div key={t.id} class={t.error ? 'toast error' : 'toast'}>
            {t.text}
          </div>
        ))}
      </div>
    </>
  );
}
