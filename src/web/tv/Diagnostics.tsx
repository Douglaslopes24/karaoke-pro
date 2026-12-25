import { useEffect, useState } from 'preact/hooks';
import { realtime } from '@/realtime';
import { refreshInterval, songAt } from './frames';
import { sheet } from './sheet';
import { stats } from './stats';

/** Quadro técnico, aberto com a tecla D: mostra se imagem e som estão juntos. */
export function Diagnostics() {
  const [, redraw] = useState(0);
  useEffect(() => {
    const timer = setInterval(() => redraw((n) => n + 1), 250);
    return () => clearInterval(timer);
  }, []);

  const video = document.querySelector('video');
  const quality = video?.getVideoPlaybackQuality?.();
  const rows: [string, string][] = [
    ['Conexão', `${realtime.status.value}, relógio ±${realtime.clockError.toFixed(1)} ms`],
    ['Tela', `${innerWidth} × ${innerHeight}, ${(1000 / refreshInterval()).toFixed(0)} quadros por segundo`],
    ['Música', `${(songAt(performance.now()) / 1000).toFixed(2)} s, linha ${stats.line + 1}`],
  ];
  if (video) {
    rows.push(
      ['Vídeo', sheet.value?.video ? `${video.videoWidth} × ${video.videoHeight}, ${quality?.droppedVideoFrames ?? 0} de ${quality?.totalVideoFrames ?? 0} quadros perdidos` : 'sem vídeo'],
      ['Imagem', `${stats.videoError >= 0 ? '+' : ''}${stats.videoError.toFixed(0)} ms do som, velocidade ${stats.videoRate.toFixed(2)}, ${stats.videoJumps} saltos`],
    );
  }

  return (
    <dl class="diagnostics">
      {rows.map(([name, value]) => (
        <div key={name}>
          <dt>{name}</dt>
          <dd>{value}</dd>
        </div>
      ))}
    </dl>
  );
}
