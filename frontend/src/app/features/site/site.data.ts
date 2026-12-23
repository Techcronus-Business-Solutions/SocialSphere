/** Everything the public pages say, in one place. Keep these statements true: each one matches what the app does today. */

export interface Shot {
  /** File name stem in /site (there is a -1440.webp and a -2880.webp of each). */
  name: string;
  alt: string;
  /** Size of the 1440 px wide version, so the page can reserve the space before the picture arrives. */
  w: number;
  h: number;
}

export const SHOTS: Record<string, Shot> = {
  dashboard: { name: 'dashboard', w: 1440, h: 900, alt: 'The SocialSphere dashboard: drafts, scheduled and published posts, reach, the next scheduled post and what is coming up.' },
  studio: { name: 'studio', w: 1440, h: 1000, alt: 'The AI Content Studio. A short brief on the left and four written post ideas on the right, each with a hook, caption and hashtags.' },
  composer: { name: 'composer', w: 1440, h: 1080, alt: 'The post composer. The text of a post on the left and a live Instagram preview with its picture on the right.' },
  composerFacebook: { name: 'composer-facebook', w: 1440, h: 1080, alt: 'The post composer showing a live Facebook preview of a post with a picture.' },
  calendar: { name: 'calendar', w: 1440, h: 900, alt: 'The content calendar for January with Instagram and Facebook posts scheduled across the month and a list of drafts beside it.' },
  story: { name: 'story', w: 1440, h: 1180, alt: 'The story maker. A strip of slides, a tall slide with a poll sticker and the editing panel.' },
  analytics: { name: 'analytics', w: 1440, h: 900, alt: 'The analytics page with reach, engagement rate, followers gained and a daily trend chart. The numbers are labeled as sample data.' },
  accounts: { name: 'accounts', w: 1440, h: 560, alt: 'The accounts page with an Instagram account and a Facebook Page both connected and ready to post.' },
};

export interface NavLink {
  label: string;
  path: string;
}

export const NAV: NavLink[] = [
  { label: 'Features', path: '/features' },
  { label: 'How it works', path: '/how-it-works' },
  { label: 'Facebook & Instagram', path: '/facebook-instagram' },
  { label: 'Pricing', path: '/pricing' },
  { label: 'FAQ', path: '/faq' },
];

export interface Tour {
  id: string;
  tab: string;
  shot: string;
  title: string;
  text: string;
  icon: string;
}

/** The tabs under "Take a look inside" on the home page. */
export const TOUR: Tour[] = [
  { id: 'dashboard', tab: 'Dashboard', shot: 'dashboard', icon: 'space_dashboard', title: 'Everything at a glance', text: 'Your drafts, what is scheduled, what has gone out and how your posts are doing, the moment you sign in.' },
  { id: 'studio', tab: 'AI Studio', shot: 'studio', icon: 'auto_awesome', title: 'Ideas on demand', text: 'Describe the post and who it is for. Get up to four different angles, each with a hook, a caption, a call to action and hashtags.' },
  { id: 'composer', tab: 'Composer', shot: 'composer', icon: 'edit_square', title: 'See it before it is live', text: 'Edit the words, add a picture and watch the Instagram or Facebook preview change as you type.' },
  { id: 'calendar', tab: 'Calendar', shot: 'calendar', icon: 'calendar_month', title: 'A month you can plan', text: 'Every draft and scheduled post on one calendar, shown in your own time zone, so gaps in the week are easy to spot.' },
  { id: 'story', tab: 'Stories', shot: 'story', icon: 'auto_stories', title: 'Stories, slide by slide', text: 'Plan vertical stories with themes, polls and question stickers, and ask the AI to change a slide in plain words.' },
  { id: 'analytics', tab: 'Analytics', shot: 'analytics', icon: 'monitoring', title: 'See what is working', text: 'Reach, engagement and your best days in one place. The numbers in this picture are sample data.' },
];

export interface Step {
  title: string;
  text: string;
  icon: string;
}

export const STEPS: Step[] = [
  { icon: 'lightbulb', title: 'Say what you’re promoting', text: 'A new menu, a sale, an event or just a topic. Add a few details about your business and the tone you like.' },
  { icon: 'tune', title: 'Review and edit', text: 'Pick the ideas you like, tweak the words, add a picture and check the preview for each platform.' },
  { icon: 'event_available', title: 'Schedule or publish', text: 'Choose a day and time, or publish right away. Your calendar keeps track of everything that is coming up.' },
];

