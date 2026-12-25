import { ChevronLeft } from 'lucide-preact';
import { realtime } from '@/realtime';
import { navigate } from '@/router';
import { Channel } from '@/ui/channel';
import { useMeters } from '@/ui/meters';

/** Passagem de som: quem está com o tablet anda até a caixa, ouve e ajusta dali mesmo. */
export function MicrophonesPage() {
  useMeters();
  const state = realtime.topic('microphones').value;
  return (
    <>
      <header class="back-header">
        <button type="button" class="icon-button" aria-label="Voltar" onClick={() => navigate('/mais')}>
          <ChevronLeft size={28} />
        </button>
        <h1>Microfones</h1>
      </header>
      {state?.microphones.length === 0 && <NoMicrophones />}
      {!!state?.microphones.length && (
        <>
          <p class="channels-intro">Cante em todos ao mesmo tempo: cada um tem o seu medidor.</p>
          <div class="channels">
            {state.microphones.map((microphone) => (
              <Channel key={microphone.id} microphone={microphone} calibrating={state.calibrating} />
            ))}
          </div>
        </>
      )}
    </>
  );
}

function NoMicrophones() {
  return (
    <div class="empty">
      <h2>Nenhum microfone ligado</h2>
      <p>No computador, abra o painel do Karaokê Pro em Microfones e escolha a entrada.</p>
    </div>
  );
}
