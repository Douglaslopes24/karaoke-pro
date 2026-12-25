import { Laptop, Smartphone, Tablet, Trash2, Tv } from 'lucide-preact';
import { api } from '@/api';
import { ago, count } from '@/format';
import type { DeviceKind, DeviceState, Role } from '@/protocol';
import { realtime } from '@/realtime';
import { confirm, run } from '@/ui/controls';
import { Module, Page } from '../layout';

const ICONS: Record<DeviceKind, typeof Tablet> = { tablet: Tablet, phone: Smartphone, computer: Laptop, tv: Tv };

const ROLES: readonly { value: Role; label: string }[] = [
  { value: 'guest', label: 'Convidado: só escolhe músicas' },
  { value: 'operator', label: 'Operador: controla tudo' },
  { value: 'admin', label: 'Administrador: também configura' },
];

export function DevicesPage() {
  const devices = realtime.topic('devices').value;
  const paired = devices?.filter((d) => !d.isInternal) ?? [];
  const online = paired.filter((d) => d.online).length;
  return (
    <Page title="Aparelhos" intro={devices ? `${count(paired.length, 'aparelho pareado', 'aparelhos pareados')}, ${online} em uso agora.` : ' '}>
      <Module label="Tablets e celulares">
        {paired.length === 0 ? (
          <p class="hint">Nenhum aparelho entrou ainda. Mostre o QR Code da página Conexão.</p>
        ) : (
          <ul class="rows">
            {paired.map((device) => (
              <DeviceRow key={device.id} device={device} />
            ))}
          </ul>
        )}
      </Module>
    </Page>
  );
}

function DeviceRow({ device }: { device: DeviceState }) {
  const Icon = ICONS[device.kind];
  const update = (change: { name?: string; role?: Role }) =>
    run(() => api.put(`/api/devices/${device.id}`, { name: device.name, role: device.role, ...change }), 'Aparelho atualizado');

  const remove = async () => {
    if (await confirm('Remover aparelho?', `${device.name} perde o acesso agora e precisará ler o QR Code de novo.`, 'Remover')) {
      await run(() => api.delete(`/api/devices/${device.id}`), 'Aparelho removido');
    }
  };

  return (
    <li class="device">
      <Icon size={26} />
      <div class="device-main">
        <input class="inline-input" aria-label="Nome do aparelho" maxLength={40} value={device.name} onChange={(event) => void update({ name: event.currentTarget.value })} />
        <span class="hint">
          <span class={device.online ? 'led on' : 'led'} /> {device.online ? 'conectado' : `visto ${ago(device.lastSeenAt)}`} · {device.platform}
          {device.address && ` · ${device.address.replace('::ffff:', '')}`}
        </span>
      </div>
      <select class="select" aria-label={`Papel de ${device.name}`} value={device.role} onChange={(event) => void update({ role: event.currentTarget.value as Role })}>
        {ROLES.map((r) => (
          <option key={r.value} value={r.value}>
            {r.label}
          </option>
        ))}
      </select>
      <button type="button" class="icon-button" aria-label={`Remover ${device.name}`} onClick={remove}>
        <Trash2 size={20} />
      </button>
    </li>
  );
}