export interface Qa {
  q: string;
  a: string;
  group: string;
}

export const FAQ_GROUPS = ['Getting started', 'Facebook and Instagram', 'Writing with AI', 'Plans and billing', 'Safety and privacy'] as const;

export const FAQ: Qa[] = [
  { group: 'Getting started', q: 'Do I need a card to sign up?', a: 'No. Creating an account only needs your name, an email address and a password. Billing is in preview, so no plan is charged yet and we never ask for card details.' },
  { group: 'Getting started', q: 'Can I try it before connecting anything?', a: 'Yes. Every plan lets you write, preview and schedule posts first. On the free Demo plan, publishing is practice only, so nothing is ever posted to your accounts.' },
  { group: 'Getting started', q: 'What do I need to get started?', a: 'Just an email address to sign up. To post for real you also need a Facebook Page you manage and, for Instagram, a professional (business or creator) account linked to that Page.' },
  { group: 'Getting started', q: 'Which time zone are my posts in?', a: 'You choose it when you sign up and again each time you schedule a post. The calendar always says which time zone it is showing.' },

  { group: 'Facebook and Instagram', q: 'Which accounts can I connect?', a: 'Facebook Pages, and Instagram professional (business or creator) accounts that are linked to a Facebook Page.' },
  { group: 'Facebook and Instagram', q: 'Will SocialSphere post without asking me?', a: 'No. A post goes out only when you publish it, or at the time you scheduled it. You can change or remove a scheduled post until then.' },
  { group: 'Facebook and Instagram', q: 'Do you see my Facebook or Instagram password?', a: 'No. You approve SocialSphere in Meta’s own window, so your password never reaches us. You can disconnect from the Accounts page whenever you like.' },
  { group: 'Facebook and Instagram', q: 'What does an Instagram post need?', a: 'A picture. An Instagram post can’t be scheduled without one. For posts that go out live, the picture should be a JPEG between 4:5 and 1.91:1 in shape, and the composer warns you if it isn’t.' },
  { group: 'Facebook and Instagram', q: 'Can I post stories and videos?', a: 'You can plan and design stories in SocialSphere, with themes, polls, question boxes and sliders, and keep them as drafts. Stories aren’t published from here, because Instagram’s publishing tools can’t create those stickers, so you build the final story in Instagram. You can add a video to a post and preview it, but posting video live isn’t available yet.' },

  { group: 'Writing with AI', q: 'How does the AI writing work?', a: 'Describe the post, who it is for, the platform and the tone. SocialSphere asks an AI writer for up to four ideas, each with a hook, a caption, a call to action and hashtags. You pick one, edit it and decide what goes out. Every set of ideas says who wrote it.' },
  { group: 'Writing with AI', q: 'What is sent to the AI provider?', a: 'Only the short brief you type: the topic, audience, tone, goal, call to action and link. Your posts, analytics and account details are not sent. The AI provider is currently OpenAI.' },
  { group: 'Writing with AI', q: 'Can I change what the AI writes?', a: 'Always. Ideas are only suggestions. Edit anything in the composer, ask for “more like this”, a shorter version or a different tone, and nothing changes until you choose it.' },

  { group: 'Plans and billing', q: 'What is the difference between the plans?', a: 'Bigger plans include more of everything: more saved posts, stories and slides, more posts scheduled at once and further ahead. Posting to your own Facebook and Instagram accounts comes with the Enterprise and Organization plans. See the Pricing page for the exact numbers.' },
  { group: 'Plans and billing', q: 'Is billing live?', a: 'Not yet. Prices are shown so you can plan, but nothing is charged and no payment details are collected. You can change plan at any time, and moving to a smaller plan never deletes anything you have made.' },

  { group: 'Safety and privacy', q: 'What happens if a scheduled post fails?', a: 'Every publish attempt is saved to your publish log with a plain-language reason. A post that is more than 12 hours late is left alone and marked on the calendar, so you can reschedule it yourself.' },
  { group: 'Safety and privacy', q: 'Where can I read how my data is handled?', a: 'In the privacy policy. It explains what we keep, who we share it with, how long we keep it and what you can ask us to change or delete.' },
];

export interface Feature {
  id: string;
  icon: string;
  title: string;
  lead: string;
  points: string[];
  shot: string;
  /** Where to look in the picture: x and y as a percentage, and how far to zoom. */
  focus?: { x: number; y: number; zoom: number };
}

