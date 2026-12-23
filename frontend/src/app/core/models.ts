// Mirrors the backend DTOs. Note there is no token field anywhere: the API never returns secrets.

export type SocialPlatform = 'Instagram' | 'Facebook';
export type VerificationState = 'NotVerified' | 'Verified' | 'Failed';
export type PublishMode = 'Demo' | 'Simulated' | 'Live';

export const PLATFORMS: SocialPlatform[] = ['Instagram', 'Facebook'];

export interface AccountStatus {
  platform: SocialPlatform;
  configured: boolean;
  displayName: string | null;
  accountId: string | null;
  hasAccessToken: boolean;
  tokenUpdatedAt: string | null;
  verification: VerificationState;
  verifiedAt: string | null;
  remoteName: string | null;
  requiredPermissions: string[];
  grantedPermissions: string[];
  missingPermissions: string[];
  permissionsConfirmed: boolean;
  publishMode: PublishMode;
  notices: string[];
}

/** "Connect with Facebook": the Facebook address to open. */
export interface FacebookLoginStart {
  url: string;
}

/** A Page Facebook offered for a login: name and ID only, never a token. For Instagram it is the Page's linked Instagram account. */
export interface FacebookPageChoice {
  id: string;
  name: string;
  /** Instagram logins only: the @username (without the @) of the Instagram account linked to this Page. */
  instagramUsername?: string;
}

export interface FacebookPages {
  pages: FacebookPageChoice[];
}

/** Sent to the backend once; the token is write-only and is never read back. */
export interface SaveAccountRequest {
  displayName: string;
  accountId: string;
  accessToken?: string;
}

export type Tone = 'friendly' | 'professional' | 'playful' | 'urgent';

export const TONES: { value: Tone; label: string }[] = [
  { value: 'friendly', label: 'Friendly' },
  { value: 'professional', label: 'Professional' },
  { value: 'playful', label: 'Playful' },
  { value: 'urgent', label: 'Urgent / limited-time' },
];

// ---------- AI Content Studio ----------

/** Who wrote a piece of text. "DemoFallback" is the built-in writer, always labeled as demo content. */
export type ContentSource = 'Manual' | 'OpenAI' | 'DemoFallback' | 'Seed';
export type PostStatus = 'Draft' | 'Scheduled' | 'PublishedSimulated' | 'Published';
export type VariationStyle = 'different' | 'shorter' | 'friendly' | 'professional' | 'playful' | 'urgent';

export interface StudioStatus {
  aiConfigured: boolean;
  model: string | null;
  providerLabel: string;
}

export interface StudioBrief {
  topic: string;
  audience: string;
  platform: SocialPlatform;
  tone: Tone;
  objective?: string;
  callToAction?: string;
  link?: string;
  includeEmojis: boolean;
  count: number;
  round: number;
}

export interface StudioOption {
  angle: string;
  hook: string | null;
  caption: string;
  callToAction: string | null;
  hashtags: string[];
  fullText: string;
  imageIdea: string;
  altText: string;
  characterCount: number;
  characterLimit: number;
  warnings: string[];
}

export interface StudioResult {
  source: ContentSource;
  sourceLabel: string;
  notice: string | null;
  model: string | null;
  platform: SocialPlatform;
  options: StudioOption[];
  generatedAt: string;
}

export interface StudioOptionInput {
  hook: string | null;
  caption: string;
  callToAction: string | null;
  hashtags: string[];
  angle?: string | null;
}

export interface StudioVariationRequest extends StudioBrief {
  base: StudioOptionInput;
  style: VariationStyle;
}

// ---------- Campaigns and posts ----------

export interface CampaignInput {
  name: string;
  topic: string;
  audience: string;
  platform: SocialPlatform;
  tone: Tone;
  objective?: string | null;
}

