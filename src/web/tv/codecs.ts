/** O que perguntar ao navegador sobre cada formato. Os nomes são os de VideoCodecs, no servidor. */
const FORMATS: Record<string, string> = {
  h264: 'video/mp4; codecs="avc1.640028"',
  vp8: 'video/webm; codecs="vp8"',
  vp9: 'video/webm; codecs="vp09.00.40.08"',
  vp9Deep: 'video/webm; codecs="vp09.02.40.10"',
  av1: 'video/mp4; codecs="av01.0.08M.08"',
  av1Deep: 'video/mp4; codecs="av01.0.08M.10"',
  hevc: 'video/mp4; codecs="hvc1.1.6.L120.B0"',
  hevcDeep: 'video/mp4; codecs="hvc1.2.4.L120.B0"',
};

/** Estes qualquer computador mostra; os outros, só se ele disser que consegue sem engasgar. */
const LIGHT = new Set(['h264', 'vp8']);

/** Formatos de vídeo que esta tela mostra. */
export async function playableFormats(): Promise<string[]> {
  const video = document.createElement('video');
  const answers = await Promise.all(
    Object.entries(FORMATS).map(async ([name, contentType]) => {
      if (video.canPlayType(contentType) !== 'probably') {
        return null;
      }

      if (LIGHT.has(name) || !navigator.mediaCapabilities) {
        return name;
      }

      try {
        const answer = await navigator.mediaCapabilities.decodingInfo({ type: 'file', video: { contentType, width: 1920, height: 1080, bitrate: 6_000_000, framerate: 30 } });
        return answer.supported && answer.smooth ? name : null;
      } catch {
        return null;
      }
    }),
  );
  return answers.filter((name) => name !== null);
}
