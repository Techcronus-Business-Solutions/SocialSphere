import { Component, effect, input, signal } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { Observable } from 'rxjs';

/** Shows a picture that has to be fetched with the sign-in token, such as an account's profile picture. Fills its container. */
@Component({
  selector: 'app-remote-image',
  imports: [MatIconModule],
  template: `
    @if (url(); as u) { <img [src]="u" [alt]="alt()" /> }
    @else { <span class="ph" aria-hidden="true"><mat-icon>{{ icon() }}</mat-icon></span> }
  `,
  styles: `
    :host { display: block; width: 100%; height: 100%; }
    img { width: 100%; height: 100%; object-fit: cover; display: block; }
    .ph { width: 100%; height: 100%; display: grid; place-items: center; background: #ece9f4; color: #9a93ab; }
  `,
})
export class RemoteImageComponent {
  /** Fetches the picture. Null shows the placeholder. */
  readonly source = input.required<(() => Observable<Blob>) | null>();
  /** Change this to fetch the picture again. */
  readonly version = input<unknown>(null);
  readonly alt = input('');
  readonly icon = input('image');

  protected readonly url = signal<string | null>(null);

  constructor() {
    effect((onCleanup) => {
      const load = this.source();
      this.version();
      let made: string | null = null;
      const sub = load?.().subscribe({ next: (b) => this.url.set((made = URL.createObjectURL(b))), error: () => this.url.set(null) });
      if (!load) this.url.set(null);
      onCleanup(() => {
        sub?.unsubscribe();
        if (made) URL.revokeObjectURL(made);
      });
    });
  }
}
