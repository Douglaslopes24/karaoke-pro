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
/** "turns" é só do duelo: a música toca duas vezes, uma para cada um. */
export type DuetKind = 'alternating' | 'together' | 'parts' | 'turns';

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
  /** A pontuação está ligada nesta festa. */
  scoring: boolean;
  /** As maiores notas da casa nesta música, uma por pessoa. */
  marks: SongMark[];
}

/** A maior nota de alguém numa música. */
export interface SongMark {
  participant: Participant;
  total: number;
  performanceId: number;
  sungAt: string;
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
  /** Para qual competição esta apresentação vale. */
  competition: CompetitionName | null;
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
  /** No duelo um de cada vez, a posição de quem canta agora; nulo quando não há vez. */
  turn: number | null;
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

/** O ritmo da festa. */
export interface StageSettings {
  autoPlay: boolean;
  announceSeconds: number;
  resultsSeconds: number;
}

export interface ScreenSettings {
  lyricsSize: number;
  margin: number;
  pictureLagMs: number;
}

export interface ScreenState extends ScreenSettings {
  /** Um estalo e uma batida na tela a cada segundo, para acertar imagem e som. */
  syncTest: boolean;
}

/** O tom da música e o lugar em que as vozes das caixas parecem estar. A nota de ninguém depende disto. */
export interface Mix {
  /** Da música, em decibéis, como as sete faixas do equalizador, da mais grave à mais aguda. */
  bass: number;
  treble: number;
  equalizer: number[];
  /** Forças de 0 a 100; repetições em porcentagem do que sobra de uma para a outra. */
  echo: number;
  echoMs: number;
  echoRepeats: number;
  reverb: number;
  reverbSeconds: number;
  cutsHowl: boolean;
}

export type AudioConnection = 'unknown' | 'jack' | 'usb' | 'bluetooth' | 'hdmi' | 'asio' | 'virtual';

export interface SoundState {
  musicVolume: number;
  guideVolume: number;
  mix: Mix;
  device: string | null;
  connection: AudioConnection | null;
  exclusive: boolean;
  latencyMs: number;
  /** Demora depois da placa: televisão, receiver, caixa Bluetooth. */
  outputDelayMs: number;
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

export type NoiseReduction = 'off' | 'light' | 'strong';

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
  /** Tom, redução de ruído e parte do eco e do reverb desta voz nas caixas. */
  bass: number;
  mid: number;
  treble: number;
  noise: NoiseReduction;
  effects: number;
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
  /** Frequências cortadas agora por microfonia, e quanto a voz está mais baixa por causa dela. */
  cuts: number;
  loweredDb: number;
}

export type NoteKind = 'normal' | 'golden' | 'freestyle' | 'rap';

/** "flagged": há nota, mas algo atrapalhou; "unreliable": não há como dar uma nota honesta. */
export type Confidence = 'reliable' | 'flagged' | 'unreliable';
export type ScoreIssue = 'tooLittleVoice' | 'missingSound' | 'distorted' | 'songSkipped' | 'songRepeated';
export type UnscoredReason = 'disabled' | 'noReference' | 'noMicrophone' | 'interrupted';

/** As quatro partes da nota, de 0 a 100. O ritmo é nulo quando houve poucas entradas para julgar. */
export interface Criteria {
  pitch: number;
  accuracy: number;
  rhythm: number | null;
  continuity: number;
}

export interface VoiceResult {
  total: number | null;
  criteria: Criteria;
  /** Quanto da melodia apareceu na voz, de 0 a 1. */
  coverage: number;
  confidence: Confidence;
  issues: ScoreIssue[];
}

/** Uma música cantada, como ficou guardada. */
export interface PerformanceResult {
  id: number;
  song: Song;
  mode: SingingMode;
  duet: DuetKind | null;
  sungAt: string;
  /** "voice" diz em qual resultado a pessoa está; quem divide o microfone divide a nota. */
  singers: { participant: Participant; voice: number | null }[];
  voices: VoiceResult[];
  /** A nota da dupla, num dueto com dois microfones. */
  combined: number | null;
  unscored: UnscoredReason | null;
  /** Voz que venceu o duelo; nulo no empate. */
  winner: number | null;
  engine: number;
  competition: CompetitionName | null;
  /** As marcas que caíram naquela hora, no máximo uma por voz. */
  records: BrokenRecord[];
}

/** "song": a maior nota da casa na música; "personal": a maior da pessoa; "personalInSong": a maior dela nesta música. */
export type RecordKind = 'song' | 'personal' | 'personalInSong';

export interface BrokenRecord {
  voice: number;
  kind: RecordKind;
  /** A nota que era a maior, e de quem. */
  previous: number;
  holder: Participant;
}

/** "night" é a festa de agora, que vai até as seis da manhã. */
export type RankingPeriod = 'night' | 'month' | 'all';
export type RankingOrder = 'best' | 'average' | 'duels';

export interface RankedSinger {
  /** Quem empata divide a posição. */
  position: number;
  participant: Participant;
  /** Quantas notas contaram. */
  scores: number;
  best: number;
  average: number;
  duels: number;
  wins: number;
}

export interface Ranking {
  since: string | null;
  singers: RankedSinger[];
}

/** Uma nota de uma pessoa. */
export interface PersonMark {
  song: Song;
  total: number;
  performanceId: number;
  sungAt: string;
  /** Também é a maior da casa nesta música. */
  isRecord: boolean;
}

/** Tudo o que uma pessoa já fez no palco. */
export interface Profile {
  participant: Participant;
  performances: number;
  songs: number;
  lastSungAt: string | null;
  /** A linha dela no ranking de sempre, pela maior nota. */
  ranking: RankedSinger | null;
  /** Quantas pessoas estão nesse ranking. */
  ranked: number;
  criteria: Criteria | null;
  /** As últimas notas, da mais antiga para a mais nova. */
  recent: PersonMark[];
  /** As melhores músicas dela, uma nota de cada. */
  marks: PersonMark[];
}

/** Pontos corridos ou mata-mata. */
export type CompetitionKind = 'league' | 'knockout';

export interface CompetitionName {
  id: number;
  name: string;
}

export interface Standing {
  position: number;
  participant: Participant;
  points: number;
  scores: { performanceId: number; title: string; total: number }[];
}

/** Um confronto da chave. Quem ainda depende de outro confronto fica nulo. */
export interface Match {
  first: Participant | null;
  second: Participant | null;
  winnerId: number | null;
  /** O duelo que decidiu; nulo quando foi decidido fora do palco. */
  performanceId: number | null;
  totals: (number | null)[];
  /** Os dois já se conhecem e falta cantar. */
  isOpen: boolean;
}

export interface Competition extends CompetitionName {
  kind: CompetitionKind;
  /** Nos pontos corridos, quantas músicas cada um canta. */
  songsEach: number;
  createdAt: string;
  /** Nulo enquanto está valendo. */
  endedAt: string | null;
  standings: Standing[];
  /** Da primeira fase à final. */
  rounds: Match[][];
  champions: Participant[];
}

/** Uma linha da letra que já terminou. */
export interface LineScore {
  line: number;
  startMs: number;
  endMs: number;
  score: number;
}

/** O que um microfone já cantou. */
export interface LiveScore {
  /** Posições, na lista de cantores, de quem canta nele. */
  singers: number[];
  total: number | null;
  criteria: Criteria | null;
  line: LineScore | null;
  issues: ScoreIssue[];
}

export interface ScoreState {
  take: number;
  /** Por que esta música não vale nota. */
  unscored: UnscoredReason | null;
  voices: LiveScore[];
  /** A maior nota da casa nesta música, antes desta apresentação. */
  record: SongMark | null;
  /** Depois que a música acaba e a conta fecha. */
  result: PerformanceResult | null;
  hasFailed: boolean;
  showNotes: boolean;
  showScore: boolean;
}

export interface MelodyNote {
  start: number;
  end: number;
  midi: number;
  kind: NoteKind;
  /** Linha da letra em que a nota está. */
  line: number;
  /** Uma segunda voz que também vale para quem canta sozinho. */
  alternative: boolean;
}

/** O que cada microfone deve cantar na música do palco. */
export interface StageMelody {
  take: number;
  voices: MelodyNote[][];
}

/** A altura da voz em fila: tempo, nota e 1 se está certa, de três em três. */
export type VoicePoints = readonly number[];

export interface AnalyzedNote {
  start: number;
  end: number;
  midi: number;
  kind: NoteKind;
  line: number;
  /** A sílaba cantada nela; “~” continua a anterior. */
  text: string;
  /** Falso quando faltou som do microfone, ou a música não passou por aqui. */
  heard: boolean;
  /** Quanto da nota teve voz e quanto foi na altura certa, de 0 a 1. */
  sung: number;
  hit: number;
  /** Quanto a voz ficou acima ou abaixo do tom, em centésimos de semitom. */
  cents: number | null;
  /** Quanto a voz entrou atrasada ou adiantada. */
  onsetMs: number | null;
}

export interface AnalyzedLine {
  line: number;
  start: number;
  end: number;
  score: number;
  text: string;
}

export interface AnalyzedVoice {
  /** Atraso constante descontado antes da comparação. */
  alignmentMs: number;
  isDelayMeasured: boolean;
  notes: AnalyzedNote[];
  lines: AnalyzedLine[];
  trace: VoicePoints;
}

/** A comparação completa de uma apresentação com a melodia. */
export interface PerformanceAnalysis {
  engine: { stored: number; current: number };
  pitchTolerance: number;
  rhythmTolerance: number;
  tuningCents: number;
  voices: AnalyzedVoice[];
}

/** A conta de uma nota guardada, refeita a partir das medidas. */
export interface ScoreProof {
  matches: boolean;
  engine: { stored: number; current: number };
  voices: { total: number | null; criteria: Criteria }[];
}

/** Como a nota é dada. Vale a proporção entre os pesos; as tolerâncias são em centésimos de semitom e em milissegundos. */
export interface ScoringSettings {
  enabled: boolean;
  pitchWeight: number;
  accuracyWeight: number;
  rhythmWeight: number;
  continuityWeight: number;
  pitchTolerance: number;
  rhythmTolerance: number;
  showNotes: boolean;
  showLiveScore: boolean;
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
  /** O que sai nas caixas: o maior pico e quanto a proteção segurou, em decibéis. */
  'output-level': { peakDb: number; heldDb: number } | null;
  screen: ScreenState;
  import: ImportState;
  'audio-devices': { outputs: AudioDevice[]; inputs: AudioDevice[] };
  microphones: MicrophonesState;
  meters: Meter[] | null;
  score: ScoreState | null;
  /** O que cada voz acabou de cantar; só anda com a música. */
  voice: { take: number; voices: VoicePoints[] } | null;
  /** As competições que estão valendo e a última que acabou. A versão muda quando rankings, recordes ou fichas mudam. */
  scoreboard: { version: number; competitions: Competition[] };
}
