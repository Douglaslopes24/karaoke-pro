import { Mic, Music2, Volume2, VolumeX } from 'lucide-preact';
import { api } from '@/api';
import type { Microphone } from '@/protocol';
import { realtime } from '@/realtime';
import { run, Slider } from '@/ui/controls';
import { useLive } from '@/ui/live';

/** Volume da música, igual em todos os aparelhos. */
export function MusicVolume() {
  const sound = realtime.topic('sound').value;
  const [volume, setVolume] = useLive(sound?.musicVolume ?? 0, (music) => run(() => api.put('/api/sound/volume', { music })));
  return (
    <label class="volume">
      {volume === 0 ? <VolumeX size={20} aria-hidden="true" /> : <Volume2 size={20} aria-hidden="true" />}
      <Slider label="Volume da música" value={volume} disabled={!sound} text={`${volume}%`} onInput={setVolume} />
    </label>
  );
}

/** Só os arquivos MIDI têm a melodia separada do resto. */
export function GuideVolume() {
  const sound = realtime.topic('sound').value;
  const [volume, setVolume] = useLive(sound?.guideVolume ?? 0, (guide) => run(() => api.put('/api/sound/volume', { guide })));
  return (
    <label class="volume">
      <Music2 size={20} aria-hidden="true" />
      <Slider label="Melodia guia" value={volume} disabled={!sound} text={`${volume}%`} onInput={setVolume} />
    </label>
  );
}

/** Volume de uma voz que sai pelas caixas do PC. Com mesa de som, quem manda é a mesa. */
export function VoiceVolume({ microphone }: { microphone: Microphone }) {
  const [volume, setVolume] = useLive(microphone.volume, (value) => run(() => api.patch(`/api/microphones/${microphone.id}`, { volume: value })));
  return (
    <label class="volume">
      <Mic size={20} aria-hidden="true" />
      <Slider label={`Volume de ${microphone.name}`} value={volume} text={`${volume}%`} onInput={setVolume} />
    </label>
  );
}
