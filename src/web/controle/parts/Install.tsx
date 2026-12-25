import { signal } from '@preact/signals';
import { useEffect, useState } from 'preact/hooks';
import { Download, Maximize, Minimize } from 'lucide-preact';
import type { ServerState } from '@/protocol';
import { describeDevice } from '@/session';
import { run } from '@/ui/controls';

/** Evento do Chrome que permite instalar com um toque; só existe em endereço seguro. */
interface InstallPrompt extends Event {
  prompt(): Promise<void>;
  readonly userChoice: Promise<{ outcome: 'accepted' | 'dismissed' }>;
}

const installPrompt = signal<InstallPrompt | null>(null);

addEventListener('beforeinstallprompt', (event) => {
  event.preventDefault();
  installPrompt.value = event as InstallPrompt;
});
addEventListener('appinstalled', () => {
  installPrompt.value = null;
});

/** Já está rodando como aplicativo, sem as barras do navegador. */
export function isInstalled(): boolean {
  return matchMedia('(display-mode: standalone), (display-mode: fullscreen)').matches || (navigator as { standalone?: boolean }).standalone === true;
}

export async function prepareOffline(): Promise<void> {
  // Só em endereço seguro. Por HTTP o app funciona igual, apenas sem a tela de "fora do ar" própria.
  if (isSecureContext && 'serviceWorker' in navigator && import.meta.env.PROD) {
    try {
      await navigator.serviceWorker.register('/sw.js');
    } catch {
      // Certificado ainda não instalado neste aparelho: segue sem o recurso.
    }
  }
}

export function InstallGuide({ server }: { server: ServerState | undefined }) {
  if (isInstalled()) {
    return <p class="hint">Já está instalado neste aparelho.</p>;
  }

  if (installPrompt.value) {
    return (
      <button
        type="button"
        class="button primary"
        onClick={() =>
          void run(async () => {
            const prompt = installPrompt.value!;
            await prompt.prompt();
            await prompt.userChoice;
            installPrompt.value = null;
          })
        }
      >
        <Download size={20} /> Instalar o aplicativo
      </button>
    );
  }

  const { platform } = describeDevice();
  if (platform === 'iPadOS' || platform === 'iOS') {
    return (
      <ol class="steps">
        <li>Abra este endereço no Safari.</li>
        <li>
          Toque em <b>Compartilhar</b> e depois em <b>Adicionar à Tela de Início</b>.
        </li>
        <li>
          Confirme em <b>Adicionar</b>. O Karaokê passa a abrir em tela cheia, como um aplicativo.
        </li>
      </ol>
    );
  }

  if (platform !== 'Android') {
    return <p class="hint">No Chrome ou no Edge, use a opção Instalar no menu do navegador.</p>;
  }

  if (!server?.secureUrl) {
    return <p class="hint">Para instalar no Android, ligue a conexão segura no painel do computador, em Conexão. Sem isso, use Adicionar à tela inicial no menu do Chrome.</p>;
  }

  return (
    <ol class="steps">
      <li>
        <a href="/api/certificate" download="karaoke-pro.crt">
          Baixe o certificado do Karaokê
        </a>
        . Ele só vale para este computador, dentro da sua rede.
      </li>
      <li>
        Nos Ajustes do Android, procure por <b>certificado de CA</b>, escolha instalar e selecione o arquivo <b>karaoke-pro.crt</b>.
      </li>
      <li>
        Abra <a href={server.secureUrl}>{server.secureUrl.replace('https://', '')}</a> no Chrome e toque em <b>Instalar o aplicativo</b>.
      </li>
    </ol>
  );
}

export function FullscreenButton() {
  const [full, setFull] = useState(Boolean(document.fullscreenElement));
  useEffect(() => {
    const update = () => setFull(Boolean(document.fullscreenElement));
    document.addEventListener('fullscreenchange', update);
    return () => document.removeEventListener('fullscreenchange', update);
  }, []);

  if (!document.fullscreenEnabled || isInstalled()) {
    return null;
  }

  return (
    <button type="button" class="button" onClick={() => void (full ? document.exitFullscreen() : document.documentElement.requestFullscreen({ navigationUI: 'hide' }))}>
      {full ? <Minimize size={20} /> : <Maximize size={20} />} {full ? 'Sair da tela cheia' : 'Tela cheia'}
    </button>
  );
}
