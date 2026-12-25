import { realtime } from '@/realtime';
import { session, sessionError } from '@/session';
import { Overlays } from '@/ui/controls';
import { PairPage } from './pages/Pair';

export function App() {
  if (!session.value?.paired) {
    return (
      <>
        {(session.value || sessionError.value) && <PairPage />}
        <Overlays />
      </>
    );
  }

  return (
    <div class="empty">
      <h2>{session.value.serverName}</h2>
      <p>{realtime.status.value === 'online' ? 'Conectado.' : 'Reconectando…'}</p>
      <Overlays />
    </div>
  );
}
