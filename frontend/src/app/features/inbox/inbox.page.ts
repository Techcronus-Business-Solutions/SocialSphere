import { Component, DestroyRef, computed, inject, signal, viewChild } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ActivatedRoute, Router } from '@angular/router';
import { Observable } from 'rxjs';
import { ApiService, errorMessage } from '../../core/api.service';
import { InboxChannel, InboxComment, InboxComments, InboxConversation, InboxConversations, InboxThread, PLATFORMS, SocialPlatform } from '../../core/models';
import { ToastService } from '../../core/toast.service';
import { TurnOnComponent } from '../../shared/turn-on.component';
import { ZonedDatePipe } from '../../shared/zoned-date.pipe';
import { ReplyBoxComponent } from './reply-box.component';

type Tab = 'comments' | 'messages';
type Show = 'open' | 'all' | 'done';

/** While the page is open and visible, new comments and messages are fetched this often. */
const REFRESH_MS = 90_000;

/**
 * Inbox: the comments and messages of both channels in one list, with the ones that still need an answer first. Everything is
 * read from Facebook and Instagram each time and nothing is kept here except which ones are marked as done.
 */
@Component({
  selector: 'app-inbox-page',
  imports: [MatIconModule, MatProgressSpinnerModule, TurnOnComponent, ReplyBoxComponent, ZonedDatePipe],
  templateUrl: './inbox.page.html',
  styleUrl: './inbox.page.scss',
})
export class InboxPage {
  private readonly api = inject(ApiService);
  private readonly toast = inject(ToastService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  protected readonly platforms = PLATFORMS;
  protected readonly tab = signal<Tab>(this.route.snapshot.queryParamMap.get('tab') === 'messages' ? 'messages' : 'comments');
  protected readonly channel = signal<SocialPlatform | null>(null);
  protected readonly show = signal<Show>('open');

  protected readonly comments = signal<InboxComments | null>(null);
  protected readonly conversations = signal<InboxConversations | null>(null);
  protected readonly loading = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly replying = signal<string | null>(null);
  protected readonly busy = signal<string | null>(null);
  protected readonly deleting = signal<string | null>(null);

  protected readonly thread = signal<InboxThread | null>(null);
  protected readonly openId = signal<string | null>(null);
  protected readonly threadError = signal<string | null>(null);
  private readonly box = viewChild<ReplyBoxComponent>('answerBox');

  constructor() {
    this.load();
    const timer = setInterval(() => { if (document.visibilityState === 'visible' && !this.replying() && !this.busy()) this.load(true); }, REFRESH_MS);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  // ------------------------------------------------------------------ what is shown

  protected readonly channels = computed<InboxChannel[]>(() => (this.tab() === 'comments' ? this.comments()?.channels : this.conversations()?.channels) ?? []);
  protected readonly notReady = computed(() => this.channels().filter((c) => !c.ready));
  protected readonly noneReady = computed(() => this.channels().length > 0 && this.channels().every((c) => !c.ready));

  protected needsAnswer(c: InboxComment): boolean { return !c.answered && !c.done && !c.hidden; }
  protected waiting(v: InboxConversation): boolean { return !v.lastByUs && !v.done; }

  protected readonly openComments = computed(() => (this.comments()?.comments ?? []).filter((c) => this.needsAnswer(c)).length);
  protected readonly openMessages = computed(() => (this.conversations()?.conversations ?? []).filter((v) => this.waiting(v)).length);

  protected readonly shownComments = computed(() =>
    (this.comments()?.comments ?? [])
      .filter((c) => !this.channel() || c.platform === this.channel())
      .filter((c) => (this.show() === 'all' ? true : this.show() === 'open' ? this.needsAnswer(c) : c.done || c.answered)),
  );
  protected readonly shownConversations = computed(() =>
    (this.conversations()?.conversations ?? [])
      .filter((v) => !this.channel() || v.platform === this.channel())
      .filter((v) => (this.show() === 'all' ? true : this.show() === 'open' ? this.waiting(v) : !this.waiting(v))),
  );
  protected readonly current = computed(() => this.conversations()?.conversations.find((v) => v.id === this.openId()) ?? null);
  protected readonly lastFromThem = computed(() => [...(this.thread()?.messages ?? [])].reverse().find((m) => !m.byUs && m.text)?.text ?? '');
  protected readonly hoursLeft = computed(() => {
    const until = this.thread()?.answerUntil;
    return until ? Math.max(1, Math.round((Date.parse(until) - Date.now()) / 3_600_000)) : 0;
  });
  protected canAnswer(p: SocialPlatform): boolean { return !!this.channels().find((c) => c.platform === p)?.canAnswer; }
  protected whyNot(p: SocialPlatform): string { return this.channels().find((c) => c.platform === p)?.why ?? ''; }

  // ------------------------------------------------------------------ loading

  protected setTab(t: Tab): void {
    this.tab.set(t);
    this.replying.set(null);
    void this.router.navigate([], { relativeTo: this.route, queryParams: { tab: t === 'messages' ? 'messages' : null }, replaceUrl: true });
    if (t === 'comments' ? !this.comments() : !this.conversations()) this.load();
  }

  protected load(quiet = false): void {
    if (!quiet) this.loading.set(true);
    this.error.set(null);
    const done = { error: (e: unknown) => { this.loading.set(false); if (!quiet) this.error.set(errorMessage(e)); } };
    if (this.tab() === 'comments') this.api.inboxComments().subscribe({ next: (c) => { this.comments.set(c); this.loading.set(false); }, ...done });
    else
      this.api.inboxConversations().subscribe({
        next: (v) => {
          this.conversations.set(v);
          this.loading.set(false);
          const open = this.current();
          if (open && quiet) this.openThread(open, true);
        },
        ...done,
      });
  }

  // ------------------------------------------------------------------ comments

  private act(c: InboxComment, what: Observable<void>, change: Partial<InboxComment>, said: string | null): void {
    if (this.busy()) return;
    this.busy.set(c.id);
    what.subscribe({
      next: () => {
        this.busy.set(null);
        this.patch(c.id, change);
        if (said) this.toast.show(said, 'success');
      },
      error: (e) => { this.busy.set(null); this.toast.show(errorMessage(e), 'error'); },
    });
  }

  private patch(id: string, change: Partial<InboxComment>): void {
    this.comments.update((x) => (x ? { ...x, comments: x.comments.map((c) => (c.id === id ? { ...c, ...change } : c)) } : x));
  }

  protected reply(c: InboxComment, text: string): void {
    if (this.busy()) return;
    this.busy.set(c.id);
    this.api.replyToComment(c.platform, c.id, text).subscribe({
      next: () => {
        this.busy.set(null);
        this.replying.set(null);
        this.patch(c.id, { answered: true, replies: [...c.replies, { id: 'new-' + Date.now(), text, author: null, at: new Date().toISOString(), byUs: true, hidden: false, canHide: false }] });
        this.toast.show(`Your answer is on ${c.platform}.`, 'success');
      },
      error: (e) => { this.busy.set(null); this.toast.show(errorMessage(e), 'error'); },
    });
  }

  protected hide(c: InboxComment): void {
    this.act(c, this.api.hideComment(c.platform, c.id, !c.hidden), { hidden: !c.hidden }, c.hidden ? 'Everyone can see it again.' : 'Hidden. Only the person who wrote it and their friends still see it.');
  }

  protected like(c: InboxComment): void {
    this.act(c, this.api.likeComment(c.platform, c.id, !c.likedByUs), { likedByUs: !c.likedByUs, likes: Math.max(0, c.likes + (c.likedByUs ? -1 : 1)) }, null);
  }

  protected done(c: InboxComment): void {
    this.act(c, this.api.markDone(c.platform, 'comment', c.id, !c.done), { done: !c.done }, null);
  }

  protected remove(c: InboxComment): void {
    if (this.busy()) return;
    this.busy.set(c.id);
    this.api.deleteComment(c.platform, c.id).subscribe({
      next: () => {
        this.busy.set(null);
        this.deleting.set(null);
        this.comments.update((x) => (x ? { ...x, comments: x.comments.filter((y) => y.id !== c.id) } : x));
        this.toast.show(`Deleted from ${c.platform}.`, 'success');
      },
      error: (e) => { this.busy.set(null); this.deleting.set(null); this.toast.show(errorMessage(e), 'error'); },
    });
  }

  // ------------------------------------------------------------------ messages

  protected openThread(v: InboxConversation, quiet = false): void {
    if (!quiet) { this.thread.set(null); this.threadError.set(null); }
    this.openId.set(v.id);
    this.api.inboxThread(v.platform, v.id).subscribe({
      next: (t) => { if (this.openId() === v.id) { this.thread.set(t); this.toEnd(); } },
      error: (e) => { if (this.openId() === v.id && !quiet) this.threadError.set(errorMessage(e)); },
    });
  }

  protected closeThread(): void {
    this.openId.set(null);
    this.thread.set(null);
  }

  private toEnd(): void {
    setTimeout(() => document.querySelector('.messages')?.scrollTo({ top: 1e6 }));
  }

  protected answer(v: InboxConversation, text: string): void {
    if (this.busy()) return;
    this.busy.set(v.id);
    this.api.answerMessage(v.platform, v.id, text).subscribe({
      next: (t) => {
        this.busy.set(null);
        this.box()?.clear();
        this.thread.set(t);
        this.toEnd();
        this.conversations.update((x) => (x ? { ...x, conversations: x.conversations.map((y) => (y.id === v.id ? { ...y, lastByUs: true, lastText: text, at: new Date().toISOString(), unread: 0 } : y)) } : x));
      },
      error: (e) => { this.busy.set(null); this.toast.show(errorMessage(e), 'error'); },
    });
  }

  protected doneConversation(v: InboxConversation): void {
    if (this.busy()) return;
    this.busy.set(v.id);
    this.api.markDone(v.platform, 'conversation', v.id, !v.done).subscribe({
      next: () => { this.busy.set(null); this.conversations.update((x) => (x ? { ...x, conversations: x.conversations.map((y) => (y.id === v.id ? { ...y, done: !v.done } : y)) } : x)); },
      error: (e) => { this.busy.set(null); this.toast.show(errorMessage(e), 'error'); },
    });
  }

  // ------------------------------------------------------------------ words

  /** "5 min", "3 h", "2 d": short enough for a list. The full date is in the tooltip. */
  protected ago(iso: string): string {
    const min = Math.max(0, Math.round((Date.now() - Date.parse(iso)) / 60_000));
    if (min < 1) return 'now';
    if (min < 60) return `${min} min`;
    if (min < 48 * 60) return `${Math.round(min / 60)} h`;
    return `${Math.round(min / 1440)} d`;
  }

  protected initial(name: string | null): string { return (name?.trim()[0] ?? '?').toUpperCase(); }
}
