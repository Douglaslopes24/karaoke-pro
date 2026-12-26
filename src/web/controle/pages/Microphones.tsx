import { realtime } from '@/realtime';
import { Channel } from '@/ui/channel';
import { useMeters } from '@/ui/meters';
import { BackHeader } from '../parts/BackHeader';

/** Passagem de som: quem está com o tablet anda até a caixa, ouve e ajusta dali mesmo. */
export function MicrophonesPage() {
  useMeters();
  const state = realtime.topic('microphones').value;
  return (
    <>
      <BackHeader title="Microfones" />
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
