/**
 * Picks a still picture out of a video, entirely in the browser: the frame is drawn on a canvas and saved as a JPEG.
 * It is used for a post's cover picture and for a story's video background. Nothing leaves the browser until the
 * result is uploaded like any other picture.
 */

const LONG_SIDE = 1280;

/** Draws what a <video> is showing right now as a JPEG. Fails if the video has no picture yet or the browser won't let the page read it. */
export function frameOf(video: HTMLVideoElement): Promise<Blob> {
  return new Promise((resolve, reject) => {
    const w = video.videoWidth;
    const h = video.videoHeight;
    if (!w || !h || video.readyState < 2) return reject(new Error('The video has not loaded a picture yet. Wait a moment and try again.'));
    const scale = Math.min(1, LONG_SIDE / Math.max(w, h));
    const canvas = document.createElement('canvas');
    canvas.width = Math.max(2, Math.round(w * scale));
    canvas.height = Math.max(2, Math.round(h * scale));
    const ctx = canvas.getContext('2d');
    if (!ctx) return reject(new Error('This browser could not draw the frame.'));
    try {
      ctx.drawImage(video, 0, 0, canvas.width, canvas.height);
      canvas.toBlob(
        (blob) => (blob ? resolve(blob) : reject(new Error('This browser could not save the frame.'))),
        'image/jpeg',
        0.9,
      );
    } catch {
      // A video from another website can't be read back (the browser calls the canvas "tainted").
      reject(new Error('This browser would not let the page read a frame from this video. Upload a cover picture instead.'));
    }
  });
}

/** Opens `src` out of sight, jumps to `seconds` and returns that frame. For a video the person just chose, so the address is a local one. */
export function frameAt(src: string, seconds: number): Promise<Blob> {
  return new Promise((resolve, reject) => {
    const video = document.createElement('video');
    video.muted = true;
    video.playsInline = true;
    video.preload = 'auto';
    let done = false;
    const finish = (fn: () => void) => {
      if (done) return;
      done = true;
      clearTimeout(timer);
      video.removeAttribute('src');
      video.load();
      fn();
    };
    const timer = setTimeout(() => finish(() => reject(new Error('The video took too long to open.'))), 10_000);
    video.addEventListener('error', () => finish(() => reject(new Error('This browser could not open the video to pick a frame.'))));
    video.addEventListener('loadedmetadata', () => {
      const end = Number.isFinite(video.duration) ? video.duration : seconds;
      video.currentTime = Math.max(0, Math.min(seconds, Math.max(0, end - 0.1)));
    });
    video.addEventListener('seeked', () => frameOf(video).then((b) => finish(() => resolve(b)), (e) => finish(() => reject(e))));
    video.src = src;
  });
}

/** Wraps a picture Blob as a file the upload can send. */
export function asJpegFile(blob: Blob, baseName: string): File {
  return new File([blob], `${baseName.replace(/[^\w.-]+/g, '_').replace(/\.[^.]+$/, '') || 'cover'}.jpg`, { type: 'image/jpeg' });
}
