import { Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { firstValueFrom } from 'rxjs';
import { ApiService, errorMessage } from '../../core/api.service';
import { FacebookProfile, PageField } from '../../core/models';
import { MAX_PICTURE_BYTES, preparePicture } from '../../core/picture-fit';
import { ToastService } from '../../core/toast.service';
import { asJpegFile } from '../../core/video-frame';
import { EditedPicture, PictureEditorComponent } from '../../shared/picture-editor.component';
import { RemoteImageComponent } from '../../shared/remote-image.component';
import { TurnOnComponent } from '../../shared/turn-on.component';
import { ZonedDatePipe } from '../../shared/zoned-date.pipe';
import { DAYS, HoursEditorComponent, readHours } from './hours-editor.component';
import { TextIdeasComponent } from './text-ideas.component';

interface Address { street: string; city: string; zip: string; country: string }

const GROUPS: { key: string; title: string; icon: string }[] = [
  { key: 'about', title: 'About', icon: 'storefront' },
  { key: 'contact', title: 'Contact', icon: 'call' },
  { key: 'hours', title: 'Opening hours', icon: 'schedule' },
];

const SETTING_GROUPS: { key: string; title: string }[] = [
  { key: 'people', title: 'What people can do' },
  { key: 'safety', title: 'Keeping it clean' },
  { key: 'visibility', title: 'Who sees your Page' },
];

/**
 * The connected Facebook Page: its texts, contact details, opening hours, pictures and settings, edited here and saved to
 * Facebook. A preview shows how visitors see it while typing. Every change is kept in a history and can be undone.
 */
@Component({
  selector: 'app-facebook-profile',
  imports: [MatIconModule, MatProgressSpinnerModule, RemoteImageComponent, TurnOnComponent, HoursEditorComponent, TextIdeasComponent, PictureEditorComponent, ZonedDatePipe],
  templateUrl: './facebook-profile.component.html',
  styleUrl: './profiles.scss',
})
export class FacebookProfileComponent {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);

  protected readonly groups = GROUPS;
  protected readonly settingGroups = SETTING_GROUPS;
  protected readonly profile = signal<FacebookProfile | null>(null);
  protected readonly loading = signal(true);
  protected readonly loadError = signal<string | null>(null);
  protected readonly saving = signal(false);
  /** What was typed but not saved yet, by field. */
  private readonly draft = signal<Record<string, string>>({});
  protected readonly failed = signal<Record<string, string>>({});
  /** The setting being changed, and one that asks for a yes first. */
  protected readonly busySetting = signal<string | null>(null);
  protected readonly asking = signal<{ field: PageField; value: string } | null>(null);
  protected readonly undoing = signal<string | null>(null);
  protected readonly showMore = signal(false);
  protected readonly showHistory = signal(false);

  protected readonly pictureVersion = signal(0);
  protected readonly loadPicture = () => this.api.profileImage('Facebook', 'picture');
  protected readonly loadCover = () => this.api.profileImage('Facebook', 'cover');
  protected readonly changing = signal<'picture' | 'cover' | null>(null);
  protected readonly editing = signal<{ kind: 'picture' | 'cover'; file: Blob } | null>(null);
  private readonly chooser = viewChild<ElementRef<HTMLInputElement>>('chooser');
  private choosing: 'picture' | 'cover' = 'picture';

  protected readonly changedKeys = computed(() => {
    const d = this.draft();
    return (this.profile()?.fields ?? []).filter((f) => f.key in d && d[f.key] !== f.value).map((f) => f.key);
  });
  protected readonly more = computed(() => this.fieldsOf('more'));

  constructor() {
    this.load();
  }

  hasChanges(): boolean {
    return this.changedKeys().length > 0;
  }

  protected load(): void {
    this.loading.set(true);
    this.loadError.set(null);
    this.api.facebookProfile().subscribe({
      next: (p) => { this.profile.set(p); this.loading.set(false); },
      error: (e) => { this.loadError.set(errorMessage(e)); this.loading.set(false); },
    });
  }

  // ------------------------------------------------------------------ fields

  protected fieldsOf(group: string): PageField[] {
    return (this.profile()?.fields ?? []).filter((f) => f.group === group);
  }

  protected settingsOf(group: string): PageField[] {
    return (this.profile()?.settings ?? []).filter((f) => f.group === group);
  }

  protected value(key: string): string {
    return this.draft()[key] ?? this.profile()?.fields.find((f) => f.key === key)?.value ?? '';
  }

  protected set(key: string, value: string): void {
    this.draft.update((d) => ({ ...d, [key]: value }));
    if (this.failed()[key]) this.failed.update(({ [key]: _, ...rest }) => rest);
  }

  protected address(): Address {
    try {
      return { street: '', city: '', zip: '', country: '', ...(JSON.parse(this.value('location')) as Partial<Address>) };
    } catch {
      return { street: '', city: '', zip: '', country: '' };
    }
  }

  protected setAddress(part: keyof Address, value: string): void {
    const a = { ...this.address(), [part]: value };
    this.set('location', a.street || a.city || a.zip || a.country ? JSON.stringify(a) : '');
  }

  protected labels(keys: string[]): string {
    return keys.map((k) => this.profile()!.fields.find((f) => f.key === k)?.label ?? k).join(', ');
  }

  protected discard(): void {
    this.draft.set({});
    this.failed.set({});
  }

  protected save(): void {
    const keys = this.changedKeys();
    if (!keys.length || this.saving()) return;
    this.saving.set(true);
    this.failed.set({});
    this.api.saveFacebookProfile(Object.fromEntries(keys.map((k) => [k, this.value(k)]))).subscribe({
      next: (r) => {
        this.saving.set(false);
        this.profile.set(r.profile);
        this.failed.set(r.failed);
        // Keep what Facebook refused, so it can be put right instead of typed again.
        this.draft.update((d) => Object.fromEntries(Object.entries(d).filter(([k]) => k in r.failed)));
        const bad = Object.keys(r.failed).length;
        if (bad === 0) this.toast.show(r.saved.length === 1 ? 'Saved on your Facebook Page.' : `${r.saved.length} changes saved on your Facebook Page.`, 'success');
        else this.toast.show(`${r.saved.length ? `${r.saved.length} saved. ` : ''}${this.labels(Object.keys(r.failed))} couldn’t be saved. See the note next to it.`, 'warn');
      },
      error: (e) => {
        this.saving.set(false);
        this.toast.show(errorMessage(e), 'error');
      },
    });
  }

  // ------------------------------------------------------------------ settings

  protected change(field: PageField, value: string): void {
    if (this.busySetting() || value === field.value) return;
    if (field.warn && !(field.key === 'IS_PUBLISHED' && value === 'true') && !(field.key === 'AGE_RESTRICTIONS' && value === 'Public')) {
      this.asking.set({ field, value });
      return;
    }
    this.apply(field, value);
  }

  protected apply(field: PageField, value: string): void {
    this.asking.set(null);
    this.busySetting.set(field.key);
    this.api.saveFacebookSetting(field.key, value).subscribe({
      next: (p) => {
        this.busySetting.set(null);
        this.profile.set(p);
        this.toast.show(`${field.label}: saved.`, 'success');
      },
      error: (e) => {
        this.busySetting.set(null);
        this.profile.update((p) => (p ? { ...p, settings: [...p.settings] } : p));
        this.toast.show(errorMessage(e), 'error');
      },
    });
  }

  // ------------------------------------------------------------------ pictures

  protected choose(kind: 'picture' | 'cover'): void {
    this.choosing = kind;
    this.chooser()?.nativeElement.click();
  }

  protected chosen(): void {
    const el = this.chooser()!.nativeElement;
    const file = el.files?.[0];
    el.value = '';
    if (!file) return;
    if (this.choosing === 'picture') this.editing.set({ kind: 'picture', file });
    else void this.upload('cover', file);
  }

  protected edited(result: EditedPicture): void {
    void this.upload(this.editing()!.kind, asJpegFile(result.blob, 'picture'));
  }

  private async upload(kind: 'picture' | 'cover', file: File): Promise<void> {
    this.changing.set(kind);
    try {
      const ready = file.size > MAX_PICTURE_BYTES || !/^image\/(jpeg|png)$/.test(file.type) ? (await preparePicture(file, true)).file : file;
      const m = await firstValueFrom(this.api.uploadImage(ready));
      this.profile.set(await firstValueFrom(this.api.setFacebookPicture(kind, m.name)));
      this.pictureVersion.update((v) => v + 1);
      this.toast.show(kind === 'picture' ? 'Your Page has a new profile picture.' : 'Your Page has a new cover photo.', 'success');
    } catch (e) {
      this.toast.show(e instanceof Error && !('status' in e) ? e.message : errorMessage(e), 'error');
    } finally {
      this.changing.set(null);
    }
  }

  // ------------------------------------------------------------------ history

  protected undo(id: string): void {
    if (this.undoing()) return;
    this.undoing.set(id);
    this.api.undoProfileChange(id).subscribe({
      next: (p) => {
        this.undoing.set(null);
        this.profile.set(p);
        this.pictureVersion.update((v) => v + 1);
        this.toast.show('Put back the way it was.', 'success');
      },
      error: (e) => {
        this.undoing.set(null);
        this.toast.show(errorMessage(e), 'error');
      },
    });
  }

  protected shown(field: string, value: string | null): string {
    if (value === null || value === '') return 'empty';
    if (value === 'true') return 'on';
    if (value === 'false') return 'off';
    if (field === 'hours') return this.hoursText(value);
    if (field === 'location') { try { const a = JSON.parse(value) as Address; return [a.street, a.city, a.zip, a.country].filter(Boolean).join(', '); } catch { return value; } }
    const choice = [...(this.profile()?.fields ?? []), ...(this.profile()?.settings ?? [])].find((f) => f.key === field || 'setting:' + f.key === field)?.choices?.find((c) => c.value === value)?.label;
    const text = choice ?? value;
    return `“${text.length > 80 ? text.slice(0, 77).trimEnd() + '…' : text}”`;
  }

  // ------------------------------------------------------------------ preview

  private hoursText(value: string): string {
    const h = readHours(value);
    if (h.always) return 'open 24 hours';
    const open = DAYS.filter((d) => h.days[d.key]?.length);
    return open.length ? `${open.length} days a week` : 'no hours';
  }

  /** "Open today 08:00 to 18:00" the way a visitor sees it. */
  protected readonly today = computed(() => {
    const value = this.value('hours');
    if (!value) return null;
    const h = readHours(value);
    if (h.always) return 'Always open';
    const day = DAYS[(new Date().getDay() + 6) % 7];
    const spans = h.days[day.key];
    return spans?.length ? `Open today ${spans.map((s) => `${s[0]} to ${s[1]}`).join(' and ')}` : 'Closed today';
  });

  protected readonly addressText = computed(() => {
    const a = this.address();
    return [a.street, a.city, a.zip, a.country].filter(Boolean).join(', ');
  });
}
