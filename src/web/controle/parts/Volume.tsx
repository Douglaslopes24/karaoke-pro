import { Music2, Volume2, VolumeX } from 'lucide-preact';
import { api } from '@/api';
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
