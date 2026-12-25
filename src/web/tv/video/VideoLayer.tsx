import { useEffect, useRef, useState } from 'preact/hooks';
import { realtime } from '@/realtime';
import { onFrame, songAt } from '../frames';
import { stats } from '../stats';
import { Follower } from './follow';

interface Props {
  url: string;
  gapMs: number;
  onProblem: (message: string) => void;
}

/** Parado, a imagem precisa ficar no ponto exato; menos que um quadro não faz diferença. */
const STILL_TOLERANCE = 30;
/** Quanto um salto costuma levar até mostrar o quadro novo; depois do primeiro, vale o medido. */
const FIRST_SEEK_COST = 150;

/** O vídeo do palco, mudo e preso ao relógio da música: o som sai pela placa do PC. */
export function VideoLayer({ url, gapMs, onProblem }: Props) {
  const ref = useRef<HTMLVideoElement>(null);
  const [isShown, setShown] = useState(false);
  const [shape, setShape] = useState<'cover' | 'contain'>('contain');

  useEffect(() => {
    const video = ref.current!;
    const follower = new Follower();
    let seekCost = FIRST_SEEK_COST;
    let seekingSince = 0;
    let callback = 0;
    let isEnded = false;
    stats.videoJumps = 0;

    const wantedAt = (time: number) => songAt(time) + gapMs;
    const jumpTo = (target: number) => {
      seekingSince = performance.now();
      follower.reset();
      video.currentTime = Math.max(0, target) / 1000;
    };

    const correct = (error: number) => {
      stats.videoError = error;
      const rate = follower.next(error);
      if (rate === null) {
        stats.videoJumps++;
        jumpTo(wantedAt(performance.now()) + seekCost);
        return;
      }

      // Em passos de 1%: mudar a velocidade a cada quadro faria alguns computadores engasgarem.
      const rounded = Math.round(rate * 100) / 100;
      if (video.playbackRate !== rounded) {
        video.playbackRate = stats.videoRate = rounded;
      }
    };

    const onVideoFrame = (_: number, frame: VideoFrameCallbackMetadata) => {
      callback = video.requestVideoFrameCallback(onVideoFrame);
      if (seekingSince > 0) {
        seekCost += (performance.now() - seekingSince - seekCost) * 0.5;
        seekingSince = 0;
      } else if (!video.paused && !video.seeking) {
        correct(frame.mediaTime * 1000 - wantedAt(frame.expectedDisplayTime));
      }
    };

    const stop = onFrame((ms) => {
      if (video.readyState < HTMLMediaElement.HAVE_METADATA) {
        return;
      }

      const wanted = ms + gapMs;
      const end = video.duration * 1000;
      const isMoving = realtime.topic('stage').peek()?.position?.moving === true;
      if (isEnded !== wanted >= end) {
        isEnded = wanted >= end;
        setShown(!isEnded);
      }

      if (!isMoving || wanted < 0 || isEnded) {
        if (!video.paused) {
          video.pause();
          follower.reset();
        }

        const target = Math.max(0, Math.min(wanted, end - 1));
        if (!video.seeking && Math.abs(video.currentTime * 1000 - target) > STILL_TOLERANCE) {
          video.currentTime = target / 1000;
        }
      } else if (video.paused) {
        follower.reset();
        // Se o navegador recusar agora, tenta de novo no próximo quadro.
        void video.play().catch(() => undefined);
      } else if (!('requestVideoFrameCallback' in video) && !(video as HTMLVideoElement).seeking) {
        correct((video as HTMLVideoElement).currentTime * 1000 - wanted);
      }
    });

    const onLoaded = () => {
      const ratio = video.videoWidth / Math.max(1, video.videoHeight);
      setShape(ratio > 1.6 && ratio < 2 ? 'cover' : 'contain');
      jumpTo(wantedAt(performance.now()));
      setShown(true);
    };
    const onError = () => onProblem(video.error?.message || `código ${video.error?.code}`);
    video.addEventListener('loadedmetadata', onLoaded);
    video.addEventListener('error', onError);
    video.src = url;
    if ('requestVideoFrameCallback' in video) {
      callback = video.requestVideoFrameCallback(onVideoFrame);
    }

    return () => {
      stop();
      video.cancelVideoFrameCallback?.(callback);
      video.removeEventListener('loadedmetadata', onLoaded);
      video.removeEventListener('error', onError);
      video.removeAttribute('src');
      video.load();
    };
  }, [url, gapMs]);

  return <video ref={ref} class={`video ${shape} ${isShown ? '' : 'gone'}`} muted playsInline preload="auto" disablePictureInPicture tabIndex={-1} />;
}
