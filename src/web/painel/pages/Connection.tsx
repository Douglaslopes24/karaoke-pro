import { useEffect, useState } from 'preact/hooks';
import { RefreshCw } from 'lucide-preact';
import { api } from '@/api';
import type { Role } from '@/protocol';
import { realtime } from '@/realtime';
import { confirm, run, Segmented, Switch } from '@/ui/controls';
import { QrImage } from '@/ui/visuals';
import { Module, Page } from '../layout';

interface ServerSettings {
  name: string;
  httpPort: number;
  httpsPort: number;
  httpsEnabled: boolean;
  defaultRole: Role;
  pinEnabled: boolean;
  showPairingOnTv: boolean;
}

export function ConnectionPage() {
  const server = realtime.topic('server').value;
  const pairing = realtime.topic('pairing').value;
  const [settings, setSettings] = useState<ServerSettings | null>(null);

  useEffect(() => {
    void run(async () => setSettings(await api.get('/api/settings/server')));
  }, []);

  const save = (change: Partial<ServerSettings>) => {
    if (settings) {
      void run(async () => setSettings(await api.put('/api/settings/server', { ...settings, ...change })));
    }
  };

  const newPin = async () => {
    if (await confirm('Trocar o PIN?', 'O PIN atual deixa de funcionar. Quem já está conectado continua conectado.', 'Trocar PIN')) {
      await run(() => api.post('/api/pairing/pin'), 'PIN trocado');
    }
  };

  return (
    <Page title="Conexão" intro="Conecte tablets e celulares que estejam no mesmo Wi-Fi deste computador.">
      <div class="columns">
        <Module label="Entrar com a câmera" class="pairing">
          {pairing?.online ? (
            <>
              <QrImage code={pairing.qr} label={`QR Code para conectar em ${pairing.address}`} />
              <p class="hint">Aponte a câmera do tablet ou celular. O código se renova sozinho.</p>
            </>
          ) : (
            <p class="notice">Este computador não está em nenhuma rede. Conecte-o ao Wi-Fi ou ao cabo do roteador.</p>
          )}
        </Module>

        <div class="stack">
          <Module label="Entrar digitando">
            <dl class="readouts">
              <div>
                <dt>Endereço</dt>
                <dd>{pairing?.address ?? '…'}</dd>
              </div>
              <div>
                <dt>PIN</dt>
                <dd class="pin">{pairing ? (pairing.pin ?? 'desligado') : '…'}</dd>
              </div>
            </dl>
            <button type="button" class="button small" onClick={newPin} disabled={!pairing?.pin}>
              <RefreshCw size={16} /> Trocar PIN
            </button>
          </Module>

          <Module label="Nome fixo na rede">
            <p class="readout-line">
              <span class={server?.discovery ? 'led on' : 'led'} />
              <strong>{pairing?.localAddress ?? '…'}</strong>
            </p>
            <p class="hint">
              {server?.discovery
                ? 'Continua valendo se o roteador mudar o IP do computador. Alguns celulares Android antigos só entram pelo endereço numérico.'
                : 'O nome ainda não está anunciado na rede. O QR Code e o endereço numérico funcionam normalmente.'}
            </p>
            {server?.portBusy && (
              <p class="notice">
                A porta {server.portBusy} está em uso por outro programa. O karaokê abriu na {server.httpPort}, e ela faz parte do endereço.
              </p>
            )}
          </Module>
        </div>

        {settings && (
          <Module label="Regras de entrada" class="span">
            <label class="field">
              <span>Nome do karaokê</span>
              <input class="input" maxLength={40} value={settings.name} onChange={(event) => save({ name: event.currentTarget.value })} />
            </label>
            <div class="field">
              <span>Quem entra pelo QR Code ou PIN</span>
              <Segmented
                label="Papel de quem entra"
                value={settings.defaultRole}
                options={[
                  { value: 'operator', label: 'Controla tudo' },
                  { value: 'guest', label: 'Só escolhe músicas' },
                ]}
                onChange={(defaultRole) => save({ defaultRole })}
              />
              <small>
                {settings.defaultRole === 'operator'
                  ? 'Bom para uso em casa: qualquer aparelho pausa, pula e muda a fila.'
                  : 'Bom para festas: convidados pedem músicas, mas não mexem na dos outros nem na reprodução.'}
              </small>
            </div>
            <Switch label="Aceitar PIN" hint="Desligado, só entra quem ler o QR Code." checked={settings.pinEnabled} onChange={(pinEnabled) => save({ pinEnabled })} />
            <Switch
              label="Mostrar QR Code e PIN na televisão"
              hint="Aparecem quando ninguém está cantando."
              checked={settings.showPairingOnTv}
              onChange={(showPairingOnTv) => save({ showPairingOnTv })}
            />
          </Module>
        )}
      </div>
    </Page>
  );
}
