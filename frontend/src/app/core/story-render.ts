import { MediaService } from './media.service';
import { StoryElement, StorySlide } from './models';
import { heightOf, jpegOf, openPicture, widthOf } from './picture-fit';
import { contrastOn } from './story-kit';

/** The size Facebook and Instagram recommend for a story. */
export const STORY_WIDTH = 1080;
export const STORY_HEIGHT = 1920;

const isVideo = (s: StorySlide) => s.background.type === 'video' && !!s.background.mediaName;

export const TEXT_OVER_VIDEO = 'the text over the video';

/** What of a slide can't go up with it, in words for the person. Empty when all of it can. */
export function leftOut(slide: StorySlide): string[] {
  const out: string[] = [];
  const names: Record<string, string> = { poll: 'poll', quiz: 'quiz', question: 'question box', slider: 'emoji slider', link: 'link' };
  const stickers = [...new Set(slide.elements.filter((e) => e.type === 'sticker').map((e) => names[e.kind ?? ''] ?? 'sticker'))];
  if (stickers.length) out.push(`the ${stickers.join(' and the ')}`);
  if (isVideo(slide) && slide.elements.some((e) => e.type === 'text' && e.text?.trim())) out.push(TEXT_OVER_VIDEO);
  return out;
}

/**
 * Draws a slide the way the editor shows it, as a 1080 × 1920 JPEG: background, picture, darkening and text. Interactive stickers
 * are left out, because a picture of a poll nobody can tap would only confuse people. Returns null for a slide with a video
 * background: the video itself is what goes up.
 */
export async function renderSlide(slide: StorySlide, media: MediaService): Promise<Blob | null> {
  if (isVideo(slide)) return null;
  const canvas = document.createElement('canvas');
  canvas.width = STORY_WIDTH;
  canvas.height = STORY_HEIGHT;
  const ctx = canvas.getContext('2d');
  if (!ctx) throw new Error('This browser couldn’t draw the story.');
  ctx.imageSmoothingQuality = 'high';

  const bg = slide.background;
  if (bg.type === 'color') ctx.fillStyle = bg.color ?? '#7c3aed';
  else ctx.fillStyle = gradient(ctx, bg.angle ?? 160, bg.from ?? '#7c3aed', bg.to ?? '#db2777');
  ctx.fillRect(0, 0, STORY_WIDTH, STORY_HEIGHT);

  if (bg.type === 'image' && bg.mediaName) {
    const picture = await openPicture(await media.objectUrl(bg.mediaName));
    const scale = Math.max(STORY_WIDTH / widthOf(picture), STORY_HEIGHT / heightOf(picture));
    const w = widthOf(picture) * scale;
    const h = heightOf(picture) * scale;
    ctx.drawImage(picture, (STORY_WIDTH - w) / 2, (STORY_HEIGHT - h) / 2, w, h);
    if (bg.dim) {
      ctx.fillStyle = `rgba(0, 0, 0, ${bg.dim})`;
      ctx.fillRect(0, 0, STORY_WIDTH, STORY_HEIGHT);
    }
  }

  await document.fonts?.ready;
  for (const e of slide.elements) if (e.type === 'text' && e.text) drawText(ctx, e);
  return jpegOf(canvas);
}

/** The same line a CSS linear-gradient takes: through the middle, long enough to reach the corners. */
function gradient(ctx: CanvasRenderingContext2D, degrees: number, from: string, to: string): CanvasGradient {
  const a = (degrees * Math.PI) / 180;
  const half = (Math.abs(STORY_WIDTH * Math.sin(a)) + Math.abs(STORY_HEIGHT * Math.cos(a))) / 2;
  const cx = STORY_WIDTH / 2;
  const cy = STORY_HEIGHT / 2;
  const g = ctx.createLinearGradient(cx - Math.sin(a) * half, cy + Math.cos(a) * half, cx + Math.sin(a) * half, cy - Math.cos(a) * half);
  g.addColorStop(0, from);
  g.addColorStop(1, to);
  return g;
}

function drawText(ctx: CanvasRenderingContext2D, e: StoryElement): void {
  const size = (e.fontSize ?? 0.06) * STORY_WIDTH;
  const highlight = e.style === 'highlight';
  const box = { x: e.x * STORY_WIDTH, y: e.y * STORY_HEIGHT, w: e.w * STORY_WIDTH };
  const padX = highlight ? 0.6 * size : 0;
  const padY = highlight ? 0.4 * size : 0;
  const lineHeight = 1.15 * size;

  ctx.save();
  ctx.font = `${e.weight ?? 700} ${size}px ${getComputedStyle(document.body).fontFamily}`;
  ctx.textBaseline = 'alphabetic';
  ctx.lineJoin = 'round';
  const lines = wrap(ctx, e.text ?? '', box.w - 2 * padX);
  const widest = Math.max(...lines.map((l) => ctx.measureText(l).width));
  // The highlight box is only as wide as its text; everything else is laid out over the full width of the item.
  const inner = highlight ? Math.min(widest, box.w - 2 * padX) : box.w;

  if (highlight) {
    ctx.fillStyle = e.color ?? '#ffffff';
    ctx.beginPath();
    ctx.roundRect(box.x, box.y, inner + 2 * padX, lines.length * lineHeight + 2 * padY, 0.35 * size);
    ctx.fill();
  }

  const m = ctx.measureText('Hg');
  const ascent = m.fontBoundingBoxAscent ?? 0.9 * size;
  const descent = m.fontBoundingBoxDescent ?? 0.25 * size;
  const align = e.align ?? 'center';
  lines.forEach((line, i) => {
    const width = ctx.measureText(line).width;
    const x = box.x + padX + (align === 'left' ? 0 : align === 'right' ? inner - width : (inner - width) / 2);
    const y = box.y + padY + i * lineHeight + (lineHeight - ascent - descent) / 2 + ascent;
    if (e.style === 'outline') {
      ctx.strokeStyle = '#000';
      ctx.lineWidth = 0.12 * size;
      ctx.strokeText(line, x, y);
    }
    if (e.style === 'shadow') {
      ctx.shadowColor = 'rgba(0, 0, 0, 0.65)';
      ctx.shadowBlur = 0.25 * size;
      ctx.shadowOffsetY = 0.06 * size;
    }
    ctx.fillStyle = highlight ? contrastOn(e.color) : (e.color ?? '#ffffff');
    ctx.fillText(line, x, y);
    ctx.shadowColor = 'transparent';
  });
  ctx.restore();
}

/** Breaks text into lines like the browser does: at spaces, keeping line breaks, and inside a word only when it is too long by itself. */
function wrap(ctx: CanvasRenderingContext2D, text: string, width: number): string[] {
  const fits = (s: string) => ctx.measureText(s).width <= width + 0.5;
  const out: string[] = [];
  for (const paragraph of text.replace(/\r/g, '').split('\n')) {
    let line = '';
    for (const word of paragraph.split(/( +)/)) {
      if (word === '') continue;
      if (fits(line + word) || /^ +$/.test(word)) {
        line += word;
        continue;
      }
      if (line.trim()) out.push(line.trimEnd());
      line = word;
      while (!fits(line)) {
        const letters = [...line];
        let n = letters.length - 1;
        while (n > 1 && !fits(letters.slice(0, n).join(''))) n--;
        out.push(letters.slice(0, n).join(''));
        line = letters.slice(n).join('');
      }
    }
    out.push(line.trimEnd());
  }
  return out;
}
