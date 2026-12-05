import { Component, effect, inject, input, signal } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { MediaService } from '../core/media.service';

/** Shows one of the signed-in user's uploaded images, filling its container. Shows a quiet placeholder while loading or if it can't be loaded. */
@Component({
  selector: 'app-media-image',
  imports: [MatIconModule],
  template: `
    @if (url(); as u) {
      <img [src]="u" [alt]="alt()" />
    } @else {
      <div class="ph" [class.failed]="failed()" role="img" [attr.aria-label]="failed() ? 'Image could not be loaded' : 'Loading image'">
        <mat-icon aria-hidden="true">{{ failed() ? 'broken_image' : 'image' }}</mat-icon>
      </div>
    }
  `,
  styles: `
    :host { display: block; width: 100%; height: 100%; }
    img { width: 100%; height: 100%; object-fit: cover; display: block; }
    .ph { width: 100%; height: 100%; display: grid; place-items: center; background: #f1f3f6; color: #98a1ae; }
    .ph.failed { color: var(--bad); }
  `,
})
export class MediaImageComponent {
  private readonly media = inject(MediaService);

  readonly name = input<string | null | undefined>(null);
  readonly alt = input('');

  protected readonly url = signal<string | null>(null);
  protected readonly failed = signal(false);

  constructor() {
    effect((onCleanup) => {
      const name = this.name();
      this.url.set(null);
      this.failed.set(false);
      if (!name) return;
      let current = true;
      onCleanup(() => (current = false));
      this.media.objectUrl(name).then(
        (u) => current && this.url.set(u),
        () => current && this.failed.set(true),
      );
    });
  }
}
