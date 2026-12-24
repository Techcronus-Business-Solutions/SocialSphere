import { Injectable, inject } from '@angular/core';
import { AccountStateService } from './account-state.service';
import { ContentSource, ScheduleInput, SocialPlatform } from './models';
import { localInputs, safeZone } from './time';

/**
 * Whose words a post or story holds, which decides whether it may go to a real account. "own" (the person's, or the AI's) may.
 * "unread" came from the sample writer, so somebody has to say they have read it first. "sample" is one of the sample posts or
 * stories of a new workspace: those are never sent.
 */
export type Words = 'own' | 'unread' | 'sample';

export const wordsOf = (x: { source: ContentSource; isSample: boolean }): Words =>
  x.isSample || x.source === 'Seed' ? 'sample' : x.source === 'DemoFallback' ? 'unread' : 'own';

/**
 * Whether "I've read this, post it live" was said before about the sample writer's text in these. The two versions of a post can
 * hold different words, so only a yes for each of them counts.
 */
export function saidBefore(items: readonly ({ source: ContentSource; isSample: boolean; liveConfirmed: boolean } | null)[]): boolean {
  const unread = items.filter((x) => x !== null && wordsOf(x) === 'unread');
  return unread.length > 0 && unread.every((x) => x!.liveConfirmed);
}

/** One channel something is meant for, and whose words go there. (The two versions of a post can differ.) */
export interface Target {
  platform: SocialPlatform;
  words: Words;
}

export interface Outcome {
  /** "I've read this, post it live" matters here: there is text from the sample writer for an account that posts live. */
  asks: boolean;
  /** And nobody has said it yet. */
  waiting: boolean;
  /** The channels it really goes to. */
  live: SocialPlatform[];
  /** Those channels by name: "your real Facebook Page “Sunrise Cafe”". Null when there are none. */
  names: string | null;
  /** What is only practised, and why. Null when everything goes live. */
  practice: { title: string; text: string } | null;
}

/** "I've read it, post it live" for something that is scheduled already: the same time, now for real. */
export function sameTimeConfirmed(x: { scheduledAtUtc: string | null; scheduledTimeZone: string | null }): ScheduleInput {
  const zone = safeZone(x.scheduledTimeZone);
  const at = localInputs(x.scheduledAtUtc!, zone);
  return { scheduledLocal: `${at.date}T${at.time}`, timeZone: zone, confirmDemoText: true };
}

/**
 * Says beforehand where something will really go and what is only practice. The server makes the real decision (connected account,
 * plan, whose words); this repeats its rules, so nobody finds out afterwards. Reads signals, so it can be used in computed values.
 */
@Injectable({ providedIn: 'root' })
export class LiveOutcomeService {
  private readonly accounts = inject(AccountStateService);

  of(targets: readonly Target[], confirmed: boolean, what: 'post' | 'story' = 'post'): Outcome {
    const open = targets.filter((t) => this.accounts.isLive(t.platform));
    const live = open.filter((t) => t.words === 'own' || (t.words === 'unread' && confirmed)).map((t) => t.platform);
    const rest = targets.filter((t) => !live.includes(t.platform));
    const asks = open.some((t) => t.words === 'unread');
    return {
      asks,
      waiting: asks && !confirmed,
      live,
      names: live.length ? live.map((p) => `your real ${p === 'Facebook' ? 'Facebook Page' : 'Instagram account'} “${this.nameOf(p)}”`).join(' and ') : null,
      practice: rest.length
        ? { title: `Practice only for ${rest.map((t) => t.platform).join(' and ')}. Nothing will be posted there.`, text: [...new Set(rest.map((t) => this.why(t, what)))].join(' ') }
        : null,
    };
  }

  /** On an account that posts live, but held back because of whose words it holds. */
  heldBack(targets: readonly Target[], confirmed: boolean): boolean {
    return targets.some((t) => this.accounts.isLive(t.platform) && (t.words === 'sample' || (t.words === 'unread' && !confirmed)));
  }

  private nameOf(p: SocialPlatform): string {
    const a = this.accounts.accounts().find((x) => x.platform === p);
    return a?.displayName || a?.remoteName || p;
  }

  private why(t: Target, what: 'post' | 'story'): string {
    const a = this.accounts.accounts().find((x) => x.platform === t.platform);
    if (!a?.configured) return `${t.platform} isn’t connected yet. Connect it under Social accounts to post for real.`;
    if (a.publishMode !== 'Live') return a.notices.length ? a.notices.join(' ') : `Your ${t.platform} account is in practice mode.`;
    if (t.words === 'unread') return `This ${what === 'story' ? 'story' : 'text'} came from our sample writer.`;
    return what === 'story'
      ? 'This is one of the sample stories, so it’s never sent to a real account. Duplicate it to make it your own.'
      : 'This is one of the sample posts, so it’s never sent to a real account. Change its text or duplicate it to make it your own.';
  }
}
