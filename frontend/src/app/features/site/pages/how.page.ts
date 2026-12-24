import { Component } from '@angular/core';
import { CtaBandComponent } from '../parts/cta-band.component';
import { ShotComponent } from '../parts/shot.component';
import { ParallaxDirective, ProgressDirective, RevealDirective, SpotlightDirective } from '../site.directives';

interface How {
  title: string;
  text: string;
  points: string[];
  shot: string;
}

const HOW: How[] = [
  {
    title: 'Describe the post',
    text: 'Tell the AI Studio what you are promoting, who it is for and the tone you like. It suggests up to four ideas, each with a hook, a caption, a call to action and hashtags.',
    points: ['Save a brief as a campaign and reuse it next time.', 'Ask for more like one idea, a shorter version or a different tone.'],
    shot: 'studio',
  },
  {
    title: 'Make it yours',
    text: 'Open the idea you like in the composer. Change the words, add pictures or a video, choose Instagram, Facebook or both, and watch the previews update as you type.',
    points: ['Character and hashtag counts for each platform.', 'A picture in a shape Instagram won’t take is fitted with one click.'],
    shot: 'composer',
  },
  {
    title: 'Pick a time',
    text: 'Schedule the post for a day and time in your own time zone. Every draft and scheduled post shows on one calendar, so the gaps in your week are easy to see.',
    points: ['Month, week and list views. Drag a post to another day to move it.', 'Reschedule, unschedule or duplicate a post any time before it goes out.'],
    shot: 'calendar',
  },
  {
    title: 'Connect and go live',
    text: 'Link your Facebook Page and Instagram account in Meta’s own window. On the Enterprise and Organization plans, SocialSphere then publishes your scheduled posts for you.',
    points: ['You approve in Meta’s window, so your password never reaches us.', 'Disconnect from the Accounts page whenever you like.'],
    shot: 'accounts',
  },
  {
    title: 'Answer people and see what worked',
    text: 'Comments and messages from both channels come together in the Inbox, and Analytics shows your real numbers: who you reached, your best posts and the times of day that work for you.',
    points: ['Suggested answers when you want them. Nothing is sent until you press Send.', 'You turn on comments, messages and statistics yourself, one by one.'],
    shot: 'inbox',
  },
];

const CHAIN = [
  { icon: 'event', title: 'Scheduled', text: 'Your post waits on the calendar. You can still edit it or take it off the schedule.' },
  { icon: 'schedule', title: 'The time arrives', text: 'SocialSphere checks the schedule every 30 seconds and sends the posts that are due.' },
  { icon: 'task_alt', title: 'Published, or explained', text: 'The post goes out and its link is saved. If something stops it, you get a plain reason.' },
  { icon: 'history', title: 'Saved in your log', text: 'Every attempt is kept in your publish log. A post more than 12 hours late is left alone and marked, so you can reschedule it.' },
];

/** The path of one post, from a few words to the comments under it, step by step. */
@Component({
  selector: 'app-how-page',
  imports: [ShotComponent, CtaBandComponent, SpotlightDirective, RevealDirective, ParallaxDirective, ProgressDirective],
  templateUrl: './how.page.html',
  styleUrl: './how.page.scss',
})
export class HowPage {
  protected readonly steps = HOW;
  protected readonly chain = CHAIN;
}
