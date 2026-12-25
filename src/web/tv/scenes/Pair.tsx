import { useState } from 'preact/hooks';
import { message, pairWithPin, session } from '@/session';
import { PosterText, type PosterBox } from '@/ui/visuals';

const LENGTH = 6;
const HEADLINE: PosterBox = { width: 760, height: 250, largest: 250, lines: 2 };

/** Outra tela da casa mostrando o karaokê: entra com o PIN e só exibe. */
export function Pair() {
  const [error, setError] = useState<string | null>(null);
  const [isBusy, setBusy] = useState(false);

  const submit = async (input: HTMLInputElement) => {
    const pin = input.value.replace(/\D/g, '').slice(0, LENGTH);
    input.value = pin;
    if (pin.length < LENGTH || isBusy) {
      return;
    }

    setBusy(true);
    setError(null);
    try {
      await pairWithPin(pin, 'Televisão');
    } catch (failure) {
      setError(message(failure));
      input.value = '';
    } finally {
      setBusy(false);
    }
  };

  return (
    <main class="pairing">
      <section class="bill">
        <p class="bill-venue ellipsis">{session.value?.serverName}</p>
        <svg class="bill-headline" viewBox={`0 0 ${HEADLINE.width} ${HEADLINE.height}`} role="img" aria-label="Mostrar o karaokê aqui">
          <PosterText text="Mostrar o karaokê aqui" box={HEADLINE} />
        </svg>
        {session.value?.pinEnabled ? (
          <label class="pairing-pin">
            <span>Digite o PIN que está no painel do computador</span>
            <input inputMode="numeric" autocomplete="off" autofocus maxLength={LENGTH} disabled={isBusy} onInput={(e) => void submit(e.currentTarget)} />
            <em role="alert">{error ?? ' '}</em>
          </label>
        ) : (
          <p class="bill-how">A entrada por PIN está desligada. Ligue em “Conexão”, no painel do computador.</p>
        )}
      </section>
    </main>
  );
}
