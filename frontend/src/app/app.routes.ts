import { Routes } from '@angular/router';
import { authGuard, guestGuard } from './core/auth.guard';
import { unsavedChangesGuard } from './core/unsaved-changes.guard';
import { ShellComponent } from './layout/shell.component';

export const routes: Routes = [
  {
    // The public site: one frame (menu, footer, dark background) around every public page. Paths that aren't public
    // pages fall through to the routes below.
    path: '',
    loadComponent: () => import('./features/site/site.layout').then((m) => m.SiteLayout),
    children: [
      {
        // Visitors who are already signed in are sent straight to their dashboard (guestGuard).
        path: '',
        pathMatch: 'full',
        title: 'SocialSphere AI · Write, preview and schedule your Facebook and Instagram posts',
        data: { description: 'Type an idea and watch SocialSphere AI write your post, preview it on Facebook and Instagram, and schedule it. Free to start, no card needed.' },
        canActivate: [guestGuard],
        loadComponent: () => import('./features/site/pages/home.page').then((m) => m.HomePage),
      },
      {
        path: 'features',
        title: 'Features · SocialSphere AI',
        data: { description: 'Write once for Instagram and Facebook, publish posts, Reels and stories, answer comments and messages, edit your Page and see what works.' },
        loadComponent: () => import('./features/site/pages/features.page').then((m) => m.FeaturesPage),
      },
      {
        path: 'how-it-works',
        title: 'How it works · SocialSphere AI',
        data: { description: 'Describe the post, make it yours, pick a time and connect your accounts. See how a post goes from a few words to published.' },
        loadComponent: () => import('./features/site/pages/how.page').then((m) => m.HowPage),
      },
      {
        path: 'facebook-instagram',
        title: 'Facebook and Instagram · SocialSphere AI',
        data: { description: 'Connect your Facebook Page and Instagram professional account once, then post, answer people and keep your Page up to date from one place.' },
        loadComponent: () => import('./features/site/pages/platforms.page').then((m) => m.PlatformsPage),
      },
      {
        path: 'pricing',
        title: 'Pricing · SocialSphere AI',
        data: { description: 'Start free. Compare what each SocialSphere AI plan includes. Billing is in preview and no card is needed.' },
        loadComponent: () => import('./features/site/pages/pricing.page').then((m) => m.PricingPage),
      },
      {
        path: 'faq',
        title: 'Questions and answers · SocialSphere AI',
        data: { description: 'Answers about signing up, connecting Facebook and Instagram, the AI writer, plans and how your data is handled.' },
        loadComponent: () => import('./features/site/pages/faq.page').then((m) => m.FaqPage),
      },
      {
        // Public to everyone, signed in or not, so customers and Meta can read it.
        path: 'privacy',
        title: 'Privacy policy · SocialSphere AI',
        data: { description: 'What SocialSphere AI keeps, who gets it (Meta and OpenAI), how long it is kept, and how to delete your information.' },
        loadComponent: () => import('./features/legal/privacy.page').then((m) => m.PrivacyPage),
      },
    ],
  },
  {
    path: 'login',
    title: 'Sign in · SocialSphere AI',
    canActivate: [guestGuard],
    loadComponent: () => import('./features/auth/login.page').then((m) => m.LoginPage),
  },
  {
    path: 'register',
    title: 'Create your account · SocialSphere AI',
    canActivate: [guestGuard],
    loadComponent: () => import('./features/auth/register.page').then((m) => m.RegisterPage),
  },
  {
    path: '',
    component: ShellComponent,
    canActivate: [authGuard],
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
      {
        path: 'dashboard',
        title: 'Dashboard · SocialSphere AI',
        data: { heading: 'Dashboard' },
        loadComponent: () => import('./features/dashboard/dashboard.page').then((m) => m.DashboardPage),
      },
      {
        path: 'studio',
        title: 'AI Content Studio · SocialSphere AI',
        data: { heading: 'AI Content Studio' },
        loadComponent: () => import('./features/studio/studio.page').then((m) => m.StudioPage),
      },
      {
        path: 'studio/story',
        title: 'Story maker · SocialSphere AI',
        data: { heading: 'AI Content Studio' },
        canDeactivate: [unsavedChangesGuard],
        loadComponent: () => import('./features/story/story.page').then((m) => m.StoryPage),
      },
      {
        path: 'studio/story/:id',
        title: 'Edit story · SocialSphere AI',
        data: { heading: 'AI Content Studio' },
        canDeactivate: [unsavedChangesGuard],
        loadComponent: () => import('./features/story/story.page').then((m) => m.StoryPage),
      },
      {
        // Manual studio: the same post composer, opened blank from the studio tabs, for writing a post by hand.
        path: 'studio/manual',
        title: 'Manual post · SocialSphere AI',
        data: { heading: 'AI Content Studio', manual: true },
        canDeactivate: [unsavedChangesGuard],
        loadComponent: () => import('./features/composer/composer.page').then((m) => m.ComposerPage),
      },
      {
        path: 'composer/new',
        title: 'New post · SocialSphere AI',
        data: { heading: 'Post Composer' },
        canDeactivate: [unsavedChangesGuard],
        loadComponent: () => import('./features/composer/composer.page').then((m) => m.ComposerPage),
      },
      {
        path: 'composer/:id',
        title: 'Edit post · SocialSphere AI',
        data: { heading: 'Post Composer' },
        canDeactivate: [unsavedChangesGuard],
        loadComponent: () => import('./features/composer/composer.page').then((m) => m.ComposerPage),
      },
      {
        path: 'calendar',
        title: 'Content Calendar · SocialSphere AI',
        data: { heading: 'Content Calendar' },
        loadComponent: () => import('./features/calendar/calendar.page').then((m) => m.CalendarPage),
      },
      {
        path: 'analytics',
        title: 'Analytics · SocialSphere AI',
        data: { heading: 'Analytics' },
        loadComponent: () => import('./features/analytics/analytics.page').then((m) => m.AnalyticsPage),
      },
      {
        path: 'inbox',
        title: 'Inbox · SocialSphere AI',
        data: { heading: 'Inbox' },
        loadComponent: () => import('./features/inbox/inbox.page').then((m) => m.InboxPage),
      },
      {
        path: 'profiles',
        title: 'Profiles · SocialSphere AI',
        data: { heading: 'Profiles' },
        canDeactivate: [unsavedChangesGuard],
        loadComponent: () => import('./features/profiles/profiles.page').then((m) => m.ProfilesPage),
      },
      // Growth Advisor is switched off for now (planned for a later release). Uncomment to bring the page back; the page
      // itself is in features/advisor/. While this is commented out, /advisor falls through to the dashboard.
      // {
      //   path: 'advisor',
      //   title: 'Growth Advisor · SocialSphere AI',
      //   data: { heading: 'AI Growth Advisor' },
      //   loadComponent: () => import('./features/advisor/advisor.page').then((m) => m.AdvisorPage),
      // },
      {
        path: 'settings/accounts',
        title: 'Social accounts · SocialSphere AI',
        data: { heading: 'Social accounts' },
        loadComponent: () => import('./features/settings/accounts.page').then((m) => m.AccountsPage),
      },
      {
        path: 'settings/plan',
        title: 'Plan & usage · SocialSphere AI',
        data: { heading: 'Plan & usage' },
        loadComponent: () => import('./features/settings/plan.page').then((m) => m.PlanPage),
      },
      {
        path: 'publish-log',
        title: 'Publish log · SocialSphere AI',
        data: { heading: 'Publish log' },
        loadComponent: () => import('./features/publish-log/history.page').then((m) => m.HistoryPage),
      },
      // Old addresses from the first version.
      { path: 'create', redirectTo: 'studio' },
      { path: 'accounts', redirectTo: 'settings/accounts' },
      { path: 'history', redirectTo: 'publish-log' },
    ],
  },
  { path: '**', redirectTo: 'dashboard' },
];
