import { Component, OnInit, inject } from '@angular/core';
import { MatIconModule } from '@angular/material/icon';
import { RouterLink } from '@angular/router';
import { environment } from '../../../environments/environment';
import { Plan } from '../../core/models';
import { PlanStateService, RIGHTS, Right, priceLabel } from '../../core/plan-state.service';

/** One scheduled post in the example week shown in the hero. */
interface ExamplePost {
  title: string;
  time: string;
  on: 'instagram' | 'facebook';
  highlight?: boolean;
}

interface ExampleDay {
  day: string;
  posts: ExamplePost[];
}

interface Feature {
  icon: string;
  title: string;
  text: string;
}

interface Step {
  title: string;
  text: string;
}

interface Question {
  q: string;
  a: string;
}

/** The lines every plan card shows. The wording comes from the shared plan list so it matches the sign-up page. */
const PLAN_LINES = ['posts', 'scheduledPosts', 'stories', 'ai', 'live'];

/**
 * The public home page, shown to signed-out visitors before they sign up or sign in. Everything it says about plans
 * comes from the same plan list the server uses, so the page can never disagree with the real limits.
 */
@Component({
  selector: 'app-landing-page',
  imports: [RouterLink, MatIconModule],
  templateUrl: './landing.page.html',
  styleUrls: ['./landing.page.scss', './landing.sections.scss'],
})
export class LandingPage implements OnInit {
  protected readonly plans = inject(PlanStateService);
  protected readonly appName = environment.appName;
  protected readonly year = new Date().getFullYear();
  protected readonly priceLabel = priceLabel;
  protected readonly planLines: Right[] = PLAN_LINES.map((k) => RIGHTS.find((r) => r.key === k)!).filter(Boolean);

  /** An example week, drawn in the hero. It is labeled as an example on the page. */
  protected readonly week: ExampleDay[] = [
    { day: 'Mon', posts: [{ title: 'Cortado photo', time: '8:30 am', on: 'instagram' }] },
    {
      day: 'Tue',
      posts: [
        { title: 'Autumn menu', time: '9:00 am', on: 'instagram', highlight: true },
        { title: 'Autumn menu', time: '9:00 am', on: 'facebook', highlight: true },
      ],
    },
    { day: 'Wed', posts: [] },
    { day: 'Thu', posts: [{ title: 'Loyalty card', time: '12:00 pm', on: 'facebook' }] },
    { day: 'Fri', posts: [{ title: 'Meet the roaster', time: '5:30 pm', on: 'instagram' }] },
    { day: 'Sat', posts: [{ title: 'Latte art class', time: '9:00 am', on: 'facebook' }] },
    { day: 'Sun', posts: [] },
  ];

  protected readonly features: Feature[] = [
    {
      icon: 'auto_awesome',
      title: 'Ideas and captions written for you',
      text: 'Describe what you want to promote and get ready-to-post captions, hooks, hashtags and a call to action. Edit anything you like.',
    },
    {
      icon: 'visibility',
      title: 'See each post before it goes out',
      text: 'Preview how a post will look on Instagram and on Facebook, with its picture or video, and adjust the wording for each.',
    },
    {
      icon: 'calendar_month',
      title: 'A calendar you can trust',
      text: 'Every draft and scheduled post sits on one calendar, shown in your own time zone, so gaps in the week are easy to spot.',
    },
    {
      icon: 'auto_stories',
      title: 'Stories, slide by slide',
      text: 'Build a story with themes and sticker ideas, and ask for changes in plain words, such as “make it shorter”. Stories are saved as drafts.',
    },
    {
      icon: 'send',
      title: 'Post to Facebook and Instagram',
      text: 'Connect your Facebook Page and Instagram professional account in a few clicks. Nothing is posted until you publish or schedule it.',
    },
  ];

  protected readonly steps: Step[] = [
    { title: 'Say what you’re promoting', text: 'A new menu, a sale, an event, or just a topic. Add a few details about your business and the tone you like.' },
    { title: 'Review and edit', text: 'Pick the ideas you like, tweak the words, add a picture and check the preview for each platform.' },
    { title: 'Schedule or publish', text: 'Choose a day and time, or publish right away. Your calendar keeps track of everything that’s coming up.' },
  ];

  protected readonly questions: Question[] = [
    {
      q: 'Do I need a card to sign up?',
      a: 'No. Creating an account only needs your name, an email address and a password. Billing is in preview, so no plan is charged yet.',
    },
    {
      q: 'Which accounts can I connect?',
      a: 'Facebook Pages, and Instagram professional (business or creator) accounts that are linked to a Facebook Page.',
    },
    {
      q: 'Will SocialSphere post without asking me?',
      a: 'No. A post goes out only when you publish it, or at the time you scheduled it. You can change or remove a scheduled post until then.',
    },
    {
      q: 'Can I try it before connecting anything?',
      a: 'Yes. Every plan lets you write, preview and schedule posts first. On the free Demo plan, publishing is practice only, so nothing is ever posted to your accounts.',
    },
  ];

  ngOnInit(): void {
    this.plans.load();
  }

  /** Moves the page to a section. Honors the visitor's "reduce motion" setting. */
  protected jump(event: Event, id: string): void {
    const target = document.getElementById(id);
    if (!target) return;
    event.preventDefault();
    const calm = typeof matchMedia === 'function' && matchMedia('(prefers-reduced-motion: reduce)').matches;
    target.scrollIntoView({ behavior: calm ? 'auto' : 'smooth', block: 'start' });
    target.setAttribute('tabindex', '-1');
    target.focus({ preventScroll: true });
  }

  protected planLine(r: Right, p: Plan): string {
    return r.text(p.limits);
  }

  protected planLineOn(r: Right, p: Plan): boolean {
    return r.on(p.limits);
  }

  protected buttonLabel(p: Plan): string {
    return p.priceMonthlyUsd === 0 ? 'Start free' : `Start with ${p.name}`;
  }
}