/** The long-form sections of the Features page. */
export const FEATURES: Feature[] = [
  {
    id: 'studio', icon: 'auto_awesome', title: 'An AI writer for the first draft', shot: 'studio',
    lead: 'The blank page is the slowest part of posting. Describe what you are promoting and get a draft to react to.',
    points: [
      'Tell it the topic, who it is for, the platform and the tone.',
      'Get up to four different angles, each with a hook, a caption, a call to action and hashtags.',
      'Save a draft, open it in the composer, copy it, or ask for more like it, a shorter version or another tone.',
      'Save a brief as a campaign and it fills the form for next time.',
    ],
  },
  {
    id: 'composer', icon: 'visibility', title: 'Previews that match the real thing', shot: 'composer',
    lead: 'Check how each post will look on Instagram and Facebook before anyone sees it, and fix it while it is still a draft.',
    points: [
      'A live preview that changes as you type, with your picture in place.',
      'Character and hashtag counts, and a warning when Instagram would crop your picture.',
      'AI rewrites you can try and apply with one click. Nothing changes until you choose it.',
      'Different wording for Instagram and Facebook when the post needs it.',
    ],
  },
  {
    id: 'calendar', icon: 'calendar_month', title: 'One calendar for everything', shot: 'calendar',
    lead: 'Drafts, scheduled posts and published posts all sit in one place, so you can see the gaps in your week at a glance.',
    points: [
      'Month, week and list views, with filters for platform and status.',
      'Shown in your own time zone, and it says so at the top of the page.',
      'Pick a post to see its picture, text and time, then reschedule, unschedule or duplicate it.',
      'Scheduled posts are sent for you automatically, and the schedule is checked every 30 seconds.',
    ],
  },
  {
    id: 'story', icon: 'auto_stories', title: 'A story maker for vertical slides', shot: 'story',
    lead: 'Plan a story the way you would in Instagram: slide by slide, with a background, text you can drag and stickers.',
    points: [
      'Describe the story and get a vertical 9:16 draft in themes you can change.',
      'Add polls, quizzes, question boxes, emoji sliders and link buttons.',
      'Ask the AI for changes in plain words, such as “make slide 2 shorter”, and undo any of them.',
      'Stories are kept as drafts here. You build the final story in Instagram.',
    ],
  },
  {
    id: 'analytics', icon: 'monitoring', title: 'Analytics you can read', shot: 'analytics',
    lead: 'A clear picture of reach, engagement and your best days, with every chart also available as a table.',
    points: [
      'Reach, engagement rate, followers gained and clicks, compared with the period before.',
      'A daily trend, average reach by day of the week and the posts that did best.',
      'Facebook and Instagram kept in the same colors in every chart.',
      'The numbers shown today are labeled sample data, so nothing here claims to come from a live account.',
    ],
  },
  {
    id: 'accounts', icon: 'link', title: 'Connect once, in a few clicks', shot: 'accounts',
    lead: 'Link your Facebook Page and your Instagram professional account through Meta’s own approval window.',
    points: [
      'You approve in Meta’s window, so your password never reaches us.',
      'Pick the Page you want, and the Instagram account linked to it.',
      'See at a glance whether an account is connected and ready to post.',
      'Disconnect from the Accounts page whenever you like.',
    ],
  },
];

export interface Small {
  icon: string;
  title: string;
  text: string;
}

/** The short list of smaller things at the bottom of the Features page. */
export const MORE: Small[] = [
  { icon: 'image', title: 'Pictures and video', text: 'Add JPEG, PNG or WebP pictures, and MP4 or MOV video to preview.' },
  { icon: 'campaign', title: 'Campaigns', text: 'Save a brief once and reuse it for the next post.' },
  { icon: 'public', title: 'Time-zone aware', text: 'Schedule in the zone you choose. Daylight-saving gaps are explained, not guessed.' },
  { icon: 'history', title: 'A publish log', text: 'Every publish attempt is saved, with a plain-language reason when one fails.' },
  { icon: 'lock', title: 'Nothing posts by surprise', text: 'A post goes out only when you publish it or at the time you picked.' },
  { icon: 'undo', title: 'Undo for stories', text: 'Take back any change to a story, including one the AI made.' },
  { icon: 'folder_open', title: 'Plans that don’t delete', text: 'Moving to a smaller plan never deletes anything you made.' },
  { icon: 'link_off', title: 'Disconnect any time', text: 'Remove a Facebook or Instagram connection from the Accounts page.' },
];
