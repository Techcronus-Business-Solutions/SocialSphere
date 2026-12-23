import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API_BASE_URL } from './api-config';
import {
  AccountStatus,
  AdvisorResult,
  Analytics,
  AnalyticsDays,
  AuthOptions,
  CalendarWindow,
  Campaign,
  CampaignInput,
  Dashboard,
  FacebookLoginStart,
  FacebookPages,
  LoginResponse,
  MediaTicket,
  MediaUpload,
  Post,
  PostInput,
  PostPublishResult,
  PostStatus,
  Plan,
  PlanStatus,
  PlanTier,
  PublishRequest,
  PublishResult,
  RegisterRequest,
  SaveAccountRequest,
  ScheduleInput,
  SocialPlatform,
  Story,
  StoryGenerateRequest,
  StoryInput,
  StoryRefineRequest,
  StoryRefineResult,
  StoryResult,
  StorySummary,
  StudioBrief,
  StudioResult,
  StudioStatus,
  StudioVariationRequest,
  SystemStatus,
  User,
} from './models';

/** All calls go to the .NET backend at API_BASE_URL. No Meta URLs, IDs or secrets live here. */
@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);
  private readonly base = inject(API_BASE_URL);

  getAccounts(): Observable<AccountStatus[]> {
    return this.http.get<AccountStatus[]>(`${this.base}/accounts`);
  }

  saveAccount(platform: SocialPlatform, body: SaveAccountRequest): Observable<AccountStatus> {
    return this.http.put<AccountStatus>(`${this.base}/accounts/${platform}`, body);
  }

  verifyAccount(platform: SocialPlatform): Observable<AccountStatus> {
    return this.http.post<AccountStatus>(`${this.base}/accounts/${platform}/verify`, {});
  }

  /** "Connect with Facebook / Instagram" step 1: asks the server for the Facebook address to open (it holds the one-time state). */
  startFacebookLogin(platform: SocialPlatform = 'Facebook'): Observable<FacebookLoginStart> {
    return this.http.post<FacebookLoginStart>(`${this.base}/accounts/facebook/connect/start`, {}, { params: { platform } });
  }

  /** The Pages Facebook offered once the person approved (names and IDs only). */
  facebookLoginPages(session: string): Observable<FacebookPages> {
    return this.http.get<FacebookPages>(`${this.base}/accounts/facebook/connect/session/${encodeURIComponent(session)}`);
  }

  /** Connects the chosen Page. The server already holds the tokens; the browser only names the Page. */
  selectFacebookPage(session: string, pageId: string): Observable<AccountStatus> {
    return this.http.post<AccountStatus>(`${this.base}/accounts/facebook/connect/session/${encodeURIComponent(session)}/select`, { pageId });
  }

  removeAccount(platform: SocialPlatform): Observable<AccountStatus> {
    return this.http.delete<AccountStatus>(`${this.base}/accounts/${platform}`);
  }

  publish(body: PublishRequest): Observable<PublishResult> {
    return this.http.post<PublishResult>(`${this.base}/publish`, body);
  }

  /** Sends one clearly labeled test post to the account (Facebook only). Live only when the account is live. */
  testPost(platform: SocialPlatform): Observable<PublishResult> {
    return this.http.post<PublishResult>(`${this.base}/accounts/${platform}/test-post`, {});
  }

  /**
   * Publishes a saved post now. The server decides whether that is live or simulated. `confirmDemoText` is the person's
   * "I've read this text, post it live" for text written by the built-in demo writer (the server ignores it otherwise).
   */
  publishPost(id: string, confirmDemoText = false): Observable<PostPublishResult> {
    return this.http.post<PostPublishResult>(`${this.base}/posts/${id}/publish`, { confirmDemoText });
  }

  history(): Observable<PublishResult[]> {
    return this.http.get<PublishResult[]>(`${this.base}/publish/history`);
  }

  system(): Observable<SystemStatus> {
    return this.http.get<SystemStatus>(`${this.base}/system/status`);
  }

  // ---------- sign-in ----------
  authOptions(): Observable<AuthOptions> {
    return this.http.get<AuthOptions>(`${this.base}/auth/options`);
  }

  login(email: string, password: string): Observable<LoginResponse> {
    return this.http.post<LoginResponse>(`${this.base}/auth/login`, { email, password });
  }

  demoLogin(): Observable<LoginResponse> {
    return this.http.post<LoginResponse>(`${this.base}/auth/demo`, {});
  }

  me(): Observable<User> {
    return this.http.get<User>(`${this.base}/auth/me`);
  }

  // ---------- AI Content Studio ----------
  studioStatus(): Observable<StudioStatus> {
    return this.http.get<StudioStatus>(`${this.base}/studio/status`);
  }

  studioGenerate(body: StudioBrief): Observable<StudioResult> {
    return this.http.post<StudioResult>(`${this.base}/studio/generate`, body);
  }

  studioVariations(body: StudioVariationRequest): Observable<StudioResult> {
    return this.http.post<StudioResult>(`${this.base}/studio/variations`, body);
  }

  // ---------- stories ----------
  stories(): Observable<StorySummary[]> {
    return this.http.get<StorySummary[]>(`${this.base}/stories`);
  }

  story(id: string): Observable<Story> {
    return this.http.get<Story>(`${this.base}/stories/${id}`);
  }

  createStory(body: StoryInput): Observable<Story> {
    return this.http.post<Story>(`${this.base}/stories`, body);
  }

  updateStory(id: string, body: StoryInput): Observable<Story> {
    return this.http.put<Story>(`${this.base}/stories/${id}`, body);
  }

  deleteStory(id: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/stories/${id}`);
  }

  duplicateStory(id: string): Observable<Story> {
    return this.http.post<Story>(`${this.base}/stories/${id}/duplicate`, {});
  }

  storyGenerate(body: StoryGenerateRequest): Observable<StoryResult> {
    return this.http.post<StoryResult>(`${this.base}/studio/story/generate`, body);
  }

  storyRefine(body: StoryRefineRequest): Observable<StoryRefineResult> {
    return this.http.post<StoryRefineResult>(`${this.base}/studio/story/refine`, body);
  }

  // ---------- campaigns ----------
  campaigns(): Observable<Campaign[]> {
    return this.http.get<Campaign[]>(`${this.base}/campaigns`);
  }

  createCampaign(body: CampaignInput): Observable<Campaign> {
    return this.http.post<Campaign>(`${this.base}/campaigns`, body);
  }

  updateCampaign(id: string, body: CampaignInput): Observable<Campaign> {
    return this.http.put<Campaign>(`${this.base}/campaigns/${id}`, body);
  }

  deleteCampaign(id: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/campaigns/${id}`);
  }

  // ---------- posts ----------
  posts(filter: { status?: PostStatus; campaignId?: string; platform?: SocialPlatform } = {}): Observable<Post[]> {
    const params = Object.entries(filter).filter(([, v]) => !!v).map(([k, v]) => `${k}=${encodeURIComponent(v as string)}`).join('&');
    return this.http.get<Post[]>(`${this.base}/posts${params ? '?' + params : ''}`);
  }

  post(id: string): Observable<Post> {
    return this.http.get<Post>(`${this.base}/posts/${id}`);
  }

  createPost(body: PostInput): Observable<Post> {
    return this.http.post<Post>(`${this.base}/posts`, body);
  }

  updatePost(id: string, body: PostInput): Observable<Post> {
    return this.http.put<Post>(`${this.base}/posts/${id}`, body);
  }

  deletePost(id: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/posts/${id}`);
  }

  duplicatePost(id: string): Observable<Post> {
    return this.http.post<Post>(`${this.base}/posts/${id}/duplicate`, {});
  }

  schedulePost(id: string, body: ScheduleInput): Observable<Post> {
    return this.http.post<Post>(`${this.base}/posts/${id}/schedule`, body);
  }

  unschedulePost(id: string): Observable<Post> {
    return this.http.post<Post>(`${this.base}/posts/${id}/unschedule`, {});
  }

  /** Scheduled and published posts on the days `from` to `to` (yyyy-MM-dd) as they fall in `timeZone`, plus undated drafts. */
  calendar(from: string, to: string, timeZone: string): Observable<CalendarWindow> {
    return this.http.get<CalendarWindow>(`${this.base}/posts/calendar`, { params: { from, to, timeZone } });
  }

  // ---------- images ----------
  uploadImage(file: File): Observable<MediaUpload> {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.http.post<MediaUpload>(`${this.base}/media`, form);
  }

  /** Videos are sent to their own address, which streams them to disk and checks them (MP4 or MOV). */
  uploadVideo(file: File): Observable<MediaUpload> {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.http.post<MediaUpload>(`${this.base}/media/video`, form);
  }

  /** A short-lived playback address for one of the user's videos. A <video> can't send the sign-in token, so this carries it instead. */
  videoTicket(name: string): Observable<MediaTicket> {
    return this.http.post<MediaTicket>(`${this.base}/media/${encodeURIComponent(name)}/ticket`, {});
  }

  /** The image bytes. Images need the sign-in token, so they are fetched here and shown from an object URL. */
  imageBlob(name: string): Observable<Blob> {
    return this.http.get(`${this.base}/media/${encodeURIComponent(name)}`, { responseType: 'blob' });
  }

  /** Deletes an uploaded picture or video the user no longer needs (refused if a post or story still uses it). */
  deleteImage(name: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/media/${encodeURIComponent(name)}`);
  }

  // ---------- analytics and growth advisor ----------
  analytics(days: AnalyticsDays, platform: SocialPlatform | null): Observable<Analytics> {
    const params: Record<string, string> = { days: String(days) };
    if (platform) params['platform'] = platform;
    return this.http.get<Analytics>(`${this.base}/analytics`, { params });
  }

  advisorGenerate(days: 14 | 30): Observable<AdvisorResult> {
    return this.http.post<AdvisorResult>(`${this.base}/advisor/generate`, { days });
  }

  // ---------- sign-up and plans ----------
  register(body: RegisterRequest): Observable<LoginResponse> {
    return this.http.post<LoginResponse>(`${this.base}/auth/register`, body);
  }

  plans(): Observable<Plan[]> {
    return this.http.get<Plan[]>(`${this.base}/plans`);
  }

  myPlan(): Observable<PlanStatus> {
    return this.http.get<PlanStatus>(`${this.base}/plan`);
  }

  changePlan(plan: PlanTier, acknowledgeSimulatedBilling: boolean): Observable<PlanStatus> {
    return this.http.put<PlanStatus>(`${this.base}/plan`, { plan, acknowledgeSimulatedBilling });
  }

  // ---------- dashboard and demo tools ----------
  dashboard(): Observable<Dashboard> {
    return this.http.get<Dashboard>(`${this.base}/dashboard`);
  }

  resetDemoData(): Observable<void> {
    return this.http.post<void>(`${this.base}/demo/reset`, {});
  }
}

