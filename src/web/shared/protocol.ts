// Formatos trocados com o servidor. Os nomes dos tópicos estão em Realtime/Topics.cs.

export type Role = 'display' | 'guest' | 'operator' | 'admin';
export type DeviceKind = 'tablet' | 'phone' | 'computer' | 'tv';

export interface SessionDevice {
  id: string;
  name: string;
  role: Role;
  kind: DeviceKind;
}

export interface Session {
  paired: boolean;
  device: SessionDevice | null;
  serverName: string;
  pinEnabled: boolean;
}

export interface ServerState {
  id: string;
  name: string;
  version: string;
  url: string;
  localName: string;
  localUrl: string;
  secureUrl: string | null;
  addresses: { name: string; address: string; url: string }[];
  httpPort: number;
  portBusy: number | null;
  discovery: boolean;
}

export interface QrCode {
  size: number;
  path: string;
}

export interface PairingState {
  url: string;
  address: string;
  localAddress: string;
  pin: string | null;
  showOnTv: boolean;
  online: boolean;
  qr: QrCode;
}

export interface DeviceState {
  id: string;
  name: string;
  kind: DeviceKind;
  platform: string;
  role: Role;
  isInternal: boolean;
  pairedBy: 'qr' | 'pin' | 'local';
  createdAt: string;
  lastSeenAt: string;
  address: string | null;
  online: boolean;
}

export interface ShellState {
  available: boolean;
  tvOpen: boolean;
  tvScreen: string | null;
  screens: { id: string; label: string; width: number; height: number; isPrimary: boolean }[];
  startWithWindows: boolean;
  problem: string | null;
}

export interface Topics {
  server: ServerState;
  pairing: PairingState;
  devices: DeviceState[];
  shell: ShellState;
}
