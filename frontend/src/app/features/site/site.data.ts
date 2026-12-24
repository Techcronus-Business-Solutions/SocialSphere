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
  composer: { name: 'composer', w: 1440, h: 1080, alt: 'The post composer. A post for Instagram and Facebook with three pictures on the left and its live Instagram preview on the right.' },
  composerFacebook: { name: 'composer-facebook', w: 1440, h: 1080, alt: 'The post composer showing a live Facebook preview of a post with a picture.' },
  calendar: { name: 'calendar', w: 1440, h: 900, alt: 'The content calendar for January with Instagram and Facebook posts scheduled across the month and a list of drafts beside it.' },
  story: { name: 'story', w: 1440, h: 1180, alt: 'The story maker. A strip of slides, a tall slide with a poll sticker and the editing panel.' },
  analytics: { name: 'analytics', w: 1440, h: 900, alt: 'The analytics page with reach, engagement rate, followers gained and a daily trend chart. The numbers are labeled as sample data.' },
  accounts: { name: 'accounts', w: 1440, h: 960, alt: 'The Social accounts page with an Instagram account and a Facebook Page connected, and a list of what SocialSphere can do with each.' },
  inbox: { name: 'inbox', w: 1440, h: 900, alt: 'The Inbox with comments from Facebook and Instagram in one list. One comment is open with three suggested answers under it.' },
  profiles: { name: 'profiles', w: 1440, h: 1080, alt: 'The Profiles page. The description, contact details and opening hours of a Facebook Page on the left, and how visitors see it on the right.' },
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
  { id: 'composer', tab: 'Composer', shot: 'composer', icon: 'edit_square', title: 'See it before it is live', text: 'Write once for Instagram and Facebook, add up to ten pictures or a video, and watch both previews change as you type.' },
  { id: 'calendar', tab: 'Calendar', shot: 'calendar', icon: 'calendar_month', title: 'A month you can plan', text: 'Every draft and scheduled post on one calendar, shown in your own time zone, so gaps in the week are easy to spot.' },
  { id: 'story', tab: 'Stories', shot: 'story', icon: 'auto_stories', title: 'Stories, slide by slide', text: 'Design vertical stories, ask the AI to change a slide in plain words, then publish or schedule them to Instagram and Facebook.' },
  { id: 'inbox', tab: 'Inbox', shot: 'inbox', icon: 'forum', title: 'Answer everyone in one place', text: 'Comments and messages from both channels, the ones waiting for an answer first, with AI suggestions when you want them.' },
  { id: 'profiles', tab: 'Profiles', shot: 'profiles', icon: 'badge', title: 'Keep your Page up to date', text: 'Change your Facebook Page’s description, contact details, opening hours and pictures here, and undo any of it.' },
  { id: 'analytics', tab: 'Analytics', shot: 'analytics', icon: 'monitoring', title: 'See what is working', text: 'Reach, views, engagement and your best times to post in one place. The numbers in this picture are sample data.' },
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
  { group: 'Facebook and Instagram', q: 'Can I connect more than one Page?', a: 'Each account connects one Facebook Page and one Instagram professional account. SocialSphere is built for one business at a time, so it isn’t meant for managing several clients or brands from one login.' },
  { group: 'Facebook and Instagram', q: 'Will SocialSphere post without asking me?', a: 'No. A post goes out only when you publish it, or at the time you scheduled it. You can change or remove a scheduled post until then. Answers to comments and messages are sent only when you press Send.' },
  { group: 'Facebook and Instagram', q: 'Do you see my Facebook or Instagram password?', a: 'No. You approve SocialSphere in Meta’s own window, so your password never reaches us. You can disconnect from the Accounts page whenever you like.' },
  { group: 'Facebook and Instagram', q: 'What does an Instagram post need?', a: 'A picture or a video, up to ten in one post. Instagram is picky about shapes and formats, so the composer checks each picture and fixes it with one click: cropped, or whole on a soft background.' },
  { group: 'Facebook and Instagram', q: 'Can I post stories and videos?', a: 'Yes. A video goes out as a Reel on both Instagram and Facebook, or as a normal video on Facebook when it is long or wide. Stories can be published or scheduled to both. The one exception is stickers people can tap, such as polls, quizzes and links: Facebook and Instagram don’t let any app add those, so you add them in the Instagram app.' },
  { group: 'Facebook and Instagram', q: 'Can I change a post after it is live?', a: 'On Facebook, yes: change the text or delete the post from here. Instagram doesn’t let any app change a caption, so there you either change it in the Instagram app, or delete the post from here, fix it and publish it again. A deleted post loses its likes and comments, and we say so before you do it.' },
  { group: 'Facebook and Instagram', q: 'Can I edit my Page or my Instagram bio?', a: 'Your Facebook Page, yes: its description, contact details, opening hours, profile picture, cover photo and many of its settings, with a history and an undo. Instagram doesn’t let any app change a profile, so you write your bio here with a preview, copy it, paste it in Instagram, and we check that it is live.' },
  { group: 'Facebook and Instagram', q: 'Can I answer comments and messages?', a: 'Yes, from both channels in one Inbox. You can also hide or delete comments, and turn comments off for an Instagram post. Facebook and Instagram let apps answer a message only within 24 hours of the person’s last one; after that you answer in their own app.' },
  { group: 'Facebook and Instagram', q: 'Why does it ask for more permissions later?', a: 'Connecting asks only for what posting needs. Comments, messages, statistics, Page details and deleting Instagram posts are off until you turn each one on, and Facebook then asks you to approve just that. You can take any of them back in your Facebook settings.' },

  { group: 'Writing with AI', q: 'How does the AI writing work?', a: 'Describe the post, who it is for, the platform and the tone. SocialSphere asks an AI writer for up to four ideas, each with a hook, a caption, a call to action and hashtags. You pick one, edit it and decide what goes out. Every set of ideas says who wrote it.' },
  { group: 'Writing with AI', q: 'What is sent to the AI provider?', a: 'The short brief you type (topic, audience, tone, goal, call to action and link), the platform, and the name of your business, or your own name if you leave that blank. When you ask for a rewrite, the draft you are changing goes too. When you ask for a suggested answer, that one comment or message goes, with the post it is under and the name of the person who wrote it. Your email, password, other posts, pictures and account details are not sent. The provider is currently OpenAI.' },
  { group: 'Writing with AI', q: 'Is my content used to train AI?', a: 'Not by us. We don’t train AI on what you write. OpenAI’s API terms also say that content sent through its API isn’t used to train its models by default. The privacy policy explains this in full.' },
  { group: 'Writing with AI', q: 'Can I change what the AI writes?', a: 'Always. Ideas are only suggestions. Edit anything in the composer, ask for “more like this”, a shorter version or a different tone, and nothing changes until you choose it.' },

  { group: 'Plans and billing', q: 'What is the difference between the plans?', a: 'Bigger plans include more of everything: more saved posts, stories and slides, more posts scheduled at once and further ahead. Posting to your own Facebook and Instagram accounts comes with the Enterprise and Organization plans. See the Pricing page for the exact numbers.' },
  { group: 'Plans and billing', q: 'Is billing live?', a: 'Not yet. Prices are shown so you can plan, but nothing is charged and no payment details are collected. You can change plan at any time, and moving to a smaller plan never deletes anything you have made.' },

  { group: 'Safety and privacy', q: 'What happens if a scheduled post fails?', a: 'Every publish attempt is saved to your publish log with a plain-language reason. A post that is more than 12 hours late is left alone and marked on the calendar, so you can reschedule it yourself.' },
  { group: 'Safety and privacy', q: 'Do you sell my information or show ads?', a: 'No. We don’t sell your information, show advertising, or use advertising or tracking tools. The only companies your information goes to are Meta, when you connect or publish, OpenAI, when you use the AI writer, and the hosting providers that run SocialSphere.' },
  { group: 'Safety and privacy', q: 'Can I delete my account and my data?', a: 'Yes. You can delete posts, pictures, stories and connections yourself, and ask us to delete your whole account by email. The privacy policy has the steps.' },
  { group: 'Safety and privacy', q: 'Where can I read how my data is handled?', a: 'In the privacy policy. It has a table of what we keep, why, who else gets it and for how long, and it says exactly what the AI writer sends.' },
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
  /** A short honest label for a part that isn't fully live, such as "Drafts only". Leave it out for a part that is. */
  badge?: string;
  /** An optional link under the list, for example to the part of the privacy policy about this feature. */
  link?: { label: string; path: string; fragment?: string };
}

