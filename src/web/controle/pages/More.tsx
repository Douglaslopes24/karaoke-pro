import { useState } from 'preact/hooks';
import { AudioLines, ChevronRight, Heart, ListMusic, LogOut, MicVocal, SlidersHorizontal, SlidersVertical, Users } from 'lucide-preact';
import { realtime } from '@/realtime';
import { navigate } from '@/router';
import { isOperator, leave, renameDevice, session } from '@/session';
import { confirm, run } from '@/ui/controls';
import { PlacePicker } from '@/ui/mixer';
import { FullscreenButton, InstallGuide } from '../parts/Install';
import { PartySettings } from '../parts/PartySettings';

const ROLES = { display: 'Televisão', guest: 'Convidado: escolhe músicas e cuida dos próprios pedidos', operator: 'Operador: controla a fila e a música', admin: 'Administrador' };

const PLACES = [
  { to: '/cantores', label: 'Cantores', icon: Users },
  { to: '/artistas', label: 'Artistas', icon: MicVocal },
  { to: '/favoritas', label: 'Favoritas', icon: Heart },
  { to: '/listas', label: 'Listas', icon: ListMusic },
];

export function MorePage() {
  const server = realtime.topic('server').value;
  const device = session.value!.device!;
  const [name, setName] = useState(device.name);

  const quit = async () => {
    if (await confirm('Sair do karaokê?', 'Este aparelho deixa de controlar o karaokê. Para voltar, leia o QR Code da televisão.', 'Sair')) {
      await run(leave);
    }
  };

  return (
    <div class="more">
      <header class="page-title">
        <h1>Mais</h1>
      </header>
      <ul class="places">
        {PLACES.map(({ to, label, icon: Icon }) => (
          <li key={to}>
            <button type="button" onClick={() => navigate(to)}>
              <Icon size={22} />
              <span>{label}</span>
              <ChevronRight size={20} />
            </button>
          </li>
        ))}
      </ul>
      {isOperator.value && (
        <>
          <PartySettings />
          <Sound />
          <Microphones />
          <section class="block">
            <h2>Pontuação</h2>
            <p class="hint">Se há nota, com que exigência e o que a televisão mostra dela.</p>
            <button type="button" class="button" onClick={() => navigate('/mais/pontuacao')}>
              <SlidersHorizontal size={20} /> Ajustar
            </button>
          </section>
        </>
      )}
      <section class="block">
        <h2>Este aparelho</h2>
        <form
          class="inline-form"
          onSubmit={(event) => {
            event.preventDefault();
            void run(() => renameDevice(name), 'Nome salvo');
          }}
        >
          <label class="field">
            <span>Nome que aparece na fila</span>
            <input class="input" maxLength={40} value={name} onInput={(event) => setName(event.currentTarget.value)} />
          </label>
          <button type="submit" class="button" disabled={!name.trim() || name === device.name}>
            Salvar
          </button>
        </form>
        <p class="hint">{ROLES[device.role]}</p>
        <div class="toolbar">
          <FullscreenButton />
          <button type="button" class="button quiet" onClick={() => void quit()}>
            <LogOut size={18} /> Sair do karaokê
          </button>
        </div>
      </section>
      <section class="block">
        <h2>Instalar como aplicativo</h2>
        <InstallGuide server={server} />
      </section>
      {server && (
        <p class="hint">
          {server.name} · versão {server.version} · {server.localUrl.replace('http://', '')}
        </p>
      )}
    </div>
  );
}

function Sound() {
  const hasVoices = realtime.topic('microphones').value?.microphones.some((m) => m.monitor);
  return (
    <section class="block">
      <h2>Som</h2>
      {hasVoices ? (
        <div class="field">
          <span>Lugar das vozes</span>
          <PlacePicker />
        </div>
      ) : (
        <p class="hint">Graves, agudos, equalizador e o que está saindo nas caixas.</p>
      )}
      <button type="button" class="button" onClick={() => navigate('/mais/som')}>
        <SlidersVertical size={20} /> Abrir a mesa de som
      </button>
    </section>
  );
}

function Microphones() {
  const microphones = realtime.topic('microphones').value?.microphones ?? [];
  const people = realtime.topic('participants').value ?? [];
  return (
    <section class="block">
      <h2>Microfones</h2>
      {microphones.length === 0 ? (
        <p class="hint">Nenhum ligado. No computador, abra o painel em Microfones e escolha a entrada.</p>
      ) : (
        <>
          <ul class="microphones">
            {microphones.map((m) => {
              const owner = people.find((p) => p.id === m.participantId);
              return (
                <li key={m.id}>
                  <span class={m.state === 'missing' || m.state === 'failed' ? 'led bad' : m.problem ? 'led warn' : 'led on'} />
                  <strong>{m.name}</strong>
                  <span class="hint ellipsis">{m.problem ?? (owner ? `de ${owner.name}` : m.deviceName)}</span>
                </li>
              );
            })}
          </ul>
          <button type="button" class="button" onClick={() => navigate('/mais/microfones')}>
            <AudioLines size={20} /> Passar o som
          </button>
        </>
      )}
    </section>
  );
}
