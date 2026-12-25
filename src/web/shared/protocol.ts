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

export type MediaKind = 'audio' | 'video' | 'cdg' | 'midi';
export type LyricsKind = 'none' | 'line' | 'word' | 'embedded';
export type SingingMode = 'solo' | 'duet' | 'duel' | 'group';
export type DuetKind = 'alternating' | 'together' | 'parts';

export interface Song {
  id: number;
  title: string;
  artistId: number;
  artist: string;
  album: string | null;
  genre: string | null;
  year: number | null;
  durationMs: number;
  media: MediaKind;
  lyrics: LyricsKind;
  cover: string | null;
  /** Vozes escritas na referência; zero significa que a música não recebe nota. */
  parts: number;
  available: boolean;
  playCount: number;
  favorite: boolean;
  /** Trecho da letra encontrado pela busca. */
  snippet: string | null;
}

export interface SongDetails {
  song: Song;
  reference: { source: string; parts: number; noteCount: number; problem: string | null } | null;
}

export interface Artist {
  id: number;
  name: string;
  songs: number;
  cover: string | null;
}

export interface Genre {
  name: string;
  songs: number;
}

export interface Page<T> {
  total: number;
  items: T[];
}

export interface Participant {
  id: number;
  name: string;
  color: number;
  avatar: string | null;
  createdBy: string;
}

export interface Singer {
  participant: Participant;
  microphoneId: string | null;
}

export interface QueueItem {
  id: number;
  song: Song;
  mode: SingingMode;
  duet: DuetKind | null;
  singers: Singer[];
  addedBy: string;
  addedByName: string;
  addedAt: string;
}

export interface QueueState {
  onStage: QueueItem | null;
  items: QueueItem[];
  durationMs: number;
}

export interface Playlist {
  id: number;
  name: string;
  songs: number;
  durationMs: number;
  covers: string[];
}

export interface Topics {
  server: ServerState;
  pairing: PairingState;
  devices: DeviceState[];
  shell: ShellState;
  queue: QueueState;
  participants: Participant[];
  playlists: Playlist[];
  library: { songs: number; version: number };
}
