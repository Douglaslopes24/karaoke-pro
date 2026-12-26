import type { ComponentType } from 'preact';
import { LibraryBig, Mic, MonitorSmartphone, ServerCog, Trophy, Tv, Volume2, Wifi } from 'lucide-preact';
import { realtime } from '@/realtime';
import { navigate, path } from '@/router';
import { isAdmin, session, sessionError } from '@/session';
import { Overlays } from '@/ui/controls';
import { Logo } from '@/ui/visuals';
import { DataNotice } from './parts/DataNotice';
import { ConnectionPage } from './pages/Connection';
import { DevicesPage } from './pages/Devices';
import { LibraryPage } from './pages/Library';
import { MicrophonesPage } from './pages/Microphones';
import { ScoringPage } from './pages/Scoring';
import { SoundPage } from './pages/Sound';
import { SystemPage } from './pages/System';
import { TelevisionPage } from './pages/Television';
import { isSetup, Setup, useFirstTime } from './setup/Setup';

interface Section {
  path: string;
  label: string;
  icon: ComponentType<{ size?: number }>;
  page: ComponentType;
}

const SECTIONS: readonly Section[] = [
  { path: '/painel', label: 'Conexão', icon: Wifi, page: ConnectionPage },
  { path: '/painel/aparelhos', label: 'Aparelhos', icon: MonitorSmartphone, page: DevicesPage },
  { path: '/painel/biblioteca', label: 'Biblioteca', icon: LibraryBig, page: LibraryPage },
  { path: '/painel/microfones', label: 'Microfones', icon: Mic, page: MicrophonesPage },
  { path: '/painel/som', label: 'Som', icon: Volume2, page: SoundPage },
  { path: '/painel/pontuacao', label: 'Pontuação', icon: Trophy, page: ScoringPage },
  { path: '/painel/televisao', label: 'Televisão', icon: Tv, page: TelevisionPage },
  { path: '/painel/sistema', label: 'Sistema', icon: ServerCog, page: SystemPage },
];

export function App() {
  if (!session.value || !isAdmin.value) {
    return <Locked />;
  }

  return isSetup() ? <Setup /> : <Desk />;
}

function Desk() {
  const isFirstTime = useFirstTime();
  const current = SECTIONS.find((s) => s.path === path.value.replace(/\/$/, '')) ?? SECTIONS[0]!;
  const Page = current.page;
  return (
    <div class="desk">
      <aside class="rail">
        <div class="brand">
          <Logo size={38} />
          <span>
            Karaokê <b>Pro</b>
          </span>
        </div>
        <nav aria-label="Seções do painel">
          {SECTIONS.map((section) => (
            <a
              key={section.path}
              href={section.path}
              aria-current={section === current ? 'page' : undefined}
              onClick={(event) => {
                event.preventDefault();
                navigate(section.path);
              }}
            >
              <section.icon size={20} />
              {section.label}
            </a>
          ))}
        </nav>
        <Status />
      </aside>
      <main key={current.path}>
        <DataNotice />
        {!isFirstTime && <Page />}
      </main>
      <Overlays />
    </div>
  );
}

function Status() {
  const server = realtime.topic('server').value;
  const online = realtime.status.value === 'online';
  return (
    <div class="status">
      <span class={online ? 'led on' : 'led bad'} />
      <div>
        <strong>{online ? 'Servidor no ar' : 'Reconectando…'}</strong>
        <span class="hint">{server ? server.url.replace('http://', '') : ' '}</span>
      </div>
    </div>
  );
}

function Locked() {
  if (!session.value && !sessionError.value) {
    return null;
  }

  return (
    <div class="locked">
      <Logo size={64} />
      <h1>Painel do PC</h1>
      <p>
        {sessionError.value ??
          'Abra o painel pelo ícone do Karaokê Pro, ao lado do relógio do Windows. Um tablet também pode abri-lo, se o papel dele for Administrador.'}
      </p>
    </div>
  );
}
