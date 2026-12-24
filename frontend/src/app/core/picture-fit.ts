/**
 * Makes pictures fit what Facebook and Instagram take, entirely in the browser: other formats become JPEGs, big files are made
 * smaller, and a picture that is too tall or too wide for Instagram is cropped or placed on a background. Nothing leaves the
 * browser until the result is uploaded like any other picture.
 */

export const MAX_PICTURE_BYTES = 8 * 1024 * 1024;
/** Instagram's limits for a picture in the feed: 4:5 (tall) to 1.91:1 (wide). */
export const MIN_RATIO = 0.8;
export const MAX_RATIO = 1.91;
/** Instagram never shows more than this many pixels across. */
const INSTAGRAM_WIDTH = 1440;
const LONGEST_SIDE = 4096;

export type PictureFill = 'crop' | 'blur' | 'white' | 'black';

export interface PictureFit {
  /** Width divided by height, or null to keep the picture's own shape. */
  ratio: number | null;
  fill: PictureFill;
  /** Cropping only: 1 shows as much as possible, 3 is the closest. */
  zoom: number;
  /** Cropping only: which part stays, 0 to 1 from left to right and top to bottom. */
  x: number;
  y: number;
}

export const PICTURE_SHAPES: { key: string; label: string; ratio: number | null; hint: string }[] = [
  { key: 'original', label: 'As it is', ratio: null, hint: 'Keeps the picture’s own shape' },
  { key: 'portrait', label: 'Tall 4:5', ratio: 0.8, hint: 'Takes up the most room in the feed' },
  { key: 'square', label: 'Square', ratio: 1, hint: 'The classic shape' },
  { key: 'landscape', label: 'Wide 1.91:1', ratio: 1.91, hint: 'For landscapes and link pictures' },
];

export type Drawable = ImageBitmap | HTMLImageElement;

export const widthOf = (p: Drawable): number => ('naturalWidth' in p ? p.naturalWidth : p.width);
export const heightOf = (p: Drawable): number => ('naturalHeight' in p ? p.naturalHeight : p.height);

/** Opens a picture for drawing, the right way up (phones store a photo sideways with a note saying how to turn it). */
export async function openPicture(source: Blob | string): Promise<Drawable> {
  const blob = typeof source === 'string' ? await fetch(source).then((r) => r.blob()) : source;
  if ('createImageBitmap' in window) {
    try {
      return await createImageBitmap(blob, { imageOrientation: 'from-image' });
    } catch {
      // Some browsers can show a format in an <img> that they can't open this way, so that is tried next.
    }
  }
  const url = URL.createObjectURL(blob);
  try {
    const img = new Image();
    img.src = url;
    await img.decode();
    return img;
  } catch {
    throw new Error('This browser can’t open that picture.');
  } finally {
    setTimeout(() => URL.revokeObjectURL(url), 30_000);
  }
}

/** The size the result will have, and the shape used. */
export function fitSize(picture: Drawable, fit: PictureFit): { width: number; height: number } {
  const w = widthOf(picture);
  const h = heightOf(picture);
  const ratio = fit.ratio ?? w / h;
  // Cropping keeps the part's own pixels; fitting on a background needs the whole picture to stay sharp.
  const natural = fit.fill === 'crop' ? Math.min(w, h * ratio) / fit.zoom : Math.max(w, h * ratio);
  const width = Math.max(320, Math.min(INSTAGRAM_WIDTH, Math.round(natural)));
  return { width, height: Math.round(width / ratio) };
}

/** Draws the picture into the canvas the way it will be saved. Also used for the live preview in the picture editor. */
export function drawFit(ctx: CanvasRenderingContext2D, picture: Drawable, width: number, height: number, fit: PictureFit): void {
  const w = widthOf(picture);
  const h = heightOf(picture);
  ctx.imageSmoothingQuality = 'high';
  ctx.fillStyle = fit.fill === 'black' ? '#000' : '#fff';
  ctx.fillRect(0, 0, width, height);

  if (fit.fill === 'crop' || fit.ratio === null) {
    const scale = Math.max(width / w, height / h) * (fit.ratio === null ? 1 : fit.zoom);
    const dw = w * scale;
    const dh = h * scale;
    ctx.drawImage(picture, (width - dw) * fit.x, (height - dh) * fit.y, dw, dh);
    return;
  }

  if (fit.fill === 'blur') {
    // A few pixels stretched over the whole area make a soft blur in every browser (the canvas filter isn't in all of them).
    const small = document.createElement('canvas');
    small.width = 24;
    small.height = Math.max(2, Math.round((24 * height) / width));
    const sctx = small.getContext('2d')!;
    const cover = Math.max(small.width / w, small.height / h) * 1.15;
    sctx.imageSmoothingQuality = 'high';
    sctx.drawImage(picture, (small.width - w * cover) / 2, (small.height - h * cover) / 2, w * cover, h * cover);
    const mid = document.createElement('canvas');
    mid.width = 120;
    mid.height = Math.max(2, Math.round((120 * height) / width));
    const mctx = mid.getContext('2d')!;
    mctx.imageSmoothingQuality = 'high';
    mctx.drawImage(small, 0, 0, mid.width, mid.height);
    ctx.drawImage(mid, 0, 0, width, height);
    ctx.fillStyle = 'rgba(0, 0, 0, 0.12)';
    ctx.fillRect(0, 0, width, height);
  }
  const scale = Math.min(width / w, height / h);
  ctx.drawImage(picture, (width - w * scale) / 2, (height - h * scale) / 2, w * scale, h * scale);
}