/** The long-form sections of the Features page. Written for the owner who does their own posting. */
export const FEATURES: Feature[] = [
  {
    id: 'studio', icon: 'auto_awesome', title: 'Never start from a blank page', shot: 'studio',
    lead: 'Say what you are promoting, like a new menu, a weekend offer or a class that is filling up, and get posts to react to.',
    points: [
      'Tell it the topic, who it is for, the platform and the tone you like.',
      'Get up to four different angles, each with a hook, a caption, a call to action and hashtags.',
      'Ask for more like one you like, a shorter version or another tone.',
      'Save a brief as a campaign and it fills the form for next time.',
      'Only the short brief goes to the AI provider. Your other posts, pictures and account details stay with us.',
    ],
    link: { label: 'See exactly what is sent', path: '/privacy', fragment: 'ai' },
  },
  {
    id: 'composer', icon: 'visibility', title: 'Write once, for Instagram and Facebook', shot: 'composer',
    lead: 'One post, two versions, two live previews. Keep them the same, or give each one its own words.',
    points: [
      'Up to ten pictures in a post, or a video. On Instagram you can mix both. Drag them into order and describe each one for people who can’t see it.',
      'A picture in a shape Instagram won’t take? One click fits it, cropped or whole on a soft background.',
      'Videos go out as Reels, or as a normal video on Facebook when they are long or wide, with the cover you pick.',
      'Add the first comment, invite collaborators on Instagram, or turn comments off.',
      'After it is live: change the text on Facebook, or delete it from either one.',
    ],
  },
  {
    id: 'calendar', icon: 'calendar_month', title: 'One calendar for the whole week', shot: 'calendar',
    lead: 'Drafts, scheduled posts and published posts sit in one place, so the gaps in your week are easy to spot.',
    points: [
      'Month, week and list views, with filters for platform and status.',
      'Shown in your own time zone, and it says so at the top of the page.',
      'Drag a post to another day, or drop a draft onto the day it should go out.',
      'Posts and stories for both channels, side by side.',
      'On the Enterprise and Organization plans, scheduled posts go out by themselves at the time you chose. On the free plan, scheduling is practice only.',
    ],
  },
  {
    id: 'story', icon: 'auto_stories', title: 'Stories, designed and published here', shot: 'story',
    lead: 'Design a story the way you would in Instagram: a background and text you can drag, one slide at a time.',
    points: [
      'Describe the story and get a vertical 9:16 draft in themes you can change.',
      'Ask the AI for changes in plain words, such as “make slide 2 shorter”, and undo any of them.',
      'See exactly what goes up, then publish it now or schedule it, on Instagram, Facebook or both.',
      'Plan polls, quizzes and link stickers too. Facebook and Instagram don’t let any app publish those, so you add them in the Instagram app.',
    ],
  },
  {
    id: 'inbox', icon: 'forum', title: 'Every comment and message in one place', shot: 'inbox',
    lead: 'What people write on Facebook and Instagram, in one list, with the ones still waiting for you at the top.',
    points: [
      'Answer, like, hide or delete comments, and answer messages, without switching apps.',
      'Stuck for words? Ask for three suggested answers. You choose, change and send; nothing is sent by itself.',
      'Mark things as done, so the list only shows what still needs you.',
      'We read comments and messages when you open the Inbox and don’t keep copies of them.',
    ],
    link: { label: 'How comments and messages are handled', path: '/privacy', fragment: 'meta' },
  },
  {
    id: 'profiles', icon: 'badge', title: 'Your Page, always up to date', shot: 'profiles',
    lead: 'New opening hours, a new phone number or a better description: change it here and see how visitors will see it.',
    points: [
      'Your Facebook Page’s texts, contact details, opening hours, profile picture, cover photo and settings.',
      'Every change is kept in a history, with one click to undo it.',
      'Three AI suggestions for your bio or description, from a few words about your business.',
      'Instagram doesn’t let any app change a bio. Write it here with a preview, paste it in Instagram, and we check that it is live.',
    ],
  },
  {
    id: 'analytics', icon: 'monitoring', title: 'See what is working', shot: 'analytics',
    lead: 'The numbers a small business cares about: who you reached, what they liked and when to post.',
    points: [
      'Real reach, views, engagement and followers from your own Page and Instagram account, compared with the period before.',
      'Your best posts, wherever you made them, and the times of day that work best for you.',
      'Every chart also comes as a table.',
      'Until your accounts are connected you see examples, clearly labelled. The picture here shows those examples.',
    ],
  },
  {
    id: 'accounts', icon: 'link', title: 'Connect once, in a few clicks', shot: 'accounts',
    lead: 'Link your Facebook Page and your Instagram professional account through Meta’s own approval window.',
    points: [
      'You approve in Meta’s window, so your password never reaches us.',
      'Pick the Page you want, and the Instagram account linked to it. Each account connects one of each.',
      'Turn on comments, messages, statistics and Page editing one by one, only when you want them.',
      'Disconnect any time, and the saved access and statistics are deleted straight away.',
    ],
    link: { label: 'How we handle your connection', path: '/privacy', fragment: 'meta' },
  },
];

