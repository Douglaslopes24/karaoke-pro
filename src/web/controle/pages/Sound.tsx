import { navigate } from '@/router';
import { Module } from '@/ui/module';
import { MusicTone, OutputLevel, VoicePlace, Volumes } from '@/ui/mixer';
import { BackHeader } from '../parts/BackHeader';

/** A mesa de som na mão de quem está no meio da sala, onde o som se ouve de verdade. */
export function SoundPage() {
  return (
    <>
      <BackHeader title="Som" />
      <div class="modules">
        <Module label="Nas caixas">
          <OutputLevel />
        </Module>
        <Volumes />
        <MusicTone />
        <VoicePlace onMicrophones={() => navigate('/mais/microfones')} />
      </div>
    </>
  );
}
