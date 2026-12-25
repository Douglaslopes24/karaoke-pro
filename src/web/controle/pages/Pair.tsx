import { useState } from 'preact/hooks';
import { Delete } from 'lucide-preact';
import { describeDevice, message, openSession, pairWithPin, session, sessionError } from '@/session';
import { Logo } from '@/ui/visuals';

const LENGTH = 6;

/** Entrada do aparelho: quem leu o QR Code nem vê esta tela. */
export function PairPage() {
  const [pin, setPin] = useState('');
  const [name, setName] = useState(describeDevice().name);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const unreachable = !session.value;

  const submit = async (value: string) => {
    setBusy(true);
    setError(null);
    try {
      await pairWithPin(value, name);
    } catch (failure) {
      setError(message(failure));
      setPin('');
    } finally {
      setBusy(false);
    }
  };

  const press = (digit: string) => {
    const next = (pin + digit).slice(0, LENGTH);
    setPin(next);
    if (next.length === LENGTH && !busy) {
      void submit(next);
    }
  };

  if (unreachable) {
    return (
      <main class="pair">
        <Logo size={72} />
        <h1>Karaokê fora do ar</h1>
        <p>{sessionError.value} Confira se o computador está ligado e se este aparelho está no mesmo Wi-Fi.</p>
        <button type="button" class="button primary" onClick={() => void openSession()}>
          Tentar de novo
        </button>
      </main>
    );
  }

  const canUsePin = session.value?.pinEnabled;
  return (
    <main class="pair">
      <Logo size={64} />
      <h1>{session.value?.serverName}</h1>
      <p>{canUsePin ? 'Digite o PIN que aparece na televisão ou leia o QR Code com a câmera.' : 'Leia o QR Code da televisão com a câmera deste aparelho.'}</p>
      {canUsePin && (
        <>
          <div class={`pin-dots ${error ? 'wrong' : ''}`} aria-label={`${pin.length} de ${LENGTH} números digitados`}>
            {Array.from({ length: LENGTH }, (_, i) => (
              <span key={i}>{pin[i] ?? ''}</span>
            ))}
          </div>
          <p class="pair-error" role="alert">
            {error ?? sessionError.value ?? ' '}
          </p>
          <div class="keypad">
            {['1', '2', '3', '4', '5', '6', '7', '8', '9'].map((digit) => (
              <button key={digit} type="button" disabled={busy} onClick={() => press(digit)}>
                {digit}
              </button>
            ))}
            <span />
            <button type="button" disabled={busy} onClick={() => press('0')}>
              0
            </button>
            <button type="button" class="erase" disabled={busy || !pin} aria-label="Apagar" onClick={() => setPin(pin.slice(0, -1))}>
              <Delete size={28} />
            </button>
          </div>
          <label class="field">
            <span>Nome deste aparelho</span>
            <input class="input" maxLength={40} value={name} onInput={(event) => setName(event.currentTarget.value)} />
          </label>
        </>
      )}
    </main>
  );
}
