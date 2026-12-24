import { PublishProgress } from './models';

/** Where a post or story that is being sent has got to, in words. */
export function progressText(p: PublishProgress, channel: string): string {
  if (p.detail) return `${p.detail}: ${stage(p)}`;
  switch (p.stage) {
    case 'uploading': return p.percent ? `Uploading to ${channel}, ${p.percent}%` : `Uploading to ${channel}…`;
    case 'processing': return `${channel} is preparing the video…`;
    case 'publishing': return `Publishing on ${channel}…`;
    default: return `Almost done on ${channel}…`;
  }
}

function stage(p: PublishProgress): string {
  switch (p.stage) {
    case 'uploading': return p.percent ? `uploading, ${p.percent}%` : 'uploading…';
    case 'processing': return 'being prepared…';
    case 'publishing': return 'going up…';
    default: return 'almost done…';
  }
}