/** True when the server refused because the user's plan has no room (the message already says what to do). */
export function isPlanLimit(err: unknown): boolean {
  return err instanceof HttpErrorResponse && err.status === 403 && err.error?.code === 'plan_limit';
}

/** What to say for a failed request when the server gave no sentence of its own. No status codes, no jargon. */
function friendlyForStatus(status: number): string {
  if (status === 0) return 'We can’t reach SocialSphere right now. Check your internet connection and try again.';
  if (status === 401) return 'Your session has ended. Please sign in again.';
  if (status === 403) return 'Your account doesn’t have access to that.';
  if (status === 404) return 'We couldn’t find that. It may have been removed.';
  if (status === 413) return 'That file is too large to upload.';
  if (status === 415) return 'That type of file isn’t supported.';
  if (status === 429) return 'You’re doing that a little too fast. Wait a moment and try again.';
  if (status >= 500) return 'Something went wrong on our side. Please try again in a moment.';
  return 'Something went wrong. Please try again.';
}

/** The stock titles a web server uses when nobody wrote a message. They mean nothing to a customer, so they are replaced. */
const STOCK_TITLES = new Set([
  'bad request', 'unauthorized', 'forbidden', 'not found', 'method not allowed', 'not acceptable', 'conflict', 'gone',
  'unsupported media type', 'unprocessable entity', 'too many requests', 'internal server error', 'not implemented',
  'bad gateway', 'service unavailable', 'gateway timeout', 'request entity too large', 'payload too large',
  'an error occurred while processing your request.', 'one or more validation errors occurred.',
]);

/** Turns HttpErrorResponse / ProblemDetails into one friendly sentence a customer can act on. */
export function errorMessage(err: unknown): string {
  if (err instanceof HttpErrorResponse) {
    const body = err.error;
    if (body?.errors) return Object.values(body.errors as Record<string, string[]>).flat().join(' ');
    const title = typeof body?.title === 'string' ? body.title.trim() : '';
    if (err.status < 500 && err.status !== 0 && title && !STOCK_TITLES.has(title.toLowerCase())) return title;
    return friendlyForStatus(err.status);
  }
  return 'Something went wrong. Please try again.';
}
