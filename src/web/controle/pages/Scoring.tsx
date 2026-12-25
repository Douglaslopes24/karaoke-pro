import { ScoringModules } from '@/ui/scoring';
import { BackHeader } from '../parts/BackHeader';

/** Os mesmos ajustes do painel, para quem opera a festa sem ir ao computador. */
export function ScoringPage() {
  return (
    <>
      <BackHeader title="Pontuação" />
      <ScoringModules />
    </>
  );
}