export interface Campaign extends CampaignInput {
  id: string;
  objective: string | null;
  postCount: number;
  draftCount: number;
  isSample: boolean;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface PostInput {
  campaignId: string | null;
  platform: SocialPlatform;
  hook: string | null;
  caption: string;
  callToAction: string | null;
  hashtags: string[];
  imageAltText?: string | null;
  /** Name of an uploaded image, or null for none. Saving replaces the whole post, so leaving it out removes the image. */
  imageName?: string | null;
  /** Name of an uploaded video, or null for none. A video needs a cover picture in `imageName`. Leaving it out removes the video. */
  videoName?: string | null;
  /** Only used when a post is created. */
  source?: ContentSource;
}

export interface Post {
  id: string;
  campaignId: string | null;
  campaignName: string | null;
  platform: SocialPlatform;
  hook: string | null;
  caption: string;
  callToAction: string | null;
  hashtags: string[];
  fullText: string;
  /** Address the signed-in app fetches the image from. */
  imagePath: string | null;
  /** The image's name, sent back as `imageName` when saving. For a video post this is the cover picture. */
  imageName: string | null;
  /** The video's name, sent back as `videoName` when saving, or null for a picture post. */
  videoName: string | null;
  imageAltText: string | null;
  status: PostStatus;
  scheduledAtUtc: string | null;
  scheduledTimeZone: string | null;
  source: ContentSource;
  isSample: boolean;
  characterCount: number;
  characterLimit: number;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface MediaUpload {
  name: string;
  path: string;
  contentType: string;
  sizeBytes: number;
  width: number;
  height: number;
  /** "image" or "video". */
  kind: 'image' | 'video';
  /** Videos only. */
  durationSeconds: number | null;
  /** Advice about the file (never a refusal), for example that Instagram prefers 9:16. */
  warnings: string[] | null;
}

/** A short-lived address a <video> can play from without sending the sign-in token. */
export interface MediaTicket {
  url: string;
  expiresAtUtc: string;
}

/** A date and time as read off the clock in a named zone, with no offset: "2026-12-10T09:30" + "Asia/Kolkata". */
export interface ScheduleInput {
  scheduledLocal: string;
  timeZone: string;
}

export interface CalendarWindow {
  timeZone: string;
  from: string;
  to: string;
  /** Scheduled and published posts whose time falls inside the window, oldest first. */
  items: Post[];
  /** Drafts have no date yet. */
  drafts: Post[];
}

export interface PublishRequest {
  platform: SocialPlatform;
  text: string;
  link?: string | null;
  imageUrl?: string | null;
  isDemoContent: boolean;
}

export interface PublishResult {
  id: string;
  platform: SocialPlatform;
  mode: PublishMode;
  success: boolean;
  simulated: boolean;
  postId: string | null;
  permalinkHint: string | null;
  message: string;
  reasons: string[];
  textPreview: string;
  isDemoContent: boolean;
  at: string;
}

export interface SystemStatus {
  livePublishingEnabled: boolean;
  graphApiVersion: string;
  appCredentialsConfigured: boolean;
  environment: string;
  /** True when the server sends scheduled posts when their time comes. */
  scheduledPublishingEnabled: boolean;
  schedulePollSeconds: number;
  /** True when Meta__PublicBaseUrl is a usable https address, so Instagram can download a post's picture. */
  publicMediaConfigured: boolean;
}

/** What "Publish now" returns: the post as it is now, and what happened to it. */
export interface PostPublishResult {
  post: Post;
  result: PublishResult;
}

export const PLATFORM_LIMITS: Record<SocialPlatform, { chars: number; hashtags?: number }> = {
  Instagram: { chars: 2200, hashtags: 30 },
  Facebook: { chars: 63206 },
};

// ---------- Sign-in ----------

export type PlanTier = 'Demo' | 'Enterprise' | 'Organization';

export interface User {
  id: string;
  displayName: string;
  email: string;
  businessName: string | null;
  timeZone: string;
  isDemo: boolean;
  plan: PlanTier;
}

export interface LoginResponse {
  token: string;
  expiresAt: string;
  user: User;
}

export interface AuthOptions {
  demoEnabled: boolean;
  demoEmail: string | null;
  registrationEnabled: boolean;
}

// ---------- Plans ----------

/** What a plan allows. The server checks every one of these; the pages only show them. */
export interface PlanLimits {
  aiRequestsPerTenMinutes: number;
  ideasPerGeneration: number;
  posts: number;
  campaigns: number;
  pictures: number;
  scheduledPosts: number;
  scheduleDays: number;
  livePublishing: boolean;
  stories: number;
  slidesPerStory: number;
  videos: number;
  maxVideoMb: number;
}

export interface Plan {
  tier: PlanTier;
  name: string;
  tagline: string;
  /** Whole US dollars per month. Simulated: nothing is ever charged. */
  priceMonthlyUsd: number;
  recommended: boolean;
  limits: PlanLimits;
}

export interface UsageItem {
  key: 'posts' | 'scheduledPosts' | 'campaigns' | 'pictures' | 'videos' | 'stories' | 'ai';
  label: string;
  used: number;
  limit: number;
}

export interface PlanStatus {
  plan: Plan;
  usage: UsageItem[];
  changedAtUtc: string | null;
  canChange: boolean;
  lockedReason: string | null;
}

export interface RegisterRequest {
  displayName: string;
  email: string;
  organizationName: string | null;
  password: string;
  timeZone: string;
  plan: PlanTier;
  acknowledgeSimulatedBilling: boolean;
  startWithSampleContent: boolean;
}

// ---------- Dashboard ----------

/** Scheduled times arrive as an exact UTC instant plus the IANA zone they were chosen in. */
export interface DashboardPost {
  id: string;
  platform: SocialPlatform;
  caption: string;
  hook: string | null;
  campaignName: string | null;
  scheduledAtUtc: string | null;
  scheduledTimeZone: string | null;
  updatedAtUtc: string;
  isSample: boolean;
}

export interface DashboardCounts {
  drafts: number;
  scheduled: number;
  publishedSimulated: number;
  published: number;
  campaigns: number;
}

export interface DailyMetric {
  date: string;
  reach: number;
  engagements: number;
}

export interface PlatformSummary {
  platform: SocialPlatform;
  reach: number;
  engagements: number;
  engagementRate: number;
  followersGained: number;
}

export interface PerformanceSummary {
  from: string;
  to: string;
  reach: number;
  previousReach: number;
  reachChangePercent: number | null;
  engagements: number;
  previousEngagements: number;
  engagementChangePercent: number | null;
  engagementRate: number;
  followersGained: number;
  platforms: PlatformSummary[];
  daily: DailyMetric[];
  isSample: boolean;
}

export interface Dashboard {
  businessName: string;
  timeZone: string;
  generatedAtUtc: string;
  counts: DashboardCounts;
  nextScheduled: DashboardPost | null;
  upcoming: DashboardPost[];
  recentDrafts: DashboardPost[];
  performance: PerformanceSummary | null;
  hasSampleContent: boolean;
}

// ---------- Analytics ----------

/** Engagements are likes + comments + shares + saves. engagementRate is engagements / reach (0.052 means 5.2%). */
export interface MetricTotals {
  reach: number;
  impressions: number;
  engagements: number;
  likes: number;
  comments: number;
  shares: number;
  saves: number;
  clicks: number;
  followersGained: number;
  engagementRate: number;
}

/** Change against the previous period. Percent values are null when the earlier figure was zero. */
export interface MetricChanges {
  reachPercent: number | null;
  impressionsPercent: number | null;
  engagementsPercent: number | null;
  clicksPercent: number | null;
  followersGainedPercent: number | null;
  /** Difference in engagement rate in percentage points (0.4 means 5.0% became 5.4%). */
  engagementRatePoints: number | null;
}

export interface DailyPoint {
  date: string;
  platform: SocialPlatform;
  reach: number;
  impressions: number;
  engagements: number;
  clicks: number;
  followersGained: number;
}

export interface PlatformBreakdown {
  platform: SocialPlatform;
  totals: MetricTotals;
  previous: MetricTotals | null;
}

export interface WeekdayAverage {
  day: string;
  averageReach: number;
  averageEngagements: number;
  engagementRate: number;
  daysCounted: number;
}

export interface TopPost {
  postId: string;
  platform: SocialPlatform;
  hook: string | null;
  caption: string;
  imageName: string | null;
  imageAltText: string | null;
  campaignName: string | null;
  publishedAtUtc: string;
  hasCallToAction: boolean;
  hashtagCount: number;
  metrics: MetricTotals;
  isSample: boolean;
}

export type AnalyticsDays = 7 | 14 | 30;

export interface Analytics {
  timeZone: string;
  from: string;
  to: string;
  days: number;
  platform: SocialPlatform | null;
  hasData: boolean;
  latestDataDate: string | null;
  isStale: boolean;
  isSample: boolean;
  includesSample: boolean;
  totals: MetricTotals;
  previousFrom: string | null;
  previousTo: string | null;
  previous: MetricTotals | null;
  changes: MetricChanges | null;
  previousUnavailableReason: string | null;
  daily: DailyPoint[];
  platforms: PlatformBreakdown[];
  weekdays: WeekdayAverage[];
  topPosts: TopPost[];
  publishedPosts: number;
  publishedPostsWithoutData: number;
  generatedAtUtc: string;
}

// ---------- Growth Advisor ----------

export type AdvisorPriority = 'high' | 'medium' | 'low';

export interface AdvisorFact {
  id: string;
  label: string;
  value: string;
  detail: string | null;
}

export interface AdvisorAction {
  type: 'studio' | 'calendar' | 'composer';
  label: string;
  platform: SocialPlatform | null;
  topic: string | null;
  objective: string | null;
  date: string | null;
  postId: string | null;
}

export interface AdvisorRecommendation {
  id: string;
  title: string;
  why: string;
  steps: string[];
  priority: AdvisorPriority;
  area: 'timing' | 'content' | 'platform' | 'consistency' | 'engagement' | 'planning';
  evidence: string[];
  action: AdvisorAction | null;
}

export interface AdvisorResult {
  source: ContentSource;
  sourceLabel: string;
  notice: string | null;
  model: string | null;
  generatedAtUtc: string;
  timeZone: string;
  from: string | null;
  to: string | null;
  days: number;
  hasEnoughData: boolean;
  isSample: boolean;
  headline: string;
  facts: AdvisorFact[];
  recommendations: AdvisorRecommendation[];
  caveats: string[];
}

// ---------- Story maker ----------
// Positions are shares of the slide (0 to 1): x and y are the left and top edges, w is the width, and fontSize is a share
// of the slide's width, so a slide looks the same at any size. The server cleans everything it is sent before saving.

export type StoryBackgroundType = 'color' | 'gradient' | 'image' | 'video';
export type StickerKind = 'poll' | 'quiz' | 'question' | 'slider' | 'link';
export type StoryTextStyle = 'plain' | 'highlight' | 'outline' | 'shadow';

export interface StoryBackground {
  type: StoryBackgroundType;
  color?: string | null;
  from?: string | null;
  to?: string | null;
  angle?: number | null;
  /** The uploaded picture (type image) or video (type video). */
  mediaName?: string | null;
  /** A still picture for a video background, shown in thumbnails and before the video plays. */
  posterName?: string | null;
  dim?: number | null;
  theme?: string | null;
}

export interface StoryElement {
  id: string;
  type: 'text' | 'sticker';
  kind?: StickerKind | null;
  x: number;
  y: number;
  w: number;
  text?: string | null;
  fontSize?: number | null;
  color?: string | null;
  weight?: number | null;
  align?: 'left' | 'center' | 'right' | null;
  style?: StoryTextStyle | null;
  question?: string | null;
  options?: string[] | null;
  correctIndex?: number | null;
  emoji?: string | null;
  label?: string | null;
  url?: string | null;
}

export interface StorySlide {
  id: string;
  background: StoryBackground;
  elements: StoryElement[];
  imageIdea?: string | null;
}

export interface StoryInput {
  title: string;
  platform: SocialPlatform;
  topic?: string | null;
  audience?: string | null;
  tone: Tone;
  objective?: string | null;
  /** Only used when a story is created. */
  source?: ContentSource;
  slides: StorySlide[];
}

export interface Story {
  id: string;
  title: string;
  platform: SocialPlatform;
  topic: string;
  audience: string;
  tone: Tone;
  objective: string | null;
  source: ContentSource;
  isSample: boolean;
  slides: StorySlide[];
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface StorySummary {
  id: string;
  title: string;
  platform: SocialPlatform;
  slideCount: number;
  source: ContentSource;
  isSample: boolean;
  firstSlide: StorySlide | null;
  updatedAtUtc: string;
}

export interface StoryGenerateRequest {
  topic: string;
  audience?: string | null;
  platform: SocialPlatform;
  tone: Tone;
  objective?: string | null;
  callToAction?: string | null;
  link?: string | null;
  includeEmojis: boolean;
  slides: number;
  stickers: boolean;
  round: number;
}

export interface StoryResult {
  source: ContentSource;
  label: string;
  notice: string | null;
  model: string | null;
  title: string;
  slides: StorySlide[];
  warnings: string[];
  generatedAtUtc: string;
}

export interface StoryRefineRequest {
  instruction: string;
  scope: 'slide' | 'story';
  slideIndex: number | null;
  slides: StorySlide[];
  topic?: string | null;
  audience?: string | null;
  platform: SocialPlatform;
  tone: Tone;
  objective?: string | null;
  callToAction?: string | null;
  link?: string | null;
  includeEmojis: boolean;
}

export interface StoryRefineResult {
  source: ContentSource;
  label: string;
  notice: string | null;
  model: string | null;
  reply: string;
  slides: StorySlide[];
  changedSlides: number[];
  suggestedTitle: string | null;
}