/** Saves the picture as a JPEG in the chosen shape, never bigger than 8 MB. */
export async function fitPicture(picture: Drawable, fit: PictureFit): Promise<{ blob: Blob; width: number; height: number }> {
  const size = fitSize(picture, fit);
  const canvas = canvasOf(size.width, size.height);
  drawFit(contextOf(canvas), picture, size.width, size.height, fit);
  return { blob: await jpegOf(canvas), ...size };
}

/** How a picture should be fitted for Instagram when nobody has chosen: untouched if it can be, cropped if hardly anything is lost, else whole on a soft background. */
export function bestFit(width: number, height: number, ratio?: number): PictureFit {
  const own = width / height;
  const target = ratio ?? (own < MIN_RATIO ? MIN_RATIO : own > MAX_RATIO ? MAX_RATIO : null);
  if (target === null || Math.abs(target - own) < 0.004) return { ratio: null, fill: 'crop', zoom: 1, x: 0.5, y: 0.5 };
  const lost = own < target ? 1 - own / target : 1 - target / own;
  return { ratio: target, fill: lost <= 0.15 ? 'crop' : 'blur', zoom: 1, x: 0.5, y: 0.5 };
}

/** What to upload for a file the person chose, and what was done to it (null when it is sent as it is). */
export async function preparePicture(file: File, forInstagram: boolean): Promise<{ file: File; note: string | null }> {
  const jpeg = file.type === 'image/jpeg';
  const known = jpeg || file.type === 'image/png' || file.type === 'image/webp';
  const tooBig = file.size > MAX_PICTURE_BYTES;
  if (known && !tooBig && (jpeg || !forInstagram)) return { file, note: null };

  let picture: Drawable;
  try {
    picture = await openPicture(file);
  } catch {
    throw new Error(
      /hei[cf]$/i.test(file.type) || /\.hei[cf]$/i.test(file.name)
        ? 'This is an iPhone photo in Apple’s own format (HEIC), which this browser can’t open. Share it from the Photos app as “Most Compatible”, or take a screenshot of it, then try again.'
        : 'Choose a JPEG, PNG or WebP picture.',
    );
  }
  const w = widthOf(picture);
  const h = heightOf(picture);
  const scale = Math.min(1, LONGEST_SIDE / Math.max(w, h));
  const canvas = canvasOf(Math.round(w * scale), Math.round(h * scale));
  const ctx = contextOf(canvas);
  ctx.fillStyle = '#fff';      // a JPEG can't be see-through
  ctx.fillRect(0, 0, canvas.width, canvas.height);
  ctx.imageSmoothingQuality = 'high';
  ctx.drawImage(picture, 0, 0, canvas.width, canvas.height);
  const blob = await jpegOf(canvas);
  const mb = (n: number) => (n / 1_048_576).toFixed(1);
  return {
    file: new File([blob], file.name.replace(/\.[^.]+$/, '') + '.jpg', { type: 'image/jpeg' }),
    note: tooBig ? `Made smaller so it can be posted (${mb(file.size)} MB to ${mb(blob.size)} MB).` : 'Saved as a JPEG, the format Instagram takes.',
  };
}

function canvasOf(width: number, height: number): HTMLCanvasElement {
  const c = document.createElement('canvas');
  c.width = Math.max(1, width);
  c.height = Math.max(1, height);
  return c;
}

function contextOf(canvas: HTMLCanvasElement): CanvasRenderingContext2D {
  const ctx = canvas.getContext('2d');
  if (!ctx) throw new Error('This browser couldn’t change the picture.');
  return ctx;
}

/** A canvas as a JPEG of at most 8 MB: high quality first, and lower only if it has to be. */
export async function jpegOf(canvas: HTMLCanvasElement, qualities = [0.92, 0.85, 0.75, 0.6]): Promise<Blob> {
  for (const q of qualities) {
    const blob = await new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, 'image/jpeg', q));
    if (!blob) break;
    if (blob.size <= MAX_PICTURE_BYTES) return blob;
  }
  throw new Error('This browser couldn’t save the picture.');
}
