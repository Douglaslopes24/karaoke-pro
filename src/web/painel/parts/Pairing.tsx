import type { ComponentChildren } from 'preact';
import { realtime } from '@/realtime';
import { QrImage } from '@/ui/visuals';
import { Module } from '../layout';

export function PairByCamera() {
  const pairing = realtime.topic('pairing').value;
  return (
    <Module label="Entrar com a câmera" class="pairing">
      {pairing?.online ? (
        <>
          <QrImage code={pairing.qr} label={`QR Code para conectar em ${pairing.address}`} />
          <p class="hint">Aponte a câmera do tablet ou celular. O código se renova sozinho.</p>
        </>
      ) : (
        pairing && <p class="notice">Este computador não está em nenhuma rede. Conecte-o ao Wi-Fi ou ao cabo do roteador.</p>
      )}
    </Module>
  );
}

export function PairByTyping({ children }: { children?: ComponentChildren }) {
  const pairing = realtime.topic('pairing').value;
  return (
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
      {children}
    </Module>
  );
}
