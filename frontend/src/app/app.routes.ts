import { Routes } from '@angular/router';
import { authGuard, guestGuard } from './core/auth.guard';
import { unsavedChangesGuard } from './core/unsaved-changes.guard';
import { ShellComponent } from './layout/shell.component';

export const routes: Routes = [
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
