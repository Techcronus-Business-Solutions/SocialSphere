import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CtaBandComponent } from '../parts/cta-band.component';
import { FaqListComponent } from '../parts/faq-list.component';
import { ShotComponent } from '../parts/shot.component';
import { Qa } from '../site.data';
import { ParallaxDirective, RevealDirective, SpotlightDirective } from '../site.directives';

const KNOW: Qa[] = [
  { group: 'Good to know', q: 'Polls, quizzes and link stickers go on in the Instagram app', a: 'Facebook and Instagram don’t let any app publish story stickers that people can tap. You can plan them here, the rest of the story goes out from here, and you add the sticker in the Instagram app.' },
  { group: 'Good to know', q: 'Instagram captions and bios can’t be changed by an app', a: 'That is Instagram’s rule for every app, not only ours. For a caption, delete the post from here, fix it and publish it again, or change it in the Instagram app. For your bio, write it here with a preview, paste it in Instagram, and we check that it is live.' },
  { group: 'Good to know', q: 'Every Instagram post needs a picture or a video', a: 'Instagram can’t publish a text-only post. The composer checks each picture and fits it to a shape Instagram takes with one click.' },
  { group: 'Good to know', q: 'Messages can be answered for 24 hours', a: 'Facebook and Instagram let apps answer a message within 24 hours of the person’s last one. The Inbox shows how much time is left. After that, you answer in Messenger or Instagram.' },
  { group: 'Good to know', q: 'Statistics can be up to two days behind', a: 'Facebook and Instagram take up to two days to finish counting a day, so the newest days can still change. Facebook also gives daily numbers only for Pages with at least 100 likes.' },
  { group: 'Good to know', q: 'One Page and one Instagram account per login', a: 'Each SocialSphere account connects one Facebook Page and one Instagram professional account. It is built for one business at a time, not for managing several clients or brands from one login.' },
  { group: 'Good to know', q: 'Late posts are left alone', a: 'A post that is more than 12 hours late is left alone and marked on the calendar, so an old post never goes out by surprise. You can reschedule it in a click.' },
];

/** What SocialSphere does with Facebook Pages and Instagram accounts, how to connect them, and what Meta doesn't let any app do. */
@Component({
  selector: 'app-platforms-page',
  imports: [RouterLink, ShotComponent, FaqListComponent, CtaBandComponent, SpotlightDirective, RevealDirective, ParallaxDirective],
  templateUrl: './platforms.page.html',
  styleUrl: './platforms.page.scss',
})
export class PlatformsPage {
  protected readonly know = KNOW;
}