/** Who SocialSphere is for today, and who it is not for yet. Both lists are true of the app as it is now. */
export const FIT = {
  good: [
    'You run a shop, café, salon, studio, clinic or other business and do your own posting.',
    'You have one Facebook Page and one Instagram professional account.',
    'You want help with the words, a clear view of what goes out and when, and one place to answer people.',
    'You post a few times a week and would rather plan them in one sitting.',
  ],
  notYet: [
    'You manage Pages or accounts for several clients. Each account connects one Facebook Page and one Instagram account.',
    'You post to TikTok, LinkedIn, X or other networks. SocialSphere is for Facebook and Instagram.',
    'You need teammates to approve posts before they go out.',
  ],
};

export interface Small {
  icon: string;
  title: string;
  text: string;
}

/** The short list of smaller things at the bottom of the Features page. */
export const MORE: Small[] = [
  { icon: 'image', title: 'Pictures and video', text: 'JPEG, PNG or WebP pictures and MP4 or MOV video. Pictures that are too big are made smaller for you.' },
  { icon: 'campaign', title: 'Campaigns', text: 'Save a brief once and reuse it for the next post.' },
  { icon: 'public', title: 'Your own time zone', text: 'Schedule in the zone you choose. If a time doesn’t exist because the clocks change, we tell you instead of guessing.' },
  { icon: 'history', title: 'A publish log', text: 'Every publish attempt is saved, with a plain-language reason when one fails.' },
  { icon: 'lock', title: 'Nothing posts by surprise', text: 'A post goes out only when you publish it or at the time you picked, and answers only when you press Send.' },
  { icon: 'undo', title: 'Undo where it matters', text: 'Take back a change to a story, a fitted picture, or something you changed on your Facebook Page.' },
  { icon: 'folder_open', title: 'Plans that don’t delete', text: 'Move to a smaller plan any time. Nothing you made is deleted.' },
  { icon: 'shield_lock', title: 'Private by design', text: 'No ads, no trackers and no selling your information. Delete things yourself, or ask us to delete your account.' },
];
