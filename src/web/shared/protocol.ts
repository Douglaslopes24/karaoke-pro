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
  /** Correção da letra em relação ao som; positiva, a letra aparece mais tarde. */
  lyricsOffsetMs: number;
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

export type StagePhase = 'idle' | 'announcing' | 'playing' | 'paused' | 'results';

/** Ponto da música num instante do relógio do servidor; cada aparelho calcula o resto. */
export interface StagePosition {
  ms: number;
  at: number;
  moving: boolean;
}

export interface StageState {
  phase: StagePhase;
  /** Muda a cada apresentação e a cada recomeço da mesma música. */
  take: number;
  item: QueueItem | null;
  durationMs: number;
  position: StagePosition | null;
  /** Fim da contagem, no relógio do servidor. Nulo: espera alguém tocar. */
  continuesAt: number | null;
  loading: boolean;
  /** Porcento do vídeo que está sendo convertido para a televisão. */
  preparing: number | null;
  problem: string | null;
}

/** De quem é a linha. "any" é a letra comum, sem divisão de vozes. */
export type LyricVoice = 'any' | 'first' | 'second' | 'both';

export interface LyricLine {
  start: number;
  end: number;
  voice: LyricVoice;
  syllables: readonly (readonly [start: number, end: number, text: string])[];
}

/** O que a televisão precisa para mostrar a música do palco. */
export interface SongSheet {
  take: number;
  songId: number;
  lyrics: { kind: LyricsKind; lines: LyricLine[] } | null;
  /** As duas vozes cantam coisas diferentes ao mesmo tempo. */
  split: boolean;
  video: { url: string; gapMs: number } | null;
  videoProblem: string | null;
  cdg: string | null;
}

export interface ScreenSettings {
  lyricsSize: number;
  margin: number;
  pictureLagMs: number;
}

export type AudioConnection = 'unknown' | 'jack' | 'usb' | 'bluetooth' | 'hdmi' | 'asio' | 'virtual';

export interface SoundState {
  musicVolume: number;
  guideVolume: number;
  device: string | null;
  connection: AudioConnection | null;
  exclusive: boolean;
  latencyMs: number;
  problem: string | null;
}

export interface AudioDevice {
  id: string;
  name: string;
  connection: AudioConnection;
  channels: number;
  sampleRate: number;
  isDefault: boolean;
}

export interface Microphone {
  id: string;
  name: string;
  deviceId: string;
  deviceName: string;
  connection: AudioConnection | null;
  /** A partir de zero. */
  channel: number;
  /** Zero ou nulo: só se sabe depois de abrir. */
  channels: number | null;
  sampleRate: number | null;
  exclusive: boolean;
  gainDb: number;
  /** A voz sai também nas caixas. */
  monitor: boolean;
  volume: number;
  participantId: number | null;
  state: 'idle' | 'listening' | 'missing' | 'failed';
  problem: string | null;
  /** Atraso da entrada, segundo o driver. */
  latencyMs: number | null;
  /** Atraso medido com bipes na saída em uso, da caixa até o microfone. */
  delay: { ms: number; spreadMs: number; outputName: string; measuredAt: string } | null;
}

export interface MicrophonesState {
  microphones: Microphone[];
  /** Com qual canta cada um dos que estão no palco, na ordem deles. */
  onStage: { take: number; microphones: (string | null)[] } | null;
  calibrating: string | null;
}

/** O que um microfone ouve agora. Níveis em decibéis abaixo do máximo. */
export interface Meter {
  id: string;
  peakDb: number;
  levelDb: number;
  noiseDb: number;
  clipped: boolean;
  voice: boolean;
  /** Em semitons, com a parte quebrada: 57,1 é um lá 3 um pouco alto. */
  note: number | null;
  noteName: string | null;
  /** Quanto a nota sustentada balança, em centésimos de semitom. */
  wobble: number | null;
  /** Parte de um núcleo do PC que a análise usa. */
  load: number;
}

export type NameOrder = 'auto' | 'artistFirst' | 'titleFirst';

export interface ImportState {
  folders: { path: string; order: NameOrder; present: boolean }[];
  demoSongs: boolean;
  scan: {
    running: boolean;
    progress: { total: number; done: number; added: number; updated: number; failed: number } | null;
    last: { songs: number; added: number; updated: number; restored: number; missing: number; failed: number; absentFolders: string[] } | null;
    finishedAt: string | null;
    error: string | null;
  };
  hasMediaTools: boolean;
  hasSoundFont: boolean;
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
  stage: StageState;
  sound: SoundState;
  screen: ScreenSettings;
  import: ImportState;
  'audio-devices': { outputs: AudioDevice[]; inputs: AudioDevice[] };
  microphones: MicrophonesState;
  meters: Meter[] | null;
}
