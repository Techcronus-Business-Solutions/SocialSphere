import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CtaBandComponent } from '../parts/cta-band.component';
import { FaqListComponent } from '../parts/faq-list.component';
import { ShotComponent } from '../parts/shot.component';
import { Qa } from '../site.data';
import { ParallaxDirective, RevealDirective, SpotlightDirective } from '../site.directives';

const KNOW: Qa[] = [
  { group: 'Good to know', q: 'Stories are planned here, not published', a: 'You can design stories with polls, quizzes, question boxes and sliders, and keep them as drafts. Instagram’s publishing tools can’t create those stickers, so you build the final story in Instagram.' },
  { group: 'Good to know', q: 'Video isn’t posted live yet', a: 'You can add a video to a post and preview it, but posting video live isn’t available yet. A post with a video can’t be published live, so nothing goes out with only its cover picture.' },
  { group: 'Good to know', q: 'Every Instagram post needs a picture', a: 'Instagram can’t publish a text-only post, so a post without a picture can’t be scheduled for Instagram. The composer tells you when the picture needs fixing.' },
  { group: 'Good to know', q: 'Late posts are left alone', a: 'A post that is more than 12 hours late is left alone and marked on the calendar, so an old post never goes out by surprise. You can reschedule it in a click.' },
  { group: 'Good to know', q: 'The analytics pictures use sample data', a: 'The numbers on the Analytics page today are labeled sample data. They show you how the page will look, and they don’t claim to come from a live account.' },
];

/** What SocialSphere does with Facebook Pages and Instagram accounts, how to connect them, and what it can't do yet. */
@Component({
  selector: 'app-platforms-page',
  imports: [RouterLink, ShotComponent, FaqListComponent, CtaBandComponent, SpotlightDirective, RevealDirective, ParallaxDirective],
  templateUrl: './platforms.page.html',
  styleUrl: './platforms.page.scss',
})
export class PlatformsPage {
  protected readonly know = KNOW;
}
