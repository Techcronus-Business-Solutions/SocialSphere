# SocialSphere AI

Write once for Instagram and Facebook, publish posts, Reels and stories, answer comments and messages, edit your Facebook Page and see your real numbers, from one workspace.

| Layer | Technology |
|---|---|
| Frontend | Angular 22 + Angular Material, TypeScript |
| Backend | ASP.NET Core Web API, .NET 8, C# |
| Database | PostgreSQL 16 + Entity Framework Core 8 (Npgsql) |
| Auth | JWT bearer tokens, demo login, passwords hashed with the ASP.NET Core Identity hasher |
| AI | OpenAI Chat Completions API, called only by the backend, with a labeled offline fallback |
| Charts | Chart.js 4 (loaded only on the Analytics page) |
| Media | Local file storage per user (`App_Data/uploads`) for pictures and videos. Pictures are served only to the signed-in owner; videos play through short-lived signed links |

## Build status

| Step | Scope | Status |
|---|---|---|
| 1 | Repository setup, local run path, database schema, app shell | ✅ Done |
| 2 | Demo login/JWT, seeded coffee-shop data, database-backed accounts and publish log, dashboard | ✅ Done |
| 3 | AI Content Studio, variations and fallback, campaigns, post composer | ✅ Done |
| 4 | Image upload, calendar, scheduling | ✅ Done |
| 5 | Analytics (Chart.js) and Growth Advisor, with labeled sample data | ✅ Done |
| + | **Story maker** (multi-slide stories with stickers and an AI chat) and **video** in posts and story backgrounds | ✅ Done |
| + | **Live Facebook posting**: test post, Publish now, photo upload, and a background publisher for scheduled posts | ✅ Done (tested against a mock Facebook only, see *Posting live to Facebook*) |
| + | **Everything Facebook and Instagram let an app do**: several pictures and live video in a post, Reels, both channels at once, first comment, changing and deleting live posts, story publishing, an Inbox for comments and messages, Page and profile editing, and real statistics | ✅ Done (tested against a simulated Meta only, see *More than posting*) |
| + | **Hosting on IIS** with HTTPS: two published folders and `publish-iis.cmd` to make new ones | ✅ Done (tested behind a stand-in for IIS, see *Hosting on IIS*) |
| 6 | End-to-end integration, fixes, demo rehearsal | Next |

Also working: Instagram and Facebook account setup with encrypted tokens, realistic previews, simulated or live publishing (a **Publish now** button and a background publisher for scheduled posts), and **sign-up with three plans** (Demo, Enterprise, Organization) whose limits are enforced by the API.

**Scheduled posts are sent automatically.** A background publisher checks every 30 seconds and publishes posts whose time has come, live or simulated by the same rules as **Publish now**. A post that is more than 12 hours late (the API was off) is left alone and the calendar marks it "Time has passed". Set `Publishing__BackgroundEnabled=false` to turn this off.

**Stories can be published and scheduled** to Instagram, Facebook or both. The one thing no app can do is publish stickers people tap (polls, quizzes, question boxes, sliders, links), so those are left out and the screen says so before you publish (see *Story maker and video* below).

---

## Prerequisites

- **.NET SDK 8 or newer.** The project targets .NET 8 and rolls forward, so a .NET 9 SDK and runtime also work.
- **Node.js 22.12 or newer** (24 LTS recommended). Check with `node -v`.
- **PostgreSQL 16**, either:
  - **Docker Desktop** (easiest): uses the included `docker-compose.yml`, or
  - a local PostgreSQL install. Create a database and user, then put them in `.env`.

## First-time setup

From the repository root (`D:\TBS\SocialSphere`):

```bat
REM 1. Local settings (git-ignored). Edit .env and set a password and JWT key.
copy .env.example .env

REM 2. Start PostgreSQL in Docker
docker compose up -d

REM 3. Start the API (creates the database schema on first run)
cd backend\SocialSphere.Api
dotnet run --launch-profile http

REM 4. In a second terminal: start the frontend
cd frontend
npm install
npm start
```

Or double-click **`start-dev.cmd`**. It creates `.env` if missing, starts PostgreSQL if Docker is installed, then opens the API and frontend in two windows. Run it again after changing `.env` or the backend: it stops the API that is running and starts the new one (the app itself picks up changes on its own). If you forget, a yellow bar in the app says that the server is still an earlier version. Only development builds show it.

| What | URL |
|---|---|
| App (Angular) | http://localhost:4200 |
| Swagger UI | http://localhost:5081/swagger |
| Health (API and database) | http://localhost:5081/api/health |

The sidebar shows whether the API and PostgreSQL are reachable. If either isn't, a red banner explains what to start.

## Signing in

Open http://localhost:4200. You land on the public home page. Everything except the home, sign-in and sign-up pages needs a signed-in user.

| | |
|---|---|
| Email and password | `demo@socialsphere.ai` / `Demo@12345` (change with `Demo__Password` before the first run) |

The sign-in page has no demo button and no pre-filled email, so customers see a plain sign-in form. The demo account still exists for your own testing: sign in with the email and password above, or call `POST /api/auth/demo` while `Demo__Enabled=true`. A published server has it turned off: the account isn't created there, and its password doesn't work. For any other deployment customers use, set `Demo__Enabled=false`.

- The demo workspace is a neighborhood coffee shop, **Maple & Bean Coffee**, with campaigns, drafts, scheduled posts, simulated "published" posts and 60 days of sample analytics. All of it is flagged `IsSample` in the database and labeled **Sample** in the app.
- Passwords are stored only as ASP.NET Core Identity hashes (PBKDF2). After 8 failed sign-ins for an email, that email is locked for 5 minutes.
- A login lasts `Jwt__ExpiryMinutes` (default 480 = 8 hours). When it ends, or the token is rejected, the app signs you out and the login page says why ("session expired" or "no longer valid"). Signing in again returns you to the page you were on.
- Every API route requires a login unless it is marked `[AllowAnonymous]` (login, demo sign-in, sign-in options, health). New controllers are protected by default.
- All records belong to the signed-in user: queries always filter by the user id from the token.
- **Time zones.** Each user has an IANA time zone (the demo shop uses `Asia/Kolkata`, change it with `Demo__TimeZone`). Scheduled times are stored as an exact UTC instant plus the zone they were chosen in, and every screen shows the zone next to the time. Nothing is converted to the browser's zone.
- The JWT code (`backend/SocialSphere.Api/Auth`) uses only the .NET base library (HS256, constant-time signature check, issuer, audience, expiry). The tokens are standard, so `Microsoft.AspNetCore.Authentication.JwtBearer` can replace it later without changing the frontend.

**Try the API in Swagger:** call `POST /api/auth/demo`, copy the `token` from the response, click **Authorize** and paste it.

## Creating an account and choosing a plan

Open **Create an account** on the login page (`/register`). Pick one of three plans, then enter your name, email, password, time zone and (for the paid plans) an organization name. You are signed in straight away.

| | **Demo** | **Enterprise** (most popular) | **Organization** |
|---|---|---|---|
| Price | **$0** / month | **$49** / month | **$149** / month |
| For | Trying the whole workflow | A business that posts every week | Brands and agencies with a lot to plan |
| Posts you can keep | 30 | 300 | 3,000 |
| Campaigns | 5 | 25 | 250 |
| Pictures | 20 | 300 | 1,500 |
| Videos | 3 | 20 | 100 |
| Largest video | 25 MB | 50 MB | 100 MB |
| Stories you can keep | 5 | 50 | 500 |
| Slides per story | 3 | 6 | 10 |
| Scheduled posts at once | 8 | 60 | 600 |
| Schedule how far ahead | 14 days | 90 days | 1 year |
| AI ideas per request | 2 | 4 | 4 |
| AI requests per 10 minutes | 10 | 30 | 100 |
| Post to a real account | No, always simulated | Yes | Yes |
| Analytics and Growth Advisor | Included | Included | Included |

The numbers live in one place, `backend/SocialSphere.Api/Services/Plans/PlanCatalog.cs`. The register page, the **Plan & usage** page and every check read from it, so changing a number there and restarting the API changes all three. A bigger plan always includes at least as much as a smaller one.

- **Nothing is ever charged.** Prices are for show. The app never asks for a card or any payment detail. The paid plans carry a tick box ("I understand this is a demo ...") that the API also requires.
- **Limits are enforced by the API**, not just shown. Going over one returns `403` with a plain sentence that names your plan, the number and what to do ("Your Demo plan keeps up to 30 posts and you already have 30. Delete a post to free a spot, or upgrade to Enterprise (up to 300 posts)."). The problem body also carries `code: "plan_limit"`, `limit`, `plan` and `upgradeTo`. Asking the AI too often returns `429` with the number of seconds to wait.
- **Plan & usage** (`/settings/plan`, also the plan badge at the top right of every page): your plan, how much of each limit you have used, a comparison of the three plans, and a button to switch. Switching is simulated and instant. **Downgrading never deletes anything:** if you are over the smaller plan's limits you keep your content and can't add more until you are back under.
- **The demo account** (Maple & Bean Coffee) is on **Organization** so every feature can be shown, and its plan is locked so a demo can't leave it on a smaller plan by accident. Accounts you create start empty. Tick **Start with sample content** on the register page for a small coffee-shop workspace (15 posts, 5 scheduled) that fits inside the Demo limits.
- **Passwords** need 8 to 128 characters with at least one letter and one number, can't be a very common password and can't contain the part of your email before the `@`.
- **Sign-up protection.** One IP address may try `Registration__MaxPerHourPerIp` sign-ups per hour (default 10). `Registration__Enabled=false` turns sign-ups off: the login page hides the link and the register page says sign-ups are turned off. Existing accounts keep working.
- **Upgrading an existing database.** When the API starts it adds what is missing, with no data loss: the `users` plan columns (`Plan`, `PlanChangedAtUtc`), the `posts.VideoPath` column and the `stories` table. **Restart the API after updating the code** so this runs. If anything about the database looks wrong afterwards, `--reset-db` rebuilds it (see Database).
- **Explicit settings win over plans.** If you set `OpenAI__RequestsPerTenMinutes` or `Media__MaxFilesPerUser` yourself, that number applies to every plan and the messages say "This server allows ...". Leave them unset to use the plan's numbers. `Media__MaxVideoBytes` is different: it is a server-wide ceiling, and a plan can only allow less, never more.

## API endpoints

| Endpoint | Purpose |
|---|---|
| `GET /api/auth/options` | Whether the demo button and sign-up are offered (no secrets) |
| `POST /api/auth/register` | Create an account on a chosen plan, returns a token and the user |
| `GET /api/plans` | The three plans with prices and limits (public) |
| `GET /api/plan` | Your plan, your usage against each limit, and whether you can change plan |
| `PUT /api/plan` | Switch plan (simulated). The shared demo account can't |
| `POST /api/auth/login` | Email and password, returns a token and the user |
| `POST /api/auth/demo` | One-click demo sign-in (only while `Demo__Enabled=true`) |
| `GET /api/auth/me` | The signed-in user |
| `GET /api/dashboard` | Counts, next scheduled post, upcoming posts, drafts, 7-day reach and engagement |
| `POST /api/demo/reset` | Puts the demo content back to its original sample state |
| `GET/PUT/DELETE /api/accounts/{platform}`, `POST .../verify` | Instagram and Facebook account setup (per user, in the database) |
| `POST /api/accounts/facebook/connect/start?platform=Facebook\|Instagram`, `GET .../callback`, `GET .../session/{id}`, `POST .../session/{id}/select` | **Connect with Facebook / Instagram**: the one-time login link, Facebook's return address, the Pages (or Instagram accounts) offered, and the choice. No token is ever returned |
| `GET /api/studio/status` | Whether OpenAI is configured, and which model (never the key) |
| `POST /api/studio/generate` | Writes 1 to 4 ideas for a brief. Each says whether OpenAI or the demo writer wrote it |
| `POST /api/studio/variations` | Rewrites one idea: `different`, `shorter`, or a tone (`friendly`, `professional`, `playful`, `urgent`) |
| `GET/POST /api/campaigns`, `GET/PUT/DELETE /api/campaigns/{id}` | Campaigns (topic, audience, platform, tone, goal). Deleting one keeps its posts |
| `GET/POST /api/posts`, `GET/PUT/DELETE /api/posts/{id}`, `POST /api/posts/{id}/duplicate` | Posts. Filter the list with `status`, `campaignId`, `platform`. `bothChannels: true` makes a version for each channel. Published posts can't be edited here (see `/live`). Deleting one that is still on Facebook or Instagram needs `?keepLive=true`, because it stays there |
| `POST/DELETE /api/posts/{id}/pair` | Make the version for the other channel, or separate the two |
| `PUT/DELETE /api/posts/{id}/live`, `PUT /api/posts/{id}/live/comments` | A post that is live: change its text (Facebook), delete it (`?reopen=true` makes it a draft again), or switch comments on or off (Instagram) |
| `POST /api/posts/{id}/schedule`, `POST /api/posts/{id}/unschedule` | Schedule a post for a wall-clock time in an IANA zone, or return it to a draft. `"confirmDemoText": true` lets text from the sample writer go live at that time; left out, what was said before still counts |
| `GET /api/posts/calendar?from=&to=&timeZone=` | Scheduled and published posts in a date range (up to 100 days), plus up to 50 undated drafts |
| `POST /api/media`, `GET/DELETE /api/media/{name}` | Upload a picture (multipart field `file`), fetch it (signed-in owner only), delete a picture or video if no post or story uses it |
| `POST /api/media/video` | Upload an MP4 or MOV (multipart field `file`). Returns its size, length, shape and codec when they can be read, plus advice (never a refusal) |
| `POST /api/media/{name}/ticket` | A playback link for one of your videos, good for 15 minutes |
| `GET\|HEAD /api/media/public/{ticket}/picture.jpg` | The signed, short-lived public link Instagram downloads a post's picture from (live Instagram posts only). No sign-in: the link is the credential, it names one picture and expires in 10 minutes. Anything that isn't one of your pictures gets 404 |
| `GET /api/media/play/{ticket}` | Streams the video to a `<video>` tag with range requests. The link itself is the credential, so it expires and works for that one file only |
| `GET/POST /api/stories`, `GET/PUT/DELETE /api/stories/{id}`, `POST /api/stories/{id}/duplicate` | Your saved stories |
| `POST/GET /api/stories/{id}/publish`, `POST /api/stories/{id}/schedule`, `POST /api/stories/{id}/unschedule` | Send a story (each slide as a picture or video), ask how far it has got, schedule it or take it off the schedule |
| `POST /api/studio/story/generate` | The AI writes a multi-slide story from a brief. Says whether OpenAI or the built-in writer wrote it |
| `POST /api/studio/story/refine` | The AI chat: change the whole story or one slide from a plain-language instruction |
| `GET /api/analytics?days=7\|14\|30&platform=` | Totals, change on the previous period, daily points, weekday averages, best times, top posts and where the numbers come from (the platform is optional) |
| `POST /api/analytics/update`, `GET /api/analytics/posts/{id}/picture` | Fetch the newest numbers from Facebook and Instagram now, and a post's picture |
| `GET/PUT /api/profiles/facebook`, `PUT .../facebook/picture`, `PUT .../facebook/cover`, `PUT .../facebook/settings/{key}`, `POST .../facebook/history/{id}/undo` | The connected Page's details, pictures and settings, and undoing a change |
| `GET /api/profiles/instagram`, `PUT/DELETE .../instagram/plan`, `GET .../instagram/posts`, `PUT .../instagram/posts/{id}/comments` | The Instagram profile, the bio being prepared (and whether it is live), and comments on or off per post |
| `POST /api/profiles/suggest`, `POST /api/inbox/suggest` | Three ideas for a bio or description, and three possible answers to one comment or message |
| `GET /api/inbox/comments`, `POST .../{platform}/{id}/reply`, `PUT .../hidden`, `PUT .../like`, `DELETE .../{platform}/{id}` | Comments from both channels, read live and never stored |
| `GET /api/inbox/messages`, `GET/POST /api/inbox/messages/{platform}/{id}`, `PUT /api/inbox/done` | Messenger and Instagram messages, read live and never stored, and the "done" marks |
| `POST /api/advisor/generate` | Growth advice for `{ "days": 14 }` or `30`, with the figures behind it, caveats and a label saying who wrote it |
| `POST /api/posts/{id}/publish` | **Publish now** for one of your saved posts. Optional body `{"confirmDemoText": true}` confirms sample-writer text for this one publish. The server decides live or simulated, sends the pictures or video, and marks the post Published or Published (simulated). A video is sent in the background: the answer is `202` and `GET /api/posts/{id}/publish` says how far it has got. A failure leaves the post as it was |
| `POST /api/accounts/Facebook/test-post` | Sends one clearly labeled test post (live only if the account is live), at most once every 15 seconds |
| `POST /api/publish`, `GET /api/publish/history` | Publish raw text (simulated unless live publishing is on) and the publish log |
| `GET /api/health` | API and database status (public) |

## AI Content Studio and Post Composer

**Studio** (`/studio`): describe a post (topic, audience, platform, tone, optional goal, call to action and link) and get 1 to 4 ideas, each with a hook, caption, call to action and hashtags. For each idea you can **Save draft**, **Edit in composer**, **Copy**, or ask for **More like this** (a different angle, a shorter version, or another tone). The same brief again asks for a fresh set. A brief can be saved as a **campaign**, and a campaign fills the form for next time.

**Composer** (`/composer/new`, `/composer/:id`): edit the hook, caption, call to action and hashtags with a live Instagram or Facebook preview, character and hashtag limits, and AI rewrites ("Use this" applies one; nothing changes until you choose it). Drafts save to PostgreSQL. Leaving with unsaved changes asks first. Published posts open read-only with **Duplicate as new draft**. Dashboard drafts and upcoming posts open here.

**One post for both channels.** Choose **Both** when you start a post. After saving there is a version for each, side by side: they stay the same until you give one its own words, and they can be scheduled and published together.

**What a post can hold.** Up to ten pictures, or a video; Instagram also takes a mix of both (drag them into order, describe each one), a first comment that is added as soon as the post is live, and for Instagram up to three collaborators, comments off, and Reels that stay out of the main feed. A picture in a shape or format Instagram doesn't take gets a **Fix for Instagram** button that fits it in the browser. The picture editor lets you choose: cropped, or whole on a soft background.

**After a post is live** its page in the composer shows a card with the link and what can still be done. Facebook lets an app change the text and delete the post. Instagram lets an app delete it and switch comments on or off, but never change a caption or picture, so there the card offers **Change it and post again** (delete, back to a draft, publish). Every step says what is lost before it happens.

**How the text is assembled.** A post stores its hook, caption, call to action and hashtags separately. The text that is previewed and, later, published is `hook`, `caption`, `call to action`, `hashtags`, each separated by a blank line (blank parts are skipped). The backend and the Angular app use the same rule, so what you preview is what is stored.

**Where ideas come from.** Every set of ideas says who wrote it:

| Label | Meaning |
|---|---|
| **Written with OpenAI (model)** | `OpenAI__ApiKey` is set and OpenAI answered |
| **Demo content from the built-in writer** | No key, or OpenAI failed. A yellow note says which: no key, key rejected, no quota, rate limit, timeout, an unusable answer and so on |

The built-in writer is deterministic (five angles times four tones, plus the shorter and tone rewrites), needs no network and never invents prices, dates or deadlines. Saved posts remember their source (`Manual`, `OpenAI`, `DemoFallback` or `Seed`) and show it in the composer.

**OpenAI and your data.** The key lives only in the API's environment and never reaches the browser or any response. Only the brief you typed (topic, audience, tone, goal, call to action, link, and the idea being rewritten) is sent to OpenAI, as a JSON block the model is told to treat as data. Your posts, campaigns, analytics and account details are never sent. To limit cost, each user is limited by plan to 10 (Demo), 30 (Enterprise) or 100 (Organization) AI requests per 10 minutes, and the Demo plan writes 2 ideas per request instead of 4. Setting `OpenAI__RequestsPerTenMinutes` replaces those numbers for everyone. The demo writer isn't limited. To use an OpenAI-compatible service, set `OpenAI__BaseUrl`.

## Story maker and video

**Story maker** (`/studio/story`, the **Stories** tab next to **Posts** in the AI Content Studio). Describe the story (topic, audience, platform, tone, objective, call to action, optional link, 2 to 10 slides depending on your plan, stickers on or off) and the AI writes a vertical 9:16 story. You then edit it the way you would in Instagram:

- **Slides** in a strip on the left: add, duplicate, delete, move earlier or later. Each slide has a background: a theme gradient, your own colours, a picture, or a video (see below), with a darkening slider so text stays readable.
- **Text** you can drag, resize with the round handle, nudge with the arrow keys (Shift for bigger steps), recolour, align, make bold or highlighted. Delete removes the selected item, Escape deselects. A **Safe zone** switch shows the areas Instagram covers with its own buttons.
- **Interactive stickers**: poll, quiz (with a right answer), question box, emoji slider and link. Up to 4 stickers and 12 items per slide.
- **AI chat** (second tab on the right): "make slide 2 shorter", "no emojis", "add a poll to slide 3", "remove slide 4", scoped to **Slide N** or the **Whole story**. Each answer says who wrote it. **Undo** takes back the last change, including one the AI made. Slides the AI changed get a green dot in the strip.
- **My stories**: save, reopen, duplicate and delete. Leaving with unsaved changes asks first. Saving is blocked, with the reason shown, while a link sticker has no valid web address.

**Publishing a story.** **Publish** in the Story maker shows exactly what goes up, slide by slide, and where: Instagram, Facebook or both, now or at a time you choose. Each picture slide is drawn in the browser at 1080 x 1920 and sent as a JPEG; a slide with a video sends the video itself. If one slide fails, the ones that went up are remembered, and **Send the rest** sends only those that didn't. A slide that may have gone up when the connection was lost is never sent twice by itself.

**Honest limits.**

- **Stickers people tap can't be published by any app.** Meta's interface has no way to create link, poll, quiz, question or slider stickers. They stay in SocialSphere for planning, the publish screen names the slides that have them, and you add them in the Instagram app.
- **Text over a video isn't sent.** A video slide goes out as the video file, so words placed on it are left out, and the publish screen says so.
- Story videos are 3 to 60 seconds. Stories disappear after 24 hours.
- **The AI writes words and picks a colour theme.** The server chooses positions and layout. It never invents prices, dates or web addresses: a link sticker always carries the link from your brief, never one the AI wrote.
- Every story says who wrote it: **Written with OpenAI (model)**, or **Demo content from the built-in writer** with a note saying why (no key, key rejected, timeout, an answer that could not be used...). The built-in writer is deterministic, needs no network and understands a short list of instructions ("shorter", "no emojis", "remove slide 3", "add a poll"...). An instruction it cannot read gets examples, not silence.
- **What is sent to OpenAI:** your brief, your chat instruction, and for the chat the story's text, sticker questions and answers and each slide's theme. Pictures, videos, file names, posts, analytics and account details are not sent. OpenAI's answer is rebuilt by the server before you see it (lengths, colours, theme names, slide counts, element limits), so a bad answer can't put anything unexpected into a story. The AI shares the per-plan AI request budget (per 10 minutes) with the rest of the studio.
- **Plan limits**: stories kept and slides per story (see the plan table). Going over returns `403` with `code: "plan_limit"`; the editor shows the message and a **See plans** link and keeps your work on screen.

**Video** (post composer and story backgrounds).

- In the composer, **Video** takes an **MP4 or MOV**. The file type is judged from its contents, not its name. The server reads the movie header (no extra software needed) and tells you the length, shape and codec. It then offers **advice, never a refusal**: Instagram Stories want 3 to 60 seconds and 9:16, H.264 or HEVC video, and a "web optimized" file (index at the front, not a fragmented MP4).
- **Pick a cover frame**: scrub the player and press **Use this frame**, or choose a picture from your computer. A post with a video must have a cover picture before it can be saved.
- The composer plays the video in the preview. Instagram and Facebook previews show a **Video** badge and play it.
- A video can also be a **story slide background**. It plays muted and looping in the editor; the slide strip and My stories show the cover frame.
- **Playback links.** A `<video>` tag can't send your login, so the app asks for a signed link (`/api/media/play/{ticket}`) that works for 15 minutes for that one file and is refreshed when needed. It supports range requests so seeking works. Videos are streamed from disk, never loaded into memory, and uploads are streamed to a temporary file and checked before they are kept.
- **Limits**: size per plan (25 / 50 / 100 MB, and never more than `Media__MaxVideoBytes`) and how many videos you can keep (3 / 20 / 100). A video that no post or story uses and is older than 24 hours is removed on your next upload.
- **Live video.** On Instagram a video goes out as a **Reel** (3 seconds to 15 minutes), with the cover you picked. On Facebook an upright video of 3 to 90 seconds goes out as a **Reel** and anything else as a normal video. Sending takes from seconds to a few minutes; it carries on when you leave the page, and a publish that was interrupted by a restart is picked up again instead of being sent twice.
- **Not included**: in-browser trimming and an AI video script.
- Browsers can only preview H.264 reliably. A video in another codec still uploads, with a warning, and may not play in the preview.

## Pictures, scheduling and the calendar

**Pictures.** In the composer, drop or choose a JPEG, PNG or WebP (up to 8 MB). The preview shows the picture, with warnings when Instagram would crop it (taller than 4:5, wider than 1.91:1) or when it is narrower than 320 pixels. For a **live** Instagram post the picture must also be a JPEG between 4:5 and 1.91:1; **Fix for Instagram** in the composer makes one from any picture. A description (alt text) is optional. A picture you upload and then replace, remove or discard is deleted again. An Instagram post needs a picture before it can be scheduled, and a scheduled Instagram post keeps its picture until you unschedule it.

How uploads are handled:

- The file type is decided by its first bytes, not by its name or the type the browser claims. Animated WebP, SVG and everything else are refused (415), and a file that is not a readable image is refused (400). Width and height are read from the header, with a limit of 8,000 pixels per side.
- Files are saved under `App_Data/uploads/<your user id>/` with a random name. The name in the database is only that file name, never a path.
- Pictures are served only through `GET /api/media/{name}` with your login. Another user's file looks like it doesn't exist. Responses carry `X-Content-Type-Options: nosniff` and a locked-down Content-Security-Policy. The app fetches pictures with the login token and shows them from the browser's memory, so the token never appears in a URL.
- Each user can hold 20 (Demo), 300 (Enterprise) or 1,500 (Organization) pictures, depending on the plan. Setting `Media__MaxFilesPerUser` replaces that for everyone. Pictures that no post uses and that are over 24 hours old are removed when you next upload. Duplicated posts share one file, and it is deleted only when the last post using it goes away.
- Checks are made on the header only. The picture is not re-encoded, so camera metadata (such as location in EXIF) stays in the file. Strip it before uploading if that matters.

**Scheduling.** A post is scheduled for a date and clock time *in a time zone you choose* (it starts as your workspace zone, `Asia/Kolkata` for the demo). The form says what that means in words, and when the zone differs from your workspace it also shows the time on your calendar. The API stores the exact UTC instant and the zone you chose. It refuses:

- a time that does not exist in that zone (the hour skipped when clocks go forward),
- a time that happens twice (the hour repeated when clocks go back), because it would be a guess which one you meant,
- a time in the past, less than a minute ahead, or more than a year away,
- an unknown time zone, a post that is already published, and an Instagram post without a picture.

You can reschedule at any time, or **Unschedule** to return the post to a draft. On the month and week views you can also **drag** a scheduled post to another day (it keeps its time), or drop a draft onto a day.

**Content Calendar** (`/calendar`): month, week and list views, with platform and status filters and a side panel for the selected post (picture, text, time with its zone, Open in composer, Reschedule, Unschedule, Duplicate). Drafts are listed beside the calendar; pick one and schedule it from there. Every day is drawn in the workspace zone, and the page says so at the top ("Times are shown in Asia/Kolkata (GMT+5:30)"). A post that was scheduled in a different zone is shown on the right day and its own zone is spelled out. Sample posts are labeled. `/calendar?date=2026-12-10&post=<id>` opens a given day with a post selected.

**Sample pictures.** The seeded Instagram posts carry seven illustrations marked "SAMPLE IMAGE" (`backend/SocialSphere.Api/Assets/SampleImages`). They are copied into the demo user's uploads on first start. Existing demo workspaces get them on the next start, and **Reset demo data** restores them. Facebook posts and drafts have no picture.

## Analytics and the Growth Advisor

**Analytics** (`/analytics`): choose 7, 14 or 30 days and All, Instagram or Facebook. The page shows reach, engagement rate, engagements, followers gained and clicks with the change against the period just before, a daily trend (switch between reach, engagements, followers and clicks), average reach by day of the week, how people reacted (likes, saves, shares, comments), a split by platform, and the posts that did best. **Tables** shows every chart as a table, and the choices are kept in the address (`/analytics?days=14&platform=Instagram`).

- Engagements are likes + comments + shares + saves. The engagement rate is engagements divided by reach.
- A period ends on the newest day that has numbers and never later than yesterday in your time zone (platforms report with a delay). The comparison period is the same length just before it, and it is shown only when it is fully covered by data.
- The page says when numbers are older than yesterday and how old they are. Sample numbers stop on the day they were created, so after a few days use **Reset demo data** on the dashboard to refresh them.
- The weekday chart is a pattern, not proof. What you posted on a day and when your audience is online both shape it, and the page says so. With 7 days each weekday is a single day.
- Every platform keeps the same color in every chart (Instagram blue, Facebook orange), and a legend, tooltips and the table view carry the same information, so nothing relies on color alone.

**Real numbers.** Once **Statistics** is turned on for a connected account, the page shows that account's own numbers and the sample ones disappear; the two are never mixed. Reach, views, engagement and followers come per day, and every post on the account from the last 60 days shows up with its numbers, wherever it was made. **When your posts do best** compares the times of day of your own posts once eight of them have numbers.

- The first fetch reads the last 60 days, later ones only what is new or can still change. It happens when you connect or turn statistics on, every 12 hours (`Meta__StatsHours`), and when you press **Update now**.
- Facebook and Instagram count a day from midnight to midnight Pacific time and can take two days to finish, so the newest days may still move. Facebook gives daily numbers only for Pages with at least 100 likes.
- Disconnecting the account, or connecting another one in its place, deletes its numbers. Numbers older than about 13 months are deleted too.

**Sample data.** The demo workspace comes with 60 days of seeded analytics for Instagram and Facebook, marked as sample in the database and with a "Sample analytics" banner and badges on the page. They are not from a real account. The numbers are not random: reach follows posting days and weekday habits, and the seed was reshaped in Step 5, so click **Reset demo data** once to get the current version.

**Growth Advisor** (`/advisor`): turns the last 14 or 30 days into up to five suggestions, each with a priority, why, one to three steps, the figures it rests on and, where it helps, a button that opens the Content Studio with the topic filled in, the calendar on a date, or a draft in the composer. Below them are "The numbers behind the advice" and "Keep in mind" (for example when the numbers are sample data, there are few posts, or the weekday pattern is thin). The advice is made once per session and kept while you move around; **Refresh advice** asks again. Signing out forgets it.

The page always says who wrote the advice:

| Label | Meaning |
|---|---|
| **Written with OpenAI (model)** | `OpenAI__ApiKey` is set and OpenAI wrote the wording |
| **Built-in analysis (no AI used)** | No key, nothing to analyse, or OpenAI failed or gave advice the app could not trust. A blue note says which |

How it works:

- The **app** calculates every figure and decides which rules apply (best weekday, platform gap, posting rhythm, drafts without a picture, trend, saves, best post). OpenAI is asked only to word the advice from those figures.
- OpenAI's answer is checked before it is shown: the shape, the lengths, that every figure it cites exists, that every percentage or large number it quotes is one the app supplied (rounding to a whole number is accepted), that the buttons are on a short whitelist (Studio with a valid platform and topic, calendar with a date within 30 days), and that there are at least two usable suggestions. Anything that fails is dropped, and if too little is left the built-in advice is shown instead, with a note.
- **What is sent to OpenAI:** your business name, the computed figures, and the first line (hook) of your best post and of one Instagram draft that has no picture. Full captions, hashtags, email addresses, images and account details are not sent. With no key or no data, nothing is sent.
- The advisor shares the per-plan AI request budget (per 10 minutes) with the Content Studio when OpenAI is configured. The built-in analysis is not limited.

## Configuration

All secrets live in `.env` (from `.env.example`) or in .NET user-secrets, **never** in Angular code or committed files. In Development the API reads `.env` from the repository root. A published server reads the `.env` in its own folder and nowhere else. Real environment variables take precedence.

| Variable | Required | Purpose |
|---|---|---|
| `POSTGRES_DB`, `POSTGRES_USER`, `POSTGRES_PASSWORD`, `POSTGRES_PORT` | for Docker | Used by `docker-compose.yml` |
| `ConnectionStrings__Default` | yes | Npgsql connection string, matching the values above |
| `Jwt__SigningKey` | yes | Random string of 32+ characters. In Development a temporary key is generated if it is missing, which ends every login whenever the API restarts. A published server without one (or with the example value) makes its own and keeps it in `App_Data/keys` |
| `Jwt__ExpiryMinutes` | no | Login lifetime, default 480 |
| `Demo__Enabled` | no | `true` creates the demo workspace in an empty database and allows signing in to it. Default: on in Development, off in a published server, because the password is public |
| `Demo__Email`, `Demo__Password`, `Demo__DisplayName`, `Demo__BusinessName`, `Demo__TimeZone` | no | The seeded demo user. Read when the demo user is first created |
| `OpenAI__ApiKey`, `OpenAI__Model` | no | Without a key, the studio uses the labeled demo writer. Model defaults to `gpt-4o-mini` |
| `OpenAI__BaseUrl`, `OpenAI__TimeoutSeconds` | no | An OpenAI-compatible endpoint (default `https://api.openai.com/v1`) and request timeout (default 30) |
| `OpenAI__RequestsPerTenMinutes` | no | **Override.** Unset by default: the limit comes from the user's plan (10 / 30 / 100). When set, this one number applies to every user |
| `Media__MaxBytes`, `Media__UnusedHours`, `Media__RootPath` | no | Largest upload (default 8 MB, never more than 10 MB), hours before an unused upload may be swept (24), and the upload folder (`App_Data/uploads`) |
| `Media__MaxFilesPerUser` | no | **Override.** Unset by default: the picture limit comes from the user's plan (20 / 300 / 1,500). When set, this one number applies to every user |
| `Media__MaxVideoBytes` | no | Largest video this server accepts. Default 100 MB, never more than 200 MB. A plan may allow less (25 / 50 / 100 MB), never more |
| `Media__TicketSeconds` | no | How long a video playback link works, default 900 (15 minutes), between 1 and 3600 |
| `Registration__Enabled`, `Registration__MaxPerHourPerIp` | no | `true` (default) allows sign-up on the register page. Sign-up attempts allowed per IP address per hour (default 10) |
| `Meta__LivePublishingEnabled`, `Meta__AppId`, `Meta__AppSecret` | no | Real Meta publishing. Off by default. The app ID and secret let the API read a Page token's permissions when you click Verify |
| `Meta__GraphApiVersion` | no | Graph API version, default `v26.0` |
| `Meta__AppUrl`, `Meta__OAuthRedirectUri` | no | For **Connect with Facebook**. `Meta__AppUrl` is the address you open SocialSphere at (default `http://localhost:4200`); Facebook sends people back to `Meta__AppUrl` + `/api/accounts/facebook/connect/callback`, and then they land on the Social accounts page. `Meta__OAuthRedirectUri` replaces that callback address (for HTTPS, say). Whatever it is must be listed in your Meta app's Valid OAuth Redirect URIs exactly |
| `Meta__LoginConfigId`, `Meta__LoginSeconds` | no | `Meta__LoginConfigId` is only for Meta apps that use Facebook Login for Business (a configuration ID that replaces the permission list; put the Facebook **and** Instagram permissions in it). `Meta__LoginSeconds` is how long a Facebook login may take (default 600) |
| `Meta__PublicBaseUrl`, `Media__PublicLinkSeconds` | for live Instagram | `Meta__PublicBaseUrl` is the public **https** address that reaches this API (a tunnel such as `https://example.trycloudflare.com`, no path). Instagram downloads each picture from it, so without it live Instagram posts are refused. `Media__PublicLinkSeconds` is how long one picture link works (default 600, between 30 and 3600). See *Posting live to Instagram* |
| `Meta__Features` | no | Which extras people can turn on: `comments,messages,profile,cover,insights,delete` (the default is all of them). Leave out the ones your Meta app isn't approved for yet. See *More than posting* |
| `Meta__StatsHours` | no | How old an account's statistics may get before the server fetches them again (default 12 hours, `0` only when somebody presses **Update now**) |
| `Meta__VideoWaitSeconds` | no | How long to wait for Instagram to prepare a video before giving up (default 600) |
| `Meta__TokenCheckHours`, `Meta__RenewBeforeDays` | no | How often the server re-checks every saved Facebook and Instagram token in the background and renews the ones running out (default 6 hours, `0` turns the background check off; the check when someone signs in stays on), and how many days before a token ends it is renewed (default 14). See *Keeping the Facebook token live* |
| `Publishing__BackgroundEnabled` | no | `true` (default) sends scheduled posts when their time comes. `false` keeps them scheduled |
| `Publishing__PollSeconds`, `Publishing__MaxAttempts`, `Publishing__RetryBaseSeconds`, `Publishing__LateGraceMinutes` | no | How often the publisher looks (30), how many tries a failing post gets before it goes back to drafts (3), the wait before the second try, doubling after that (120 s), and how late a post may be and still be sent (720 minutes) |
| `Database__ResetOnStartup` | no | `true` wipes the database on every start |

User-secrets alternative (stored outside the repository):

```bat
cd backend\SocialSphere.Api
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Port=5432;Database=socialsphere;Username=socialsphere;Password=..."
```

## Look and logo

The logo files live in `frontend/public/` (`logo.png` is the full logo, `logo-mark.png` the S on its own, plus the favicon set). To change the logo, replace those files and keep the names. The colors are CSS variables at the top of `frontend/src/styles.scss` (`--brand-ink`, `--brand-violet`, `--brand-magenta`, `--brand-orange`, and the two gradients). Primary buttons use a violet-to-magenta gradient because white text stays readable on it, and the orange end of the logo gradient is used only for decoration. The charts keep their own platform colors, and Instagram and Facebook keep their brand colors.

## Database

Schema (EF Core, `backend/SocialSphere.Api/Persistence`):

| Table | Purpose | Notes |
|---|---|---|
| `users` | Demo and other users | Unique normalized email, hashed password (ASP.NET Core Identity hasher), IANA time zone, plan (`Demo` / `Enterprise` / `Organization`) and when it last changed |
| `campaigns` | Campaign topic, audience, platform, tone, objective | Owned by a user |
| `posts` | Caption, hashtags (`text[]`), hook, CTA, image, video (`VideoPath`), further pictures (`GalleryJson`), first comment, status, schedule, and its ID and link once it is live | `Draft` / `Scheduled` / `Publishing` / `PublishedSimulated` / `Published`. `PairId` ties the two channels' versions together. A check constraint makes scheduled posts carry a time and time zone. `ScheduledAtUtc` + `ScheduledTimeZone` avoid silent time conversion |
| `analytics_records` | Daily reach, impressions, engagement, clicks and more, per platform and optionally per post | `IsSample` marks seeded data. Non-negative check |
| `stories` | Saved stories: title, brief, source label, the slides as one JSON document (`SlidesJson`), and what was sent where | The API rebuilds and validates the JSON on every save. Owned by a user |
| `social_accounts` | Connected Instagram/Facebook accounts | Tokens stored encrypted (the Page token, and the long-lived user token it was made from when you used Connect with Facebook / Instagram, plus the date Meta says the token ends). One per platform per user |
| `publish_records` | Every simulated or live publish attempt | `Unsure` marks one that may be live although the connection was lost |
| `profile_changes` | Every change made to a Facebook Page from here, with the value from before | Behind the **Undo** on the Profiles page |
| `inbox_marks` | The comments and conversations marked as done | Only Meta's IDs. The comments and messages themselves are never stored |
| `remote_posts` | The posts on the connected accounts with their latest numbers | Deleted when the account is disconnected |

Every user-owned table has a `UserId` foreign key (cascade delete) and indexes on the columns used for listing and calendar queries.

**Schema creation.** On startup the API applies EF Core migrations if the project has any. Otherwise it creates the schema from the model, then runs a small, repeatable upgrade script that adds what was introduced later (the plan columns on `users`, `posts.VideoPath`, the `stories` table, and everything in *More than posting*) to a database you already have. No data is lost, and running it again does nothing. To switch to migrations:

```bat
dotnet tool install --global dotnet-ef --version 8.*
cd backend\SocialSphere.Api
dotnet ef migrations add InitialCreate -o Persistence\Migrations
dotnet run --launch-profile http -- --reset-db
```

**Seeding.** When the database has no users the API creates the demo user and sample content automatically.

**Reset the demo content** without touching the database: sign in as the demo user and use **Reset demo data** at the bottom of the dashboard. Campaigns, posts, analytics and the publish log return to their original sample state (relative to today); connected social accounts are kept.

**Reset everything for a fresh demo** (deletes all data, recreates the schema and re-seeds):

```bat
cd backend\SocialSphere.Api
dotnet run --launch-profile http -- --reset-db
```

Or delete the Docker volume: `docker compose down -v`, then `docker compose up -d`.

## Project structure

```
SocialSphere/
├─ backend/SocialSphere.Api/
│  ├─ Auth/               JWT creation and validation, sign-in handler, current user, login throttle
│  ├─ Controllers/        REST endpoints (auth, plans, dashboard, studio, campaigns, posts, media, accounts, publishing, demo, health)
│  ├─ Domain/             EF Core entities and enums
│  ├─ Models/             Request/response DTOs
│  ├─ Persistence/        AppDbContext, entity configurations, initializer, seeding
│  ├─ Services/           Business logic (dashboard, accounts, Meta Graph client, publishing)
│  │  ├─ Plans/           The three plans (PlanCatalog), usage counting and limit checks
│  │  ├─ Studio/          OpenAI client, prompts and parser, the built-in demo writer, post text rules
│  │  ├─ Analytics/       Analytics queries, the advisor's rules, its OpenAI prompt and answer checks
│  │  ├─ Media/           Image and video inspection (magic bytes, MP4/MOV header), the per-user file store, playback links
│  │  ├─ Stories/         Story model and validator, layout, the built-in writer and refiner, OpenAI prompts and answer parser
│  │  └─ Scheduling/      Wall-clock time and zone to UTC, with gap/ambiguity checks
│  ├─ Assets/SampleImages Seven labeled sample illustrations for the demo posts
│  ├─ Infrastructure/     .env loading, time zone helpers, Swagger setup
│  └─ Options/            Typed settings
├─ frontend/public/       Logo and icons: logo.png, logo-mark.png, favicon.ico, favicon-32.png, favicon-192.png, apple-touch-icon.png
├─ frontend/src/
│  ├─ styles.scss         Theme: the brand colors from the logo (deep purple, violet, magenta, orange) as CSS variables
│  ├─ environments/       Public config: API base URL (no secrets)
│  └─ app/
│     ├─ core/            Typed API services, models, state (studio brief, advisor advice)
│     ├─ layout/          App shell: sidenav, top bar, status banners
│     ├─ features/        auth (login, register), dashboard, studio, story (Story maker), composer, calendar, inbox, profiles, analytics, advisor, settings (accounts, plan & usage), publish-log, site, legal
│     └─ shared/          Platform previews, idea card, story slide renderer, Chart.js wrapper, shared pages
├─ docker-compose.yml     Local PostgreSQL
├─ .env.example           Settings template (copy to .env)
├─ start-dev.cmd          Starts everything on Windows
├─ publish-iis.cmd        Builds the two folders for IIS
└─ publish/               Those folders: frontend and backend (git-ignored)
```

## Posting live to Facebook

Live posting is off until you switch it on, and every **Publish now** shows whether it will be live or simulated before you confirm. It was built and tested against a **mock Facebook only** (the Meta Graph API is not reachable from the build environment), so treat your first real post as the real test: send the **test post** first, then a text post, then a post with a picture.

**Set up once**

1. **In Meta.** Use an app where you are an admin or developer, and a Facebook Page you manage (start with a throwaway test Page). While the app is in Development mode its permissions work for people who have a role on the app, which is enough to test with your own Page. **What an app creates in that mode (posts, replies to comments) can also be seen only by people with a role on the app.** Everyone else sees it once the app is published (Live), including everything made before, so delete test posts first. Posting for other people's Pages needs Meta's App Review.
2. **Tell Meta where Facebook may send people back.** In your app's dashboard, add **Facebook Login** (newer apps may show it as a use case such as "Manage everything on your Page"), open its settings, and add this address under **Valid OAuth Redirect URIs**, exactly as written: `http://localhost:4200/api/accounts/facebook/connect/callback`. Keep **Client OAuth Login** and **Web OAuth Login** on. Meta compares the address character for character (scheme, host, port, path), and the dashboard's menu names change now and then, so look for "Valid OAuth Redirect URIs".
   - *If Meta refuses an `http://` address.* Meta's documentation says apps must use HTTPS for these redirects and I couldn't confirm an exception for `localhost`, so this is untested. Fall back to HTTPS: run `dotnet dev-certs https --trust` once, start the API with `dotnet run --launch-profile https`, add `https://localhost:7081/api/accounts/facebook/connect/callback` in Meta instead, and set `Meta__OAuthRedirectUri` to that same address in `.env`.
   - *If your app is a "Business" type app that uses Facebook Login for Business,* it asks for a configuration instead of a list of permissions. Create a configuration in the dashboard with `pages_show_list`, `pages_manage_posts` and `pages_read_engagement`, and put its ID in `Meta__LoginConfigId`.
3. **Switch it on.** In `.env` set `Meta__LivePublishingEnabled=true`, `Meta__AppId` and `Meta__AppSecret`, then restart the API. The app ID and secret are what let the server finish the Facebook login, swap the result for a long-lived token and renew it. Without them the **Connect with Facebook** button stays off.
4. **Use a paid plan.** Register a new user on Enterprise or Organization. The shared demo user always simulates.
5. **Connect the Page.** Open **Social accounts** and click **Connect with Facebook** on the Facebook card. Facebook asks you to approve SocialSphere (tick your Page when it asks). You land back on SocialSphere: one Page is connected straight away, several Pages show a short list to choose from. The card should then say **Live publishing**. Nothing is pasted and you never need Meta's Graph API Explorer. (**Set up manually** is still there if you prefer to paste a Page ID and a token. A user token from the Explorer works and is renewed the same way; a Page token is used as it is and can't be renewed.)
6. Click **Send test post**. It asks first, names the Page, and posts one short message saying it is a test.

**How Connect with Facebook works.** The button asks the server for a one-time login link and opens Facebook. After you approve, Facebook sends your browser back to the callback address from step 2 with a one-time code. The server (not the browser) exchanges the code for a token using the app secret, makes it long-lived, lists the Pages you shared and saves the one you pick, with its Page token. The link carries a random one-time value tied to you that works once and expires after 10 minutes, so another person's login can't be completed in your account. The one-time code appears only in the callback address Facebook redirects to (it works once and is useless without the app secret); no token or secret is ever in a web address, in the browser's storage, or in the log. The login runs in the server's memory, so restarting the API in the middle of a login simply means clicking the button again.

**Keeping the Facebook token live.** Tokens run out, and a connection nobody checks breaks quietly. So the server looks after it:

- **When you connect** (or save a user token), the server exchanges what Facebook gives it for a long-lived user token (about 60 days) and asks Meta for the Page token made from that. A Page token made this way has no end date. Both are stored encrypted in the database; the long-lived user token is kept only so a Page token that stops working can be replaced without asking you. Neither token is ever sent to the browser or written to the log.
- **When you sign in**, it checks the Facebook token with Meta, renews it if it is running out (or has stopped working and a kept user token can replace it) and verifies the account again, so the Accounts page and the **Live publishing** badge are true the moment you arrive. Sign-in waits at most a few seconds for this and never fails because of it.
- **Every few hours in the background** (`Meta__TokenCheckHours`, default 6) it does the same for every saved Facebook token, so scheduled posts keep working while nobody is signed in.
- **Verify connection** does the same check on demand.
- If Meta can't be reached (offline, timeout), nothing changes: a working connection is never marked failed because of a network problem. Only Meta saying the token is invalid does that, and then the card says so in plain words, publishing falls back to simulated (labeled), and the fix is **Reconnect with Facebook**.
- These checks run only while `Meta__LivePublishingEnabled=true`, so an offline demo never waits on Meta.

One limit no server can remove: Meta ends its access to a person's data about 90 days after they last signed in to Facebook for your app, and only a new sign-in extends that. When that date is within a week, the Facebook card shows it, and you click **Reconnect with Facebook** before then (one click and an approval). This was tested against the mock Facebook only, like the rest of live posting.

**Three ways to post**

| Way | Where | What happens |
|---|---|---|
| Test post | Social accounts, Facebook card | One labeled message to prove the connection. At most one every 15 seconds |
| Publish now | The **Publish** card in the composer, and the **Publish** section when you open a post on the calendar | Confirms, then posts the saved post. It must be saved (no unsaved edits) |
| Scheduled | Schedule a post as before | The background publisher sends it when its time comes |

**What goes out.** The text is the hook, caption, call to action and hashtags, exactly as the preview shows. The first web address in the text is also sent as the link, so Facebook builds a preview card. **Pictures (up to ten) and videos are uploaded to Facebook as files**, so they don't need a public address. An upright video of 3 to 90 seconds becomes a Reel, anything else a normal video. The result links to the post, and the **Publish log** keeps the link.

**After it is live** you can change the text or delete the post from its page in the composer. That needs no extra permission: Facebook lets an app change and delete the posts it made.

**What stays simulated, on purpose**

- The sample posts, the Demo plan, an account that isn't verified or lacks permissions, and anything while `Meta__LivePublishingEnabled` is false. The confirmation and the result say which reason applies.
- **Text from the built-in sample writer** (what the AI Content Studio produces without an OpenAI key, labeled sample content) is simulated **unless you confirm it**. On a live account, both **Publish now** and the schedule form show a box, "I've read this text and want it posted live". For a scheduled post the tick is remembered with the post, because nobody is there to ask when its time comes. The form, the scheduled post and the calendar all say whether it goes live or is only practice, and a post that is scheduled as practice has a button **I've read it, post it live**. Stories work the same way.
- **Rewriting it makes it yours.** As soon as you change the words, the label goes and no tick is needed. Another idea picked from the sample writer is still sample content; text written by OpenAI never needs a tick.
- **The sample posts and stories** of a new workspace can't be confirmed. Change a sample post's text, or duplicate the post or story, and it is your own.
- **Instagram without a public address.** Instagram's API can't take a file upload or a text-only post. A live Instagram post needs a picture or video, and Instagram downloads pictures itself, which takes a public https address (`Meta__PublicBaseUrl`). Without it, or for a post with no picture or video, the post is refused with the reason and nothing is sent. See *Posting live to Instagram*.

**When something goes wrong.** Meta's own error message is shown and the post stays as it was, so you can fix the cause and try again. A scheduled post that fails is tried 3 times (after about 2 minutes, then 4), then taken off the schedule and returned to drafts. Every attempt is in the Publish log. A post is never sent twice at once. If a post is out on Facebook but its status couldn't be saved, the API logs an error saying so (check Facebook before posting it again).

## Posting live to Instagram

Instagram uses **the same Meta app, the same Facebook login and the same automatic token renewal** as Facebook, so there is one more button and one more setting. Like live Facebook posting, it was built and tested against a **mock Meta only**: the Graph API isn't reachable from the build environment, and Instagram's reaction to the picture link in particular is unproven, so treat the first real post as the real test.

**What Instagram needs that Facebook doesn't**

- An Instagram **professional account** (business or creator) **linked to a Facebook Page** you manage. A personal Instagram account can't be posted to by the API. In the Instagram app: Settings, switch to a professional account, then link it to your Page (the menu names change, so look for "Account type" and "Linked accounts" or the Page's own Instagram settings).
- **More permissions** on the login: `pages_show_list`, `pages_read_engagement`, `instagram_basic` and `instagram_content_publish`. The **Connect with Instagram** button asks for exactly these. In Development mode they work for people who have a role on the app. If your app uses **Facebook Login for Business**, open the configuration you made for Facebook (the one whose ID is `Meta__LoginConfigId`), add the four Instagram permissions to it (and the Instagram account as an asset if the configuration offers one) and save it. One configuration can serve both buttons. The Instagram login uses the same return address as Facebook, so nothing new goes under Valid OAuth Redirect URIs.
- **A public address for the picture.** Instagram doesn't take an upload: it downloads the picture itself from a web address, and that address has to be reachable from the internet. SocialSphere runs on your computer, so run a tunnel that forwards to the API (port 5081) and tell the server its address:

  1. Start a tunnel, for example `cloudflared tunnel --url http://localhost:5081` or `ngrok http 5081`. It prints an `https://...` address.
  2. In `.env` set `Meta__PublicBaseUrl=https://that-address` (no path, no trailing slash) and restart the API (`start-dev.cmd`).
  3. Check it: open `https://that-address/api/health` in a browser. It should show `"api":"ok"`.

  Free tunnel addresses usually change every time you start the tunnel, so repeat steps 2 and 3 whenever it does. The **Social accounts** page says whether the public picture address is set, and the Instagram card warns when it isn't.

**Set up**

1. Follow *Posting live to Facebook* steps 1 to 4 (the same app, switch and plan). Then link your Instagram professional account to the Page, and add the Instagram permissions to the app's login configuration if you use one.
2. Start the tunnel and set `Meta__PublicBaseUrl` as above.
3. Open **Social accounts** and click **Connect with Instagram** on the Instagram card. Facebook asks you to approve SocialSphere: **tick the Page your Instagram account is linked to** (and the Instagram account if it asks). You land back on SocialSphere: one Instagram account is connected straight away, several show a short list (by `@username` and Page). The card should say **Live publishing**. **Set up manually** is still there (the Instagram account ID plus a user token; the server swaps it for a long-lived Page token the same way).

**How it works.** The server lists the Pages you shared together with the Instagram account linked to each, and keeps the one you pick. The Page's token is what Instagram's API accepts, so that is what is stored (encrypted), with the long-lived user token it came from. **Keeping it live** works exactly as described for Facebook (when you sign in, every few hours in the background, and **Verify connection**): if the Page token stops working, the server asks Meta for a new one using the kept user token and finds the same Instagram account again. If that Instagram account is no longer linked to any of your Pages, the card says so and you click **Reconnect with Instagram**. The 90-day limit on Meta's access to a person's data applies here too, and the card shows the date.

**What goes out.** A picture, a Reel, or a post with up to ten pictures and videos, with the caption (hook, caption, call to action and hashtags, as the preview shows), published in two steps: the server asks Instagram to prepare it, then publishes it. The result links to the post, and the **Publish log** keeps the link.

**The picture link.** For each live post the server makes a link like `https://your-tunnel/api/media/public/<ticket>/picture.jpg`. The ticket is signed by the server (with its own key, separate from the video play links), names **one picture of yours**, and stops working after 10 minutes (`Media__PublicLinkSeconds`). Nobody has to sign in to use it, so anyone who gets the link in those minutes can see that one picture, which is no more than Instagram is about to publish anyway. It can't open any other file, a video, or anything in your account, and a link for a video can't be used as a picture link. While a tunnel runs, **your whole API is reachable from the internet**. Everything else still needs a sign-in, but turn the tunnel off when you aren't posting, and set `Registration__Enabled=false` if you don't want strangers creating accounts through it.

**Rules the server checks before anything is sent to Instagram** (the post stays a draft with the reason):

| Rule | Why |
|---|---|
| The post needs a **picture or a video** | Instagram can't publish a text-only post |
| Pictures must be **JPEG** | Instagram only accepts JPEG for feed pictures. **Fix for Instagram** in the composer makes one from a PNG or WebP |
| Shape between **4:5 and 1.91:1** (square is fine) | Anything taller or wider is refused. The same button crops it, or puts it whole on a soft background |
| Videos **3 seconds to 15 minutes**, H.264 or HEVC, up to 100 MB here | Instagram's rules for Reels. The composer says what is wrong before you publish |
| At most **8 MB** | Instagram's limit |
| `Meta__PublicBaseUrl` set to an **https** address | Instagram has to be able to download the picture |

There is **no Instagram test post**: Instagram can't take a message without a picture, so check it by publishing a real post. Start with a throwaway account. If Instagram can't download the picture, the message says to check that the tunnel is running and that `Meta__PublicBaseUrl` is its current address, followed by Meta's own text.

## More than posting: comments, messages, Page details, statistics

Connecting an account asks only for what posting needs. Everything else is off until you press **Turn on** for it (on **Social accounts**, or right where it is missing), and Facebook then asks you to approve just that permission. The connection you have keeps working if you say no.

| Turn on | What it does | Permissions your Meta app needs |
|---|---|---|
| Comments (Facebook) | Read, answer, like, hide and delete comments, add a first comment | `pages_read_user_content`, `pages_manage_engagement` |
| Messages (Facebook) | Read and answer Messenger messages | `pages_messaging`, `pages_manage_metadata` |
| Page details and settings | Description, contact details, opening hours, profile picture, who can post, message and more | `pages_manage_metadata` |
| Cover photo | Change the Page's cover photo | `pages_manage_metadata`, `business_management` |
| Statistics (Facebook) | Real reach, views, engagement, followers | `read_insights` |
| Comments (Instagram) | Read, answer, hide and delete comments, first comment, comments on or off | `instagram_manage_comments` |
| Messages (Instagram) | Read and answer direct messages | `instagram_manage_messages`, `pages_manage_metadata` |
| Statistics (Instagram) | Real reach, views, engagement, followers | `instagram_manage_insights` |
| Delete posts (Instagram) | Delete a post, or delete it and post it again | `instagram_manage_contents` |

**Set up once.** In your Meta app, open the use case for your Page or Instagram and add the permissions above under its permissions list (the button is usually called **Add**). For people with a role on the app they then work straight away. If you turn something on and Facebook answers with an "Invalid Scopes" page, that permission isn't added to the app yet: add it and try again, nothing else is affected. If the app uses **Facebook Login for Business**, add the permissions to the configuration in `Meta__LoginConfigId` instead.

**Before other businesses can use it,** Meta has to approve each permission for your app (**App Review**), and the business behind the app has to be verified. Until a permission is approved, take its feature out of `Meta__Features` so customers don't see a button that can't work for them.

**What Meta doesn't let any app do,** and what SocialSphere does instead:

- **Change an Instagram profile** (name, bio, link, picture, settings). The Profiles page writes the bio with you, shows it in a preview, copies it, opens Instagram, and then checks the live profile until the new text is there. Tools that change it directly use unofficial ways that need your password and can get the account blocked, so SocialSphere doesn't.
- **Change an Instagram caption or picture** after posting. Use **Change it and post again**, or the Instagram app.
- **Publish stickers people tap** in a story.
- **Answer a message** more than 24 hours after the person's last one.

**Privacy.** Comments and messages are fetched when somebody opens the Inbox and are never saved; only the "done" marks are. An answer is sent only when somebody presses **Send**. AI suggestions are asked for one comment at a time. The public privacy policy describes all of this, so keep the two in step.

## Simulated and demo data

- **Publishing is simulated by default.** Real posting needs a verified account, the right permissions, `Meta__LivePublishingEnabled=true` and a plan that allows it (Enterprise or Organization; the Demo plan is always simulated), and the text must be your own, or text from the built-in sample writer that you confirmed when you published or scheduled it. Simulated publishes are labeled everywhere and logged. See *Posting live to Facebook*.
- **Billing is simulated.** Plan prices are for show. Nothing is charged and no payment details are collected anywhere.
- **Unconnected platforms** use a labeled sample profile ("DEMO CONTENT").
- **Seeded content and analytics** are marked as sample in the database (`IsSample`) and in the app (dashboard badges, calendar "Includes sample posts", "Sample analytics"). They never claim to come from a live account. Publishing for the demo user is always simulated.
- **Sample pictures** are illustrations that say "SAMPLE IMAGE" on them, not photographs of a real business.
- **A practice publish sends nothing at all**, whatever the post or story holds. The demo account has one labeled sample story.

## Git

This folder isn't a Git repository yet. To create one and make the first commit:

```bat
cd /d D:\TBS\SocialSphere
git init
git config user.name  >nul 2>&1 || git config user.name "Your Name"
git config user.email >nul 2>&1 || git config user.email "you@example.com"
git add .
git commit -m "SocialSphere AI: setup, schema, login, dashboard, content studio, composer, pictures, scheduling, calendar, analytics and growth advisor (steps 1-5)"
```

`.gitignore` already excludes `.env`, secrets, `node_modules`, build output, `App_Data` (encryption keys), uploads and IDE folders. No remote repository is created.

## The public website and customer-facing wording

**The public website.** Visitors who aren't signed in see a dark, full-width marketing site (it fills every screen from a 320 px phone to a 4K or ultra-wide monitor, with no white areas). Signed-in people who open `/` go straight to the dashboard, and can still read the other pages. It lives in `frontend/src/app/features/site/` and has these pages, all inside one shared header and footer (`site.layout.*`):

| Address | What it is |
| --- | --- |
| `/` | Home: a live "Try it right here" demo, email-first sign-up, a tour of real screenshots, how it works, feature tiles, Facebook and Instagram, plans, questions |
| `/features` | Eight feature sections with screenshots, plus the small things that save time |
| `/how-it-works` | The five steps from an idea to the comments under the post |
| `/facebook-instagram` | What works with Facebook Pages and Instagram professional accounts, how connecting works, and an honest list of what Facebook and Instagram allow |
| `/pricing` | The live plans from `/api/plans`, a side-by-side table (cards on phones) and plan questions |
| `/faq` | Searchable questions, filtered by topic |
| `/privacy` | The privacy policy (`features/legal/`), with a contents list |

How it works, in brief:

- **The demo is an example, and says so.** `parts/demo.component.*` writes a sample post in the browser (`parts/demo.copy.ts`); it does not call the AI and nothing is saved. The note under it says the real app writes up to four ideas from your own brief. If the visitor schedules it and clicks *Create my free account*, a changed business name is carried to the form.
- **Email-first sign-up.** The email box on the site hands the address to the sign-up page through a small in-memory service (`core/signup-seed.service.ts`), never the address bar or browser storage. `/register` also reads `?plan=` (Demo, Enterprise or Organization) as before.
- **Screenshots** are in `frontend/public/site/` (WebP, 1440 and 2880 px wide). They show a made-up example business ("Maple & Bean Coffee"), and the analytics ones are the app's own labeled sample data. To refresh them, run the app with sample data and replace the files keeping the same names; the crops on the home page are set with `ratio`, `fx`, `fy` and `zoom` on each `<s-shot>`.
- **Plans and prices are not written into the site.** Names, prices and limits come from `/api/plans` through `PlanStateService`, so changing them in the backend changes the site. If the list can't be loaded, the site shows a "Try again" message instead.
- **Fills every screen.** Everything is sized in `rem`, and the root size grows with the screen (see `html.s-dark` in `site.base.scss`, which also looks at the height so an ultra-wide monitor doesn't get oversized text). The full menu shows from 1200 px; below that there is a menu button, and phones get a Start free bar after scrolling.
- **Effects** (pointer spotlight, tilt, ripple, magnetic buttons, scroll reveal, parallax, the headline that swells towards the pointer, tabs with a wipe, animated questions) are directives in `site.directives.ts`. They are switched off or shown finished when the visitor's device asks for reduced motion.
- **Wording.** Pages only claim what the app does today, and say what Facebook and Instagram don't let any app do (tappable story stickers, changing an Instagram caption or bio). The analytics pictures show sample data and say so, and billing is in preview with nothing charged. "No card needed" should be revisited when billing goes live.
- **Component styles budget.** `angular.json` allows component styles up to 12 kB (warning) and 24 kB (error), because the site's base styles and demo styles are larger than the old 8/16 kB limits.
- The old single-page home (`features/landing/` and `public/landing/`) is no longer used and can be deleted.
- **When a feature changes, change these together:** `site.data.ts` (features, questions), `pages/platforms.page.*`, the privacy policy and this file.

**Messages customers see are plain; the detail goes to the log.** Anything shown to a customer (cards, banners, toasts, error answers from the API) avoids setting names, tokens, "Graph API", "simulated", "demo writer" and similar. Facebook and Instagram errors are translated in one place (`MetaGraphClient.FriendlyError`) by Meta's error code, and OpenAI failures in `OpenAiClient`. The real reason, including Meta's own message and trace ID, is written to the API log as a warning, so whoever runs the server can still find it. The troubleshooting table below lists what the customer sees next to what to check.

**Privacy policy.** A public privacy policy is at `/privacy` (`frontend/src/app/features/legal/`). It is part of the public website (linked from the footer, sign-in and sign-up) and is readable without signing in, so it can be given to Meta as the app's Privacy Policy URL (use the public address of your deployment plus `/privacy`). Before real customers use the service, fill in your company, address, contact email and privacy contact in `legal.config.ts`, and have the wording checked for the places you operate in. For Meta's **Data deletion instructions** field use the same address plus `/privacy#delete`.

**Administrator-only detail** (the publishing settings panel on *Social accounts*, account IDs, token and permission lists, and the manual token form) is shown only in development builds (`ng serve`), collapsed under "Advanced" on each card. A production build (`ng build`) hides it.

## Hosting on IIS

IIS runs both parts as **one website**: the frontend folder is the site, and the backend folder is an application called `api` inside it. So there is one address and one certificate, and the browser never has to talk to a second server.

| Folder | What it is |
|---|---|
| `publish\frontend` | The app's pages |
| `publish\backend` | The server. Its `.env` (settings) and `App_Data` (keys, uploaded pictures and videos) belong to this copy: back them up and keep them |

They can be moved anywhere; use the new paths below. `publish-iis.cmd` builds them again after a change. It takes the server offline while it copies, and keeps `.env`, `App_Data` and both `web.config` files.

**What the PC needs:** IIS, the .NET 8 (or newer) **ASP.NET Core Hosting Bundle** installed after IIS, and PostgreSQL. (PostgreSQL in Docker Desktop only runs once somebody has signed in to Windows.) For posts scheduled while nobody has the site open, also turn on **Application Initialization**: *Turn Windows features on or off*, Internet Information Services, World Wide Web Services, Application Development Features.

### 1. Settings

Copy your `.env` into `publish\backend`. In that copy:

- Set the address people open the site at: `Meta__AppUrl=https://localhost` (or your own domain).
- Delete the line `Meta__OAuthRedirectUri` if there is one. It would send people back to the old address after they log in to Facebook.

Then decide about the data:

- **Keep your accounts and posts:** leave the connection string as it is, and copy the folder `backend\SocialSphere.Api\App_Data\uploads` into `publish\backend\App_Data` so the pictures are there too.
- **Start clean (best for customers):** give the database a new name in the connection string, for example `Database=socialsphere_live`. The server creates it, if the database user is allowed to.

### 2. Certificate and permissions

Open **Windows PowerShell as administrator** and run this. It makes a certificate for `https://localhost` that this PC trusts, and lets IIS read the folders and save files:

```powershell
$cert = New-SelfSignedCertificate -DnsName "localhost", $env:COMPUTERNAME -CertStoreLocation Cert:\LocalMachine\My -FriendlyName "SocialSphere" -NotAfter (Get-Date).AddYears(5)
Export-Certificate -Cert $cert -FilePath "$env:TEMP\socialsphere.cer" | Out-Null
Import-Certificate -FilePath "$env:TEMP\socialsphere.cer" -CertStoreLocation Cert:\LocalMachine\Root | Out-Null
icacls "D:\TBS\SocialSphere\publish" /grant "IIS_IUSRS:(OI)(CI)RX" "IUSR:(OI)(CI)RX"
icacls "D:\TBS\SocialSphere\publish\backend\App_Data" /grant "IIS_IUSRS:(OI)(CI)M"
```

Other computers don't trust this certificate. See *On the internet* below for one that everybody trusts.

### 3. The website

In **IIS Manager**:

1. **Application Pools**, **Add Application Pool**: name `SocialSphere`, .NET CLR version **No Managed Code**. Then open its **Advanced Settings** and set **Start Mode** to `AlwaysRunning`, **Idle Time-out (minutes)** to `0` and **Regular Time Interval (minutes)** to `0`. Otherwise IIS stops the server when nobody visits, and scheduled posts wait.
2. **Sites**, **Add Website**: name `SocialSphere`, application pool `SocialSphere`, physical path `D:\TBS\SocialSphere\publish\frontend`. Binding: type **https**, port **443**, host name empty, SSL certificate **SocialSphere**.
3. Right-click the new site, **Add Application**: alias **`api`** (exactly this), application pool `SocialSphere`, physical path `D:\TBS\SocialSphere\publish\backend`.
4. Right-click `api`, **Manage Application**, **Advanced Settings**: set **Preload Enabled** to `True` (this is what needs Application Initialization).

### 4. Check it

Open `https://localhost/api/health`. It should say `"connected":true` and `"canSaveFiles":true`. Then open `https://localhost` and create an account. The demo account can't be used here (for a PC only you use, `Demo__Enabled=true` in its `.env` turns it back on).

### 5. Facebook and Instagram

- In your Meta app, add `https://localhost/api/accounts/facebook/connect/callback` under **Valid OAuth Redirect URIs** (your own address if you changed it).
- Click **Reconnect** on the Social accounts page. Saved connections are encrypted with keys that only the copy that made them has, so the hosted site can't use the ones from development.
- **Instagram** still needs a public address for pictures. Point the tunnel at the hosted site, `cloudflared tunnel --url https://localhost --no-tls-verify`, and put its address in `Meta__PublicBaseUrl`. With a domain of your own, use that and no tunnel.
- After changing `.env`, choose **Recycle** on the application pool.

### On the internet, with your own domain

- Point the domain at the server and open ports 80 and 443. Use a certificate that every browser trusts: a free one from Let's Encrypt (the Windows program **win-acme** gets it, adds it to IIS and renews it), or one you bought (IIS Manager, **Server Certificates**, **Import**).
- Set `Meta__AppUrl` and `Meta__PublicBaseUrl` to `https://your-domain`, and add its callback address in Meta.
- IIS can send `http://` visitors to `https://` by itself: [HSTS and redirect settings](https://learn.microsoft.com/en-us/iis/get-started/whats-new-in-iis-10-version-1709/iis-10-version-1709-hsts). Don't turn that on for `localhost`: browsers would remember it and might refuse `http://localhost:4200`.
- Use Windows Server or a hosting provider for customers. IIS on a desktop Windows answers only a few requests at the same time.

### `start-dev.cmd` next to the hosted site

They can run at the same time. On the same database, the hosted site sends the scheduled posts and the development server leaves them alone. But each account has one saved connection: if you reconnect Facebook or Instagram on `http://localhost:4200`, the hosted site loses it. Two databases avoid that.

If two copies of the server run at once, which IIS does for a moment whenever it recycles, only one of them sends scheduled posts (a PostgreSQL advisory lock), so nothing is posted twice.

## Troubleshooting

| Problem | Fix |
|---|---|
| `'ng' is not recognized` | Node is too old or packages are incomplete. Install Node 22.12+, then in `frontend`: `rmdir /s /q node_modules` and `npm install` |
| `NETSDK1045 ... does not support targeting .NET 10` | The project targets `net8.0`. Pull the latest `SocialSphere.Api.csproj` |
| The top bar says "Having trouble connecting" and a banner says "SocialSphere is having trouble right now" | The API is running but can't reach PostgreSQL. Start Docker Desktop, run `docker compose up -d`, and check `ConnectionStrings__Default` in `.env` matches `POSTGRES_*`. The API log has the database's own message |
| The same banner and the API log says "ConnectionStrings__Default is empty" | Create `.env` from `.env.example` and restart the API |
| Port 5432 already in use | You already run PostgreSQL locally. Use it, or set `POSTGRES_PORT=5433` and `Port=5433` in the connection string |
| Banner says "We can't reach SocialSphere right now" | The API isn't running or isn't reachable. Start it. The frontend expects it on port 5081 (`frontend/proxy.conf.json`) |
| Studio says "AI writing is unavailable right now" and shows sample content | The studio still works with the sample writer. The API log has a line starting "AI writing failed:" with the real reason (key rejected, no quota, wrong model, timeout). Check `OpenAI__ApiKey`, `OpenAI__Model` and your internet connection, then restart the API. The key itself is never logged |
| `Could not resolve "chart.js"` when the frontend starts | Packages are out of date. In `frontend`, run `npm install` (`start-dev.cmd` does this on its own when `chart.js` is missing) |
| Analytics says "The newest numbers are from ... days ago" | Sample analytics stop on the day they were created. Click **Reset demo data** on the dashboard |
| Advisor says "SocialSphere analysis (no AI used)" | Expected without `OpenAI__ApiKey`. With a key, the blue note says in plain words why the AI was not used (no data, unavailable, advice that failed the checks); the API log has the technical reason |
| Upload says "That file is too large" | The limit is 8 MB (`Media__MaxBytes`, at most 10 MB). Resize the picture and try again |
| Upload says "isn't a supported image" | Only JPEG, PNG and still WebP are accepted, judged by the file's contents. Re-save the picture in one of those formats |
| Upload says you reached the upload limit | Delete unused pictures, or switch to a bigger plan on **Plan & usage** (or raise `Media__MaxFilesPerUser` if you set it). Unused uploads older than 24 hours are cleaned up automatically |
| Video upload says "isn't a supported video" | Only MP4 and MOV are accepted, judged by the file's contents. Export the video as MP4 (H.264) and try again |
| Video upload says it is too large | The limit is the smaller of your plan's size (25 / 50 / 100 MB) and `Media__MaxVideoBytes` (default 100 MB, at most 200 MB). Compress or shorten the video. IIS has a limit of its own; the published `web.config` sets it just above 200 MB |
| A video uploads but won't play in the preview | Browsers preview H.264 reliably. The warning under the video names the codec. Re-export as H.264, or ignore it if you only need the cover |
| Video warning says the file isn't "web optimized" | Re-export with "fast start" or "web optimized" turned on. It is advice, not a block |
| Story says "Sample content from our writer" | Expected while AI writing is off (`OpenAI__ApiKey` not set) or when the AI failed. The note says which, and the API log has the reason. The AI chat then understands a short list of instructions and replies with examples to anything else |
| Story page or save fails right after updating the code | Restart the API: it adds the `stories` table and `posts.VideoPath` column at startup |
| A message says "Your Demo plan keeps up to ..." or "...upgrade to Enterprise" | A plan limit. Delete something, wait, or switch plan on **Plan & usage** (`/settings/plan`). Nothing is charged, and switching down never deletes your content |
| Register page says "New sign-ups are paused right now" | `Registration__Enabled=false` is set. Remove it (or set it to `true`) and restart the API |
| Register says "Too many accounts have been created from this network recently" | The per-IP limit (`Registration__MaxPerHourPerIp`, default 10 per hour) was reached. Wait an hour or raise it |
| A user's plan shows as Demo after updating the app | Expected for accounts created before plans existed, except the seeded demo account, which becomes Organization. Change it on **Plan & usage** |
| Scheduling says a time "doesn't exist" or "happens twice" | That wall-clock time falls in a daylight-saving change in the chosen zone. Pick a time outside the changeover hour |
| Calendar shows "Time has passed" on a scheduled post | The publisher sends posts within about 30 seconds of their time, so this means it is retrying after an error, was more than 12 hours late (the API was off), or `Publishing__BackgroundEnabled=false`. Check the Publish log, then **Publish now** or reschedule |
| **Publish now** says it will be a practice publish | It says why: sample text (tick "I've read this text and want it posted live" to send it live), the Demo plan, an account that isn't connected or needs attention, or `Meta__LivePublishingEnabled=false` |
| A scheduled post didn't go live and the Publish log says "Sample content" | The text came from the built-in sample writer (`OpenAI__ApiKey` isn't set, or OpenAI failed) and the box "I've read this text and want it posted live" wasn't ticked when it was scheduled. Open the post from the log, duplicate it, tick the box and schedule it again. Or change the words, or set an OpenAI key: then no tick is needed |
| A yellow bar says the server is still running an earlier version | The app updated itself and the API didn't. Run `start-dev.cmd` again and refresh the page |
| A post says "SocialSphere doesn't have permission to do that on Facebook" | Meta refused the request. The API log has Meta's own error code and message on a line starting "Meta answered". Usually the token lacks `pages_manage_posts`, belongs to another Page or was revoked. Click **Reconnect with Facebook** and keep every permission on |
| The Facebook card says "Your connection to Facebook has ended" | Meta says the saved token is dead and the server had no user token to make a new one from (or that one is dead too). Click **Reconnect with Facebook** on the card. Also check `Meta__AppId` and `Meta__AppSecret` are set: without them a token can't be renewed |
| The card says "Connecting Facebook isn't available right now" and the button is greyed out | `Meta__AppId` and `Meta__AppSecret` aren't set in `.env` (or the API wasn't restarted after setting them). The API log names the missing settings |
| Facebook shows a "URL Blocked" or "redirect URI isn't whitelisted" page | The callback address isn't in the Meta app's Valid OAuth Redirect URIs, or differs in any character. Add `Meta__AppUrl` + `/api/accounts/facebook/connect/callback` exactly (or your `Meta__OAuthRedirectUri`), and check Client OAuth Login and Web OAuth Login are on |
| Back on SocialSphere a message says it couldn't finish the Facebook login | The API log has the reason on a line starting "Connect with Facebook failed while": usually a wrong `Meta__AppSecret`, a return address that differs from the one in Meta, or Meta not reachable |
| "Facebook didn't share any Page with SocialSphere" | At Facebook's approval screen no Page was ticked, or the Facebook account doesn't manage a Page. Click **Connect with Facebook** again and tick the Page |
| The Facebook card says the connection "can't renew itself right now" | `Meta__AppId` and `Meta__AppSecret` aren't set in `.env`. Add them, restart the API and click **Reconnect with Facebook** |
| The Instagram card says "Connecting Instagram isn't available right now" | Same as Facebook: `Meta__AppId` and `Meta__AppSecret` aren't set in `.env` (or the API wasn't restarted after setting them) |
| "We couldn't find an Instagram account linked to the Page you chose" | Facebook shared your Page, but no Instagram account came back with it. Check, in this order: (1) at Facebook's approval screen you ticked the Page the Instagram account is linked to; (2) the Instagram account is a **professional** account (Settings, Account type) and is linked to that Page (Page settings, Linked accounts); (3) the Facebook account you log in with can perform tasks on that Page (Meta requires this for the Instagram account connected to it); (4) if the app uses Facebook Login for Business, its configuration includes the Instagram permissions and the Instagram account as an asset. The API log has a line saying which Pages Facebook shared (names and IDs, no tokens). To see exactly what Meta returns, open Graph API Explorer, pick your app and the same login, and call `me/accounts?fields=id,name,instagram_business_account`: if `instagram_business_account` is missing for the Page there, the problem is on Meta's side of the link, not in SocialSphere |
| "Some permissions were left out, so SocialSphere can't post to Instagram yet" | The login didn't grant `instagram_basic` or `pages_read_engagement`. Untick nothing at Facebook's screen. If the app uses Facebook Login for Business, add the four Instagram permissions to the configuration in `Meta__LoginConfigId` |
| The Instagram card or a post says "Live Instagram posting isn't available right now" | Instagram downloads pictures from the internet and `Meta__PublicBaseUrl` isn't set (or isn't an https address). Start a tunnel to port 5081, set `Meta__PublicBaseUrl` to its https address in `.env` and restart the API (see *Posting live to Instagram*). The API log says so too |
| Instagram says "couldn't load the picture for this post" | The tunnel isn't running, or `Meta__PublicBaseUrl` isn't its current address (free tunnels change address on every start). The API log has a line saying so. Open `Meta__PublicBaseUrl` + `/api/health` in a browser to check, fix `.env` and restart the API |
| Instagram says it needs a JPEG, or the picture is too tall or wide | Live Instagram posts take JPEG pictures between 4:5 and 1.91:1. Press **Fix for Instagram** under the pictures in the composer and save the post |
| **Turn on** leads to a Facebook page that says "Invalid Scopes" | The permission isn't added to your Meta app yet. Add it to the app's use case (see the table in *More than posting*) and press **Turn on** again. Your connection and everything that was on keeps working |
| **Turn on** comes back and the feature is still off | If `Meta__LoginConfigId` is set, Facebook asks only for what is in that configuration, so its window never showed the new permissions. Add them there: your Meta app, **Facebook Login for Business**, **Configurations** (and to the app's use case first). The card on **Social accounts** lists exactly what is missing (in development builds), and so does a warning in the API log. Without a configuration, the permission was left off at Facebook's approval screen, or it isn't in a use case of your app yet. Facebook gives all the permissions a configuration asks for, or none |
| You can see a Facebook post or reply that SocialSphere made, but other people can't | Your Meta app is still in Development mode (its dashboard says "Development" or "Unpublished"). Meta shows what such an app creates only to people with a role on it. While you test, give the other person the **Tester** role under **App roles** (for an app in a business portfolio, in Business settings). For everybody else, publish the app: fill in the privacy policy address, the data deletion address and the category under **App settings**, **Basic**, then choose **Publish**. The addresses have to be public, so `localhost` doesn't work. Meta recommends App Review first |
| The Inbox shows comments without a name | Facebook and Instagram leave out the name when the person's privacy settings or your app's access level don't allow it |
| Statistics stay empty for Facebook | Facebook gives daily numbers only for Pages with at least 100 likes. The numbers of each post still show |
| A video stays on "Instagram is preparing the video" | Instagram converts every video before it can go up. After `Meta__VideoWaitSeconds` (10 minutes) it gives up and says so, and the post is a draft again |
| The publish log says **Please check** | The connection was lost at the moment the post went up, so it may be there. Look on Facebook or Instagram before you publish it again |
| The Instagram card says "isn't linked to a Facebook Page you manage any more" | The Instagram account was unlinked from the Page, or the Page wasn't ticked at login. Link it again in Instagram, then click **Reconnect with Instagram** and tick the Page |
| **Publish now** is greyed out | Save your changes first. For Instagram, add a picture |
| Login page says "The demo account isn't ready yet" | The API couldn't reach PostgreSQL at startup, so nothing was seeded. Fix the connection, then restart the API (or run it with `--reset-db`) |
| "Your sign-in is no longer valid" after restarting | `Jwt__SigningKey` isn't set, so the API used a temporary key. Set it in `.env` to keep logins across restarts. It also appears after `--reset-db` if a different user was signed in |
| A card says the connection "needs to be set up again" | Encryption keys belong to one copy of the server (`App_Data/keys`), so a token saved by another one can't be read: another machine, or development and the hosted site. Click **Reconnect** |
| A scheduled post came back as a draft and the Publish log says the connection "has ended" or "needs to be set up again" | The account was connected when you scheduled it and wasn't any more when its time came. Click **Reconnect** on the Social accounts page and schedule it again |
| IIS: **HTTP Error 500.19** | IIS can't read a `web.config`. Code `0x8007000d`: the ASP.NET Core Hosting Bundle is missing or was installed before IIS, so run its installer again (Repair). Code `0x80070021`: run `%windir%\system32\inetsrv\appcmd unlock config -section:system.webServer/handlers` as administrator |
| IIS: **HTTP Error 500.30**, **500.31** or another 500.3x | The server didn't start. Look in Event Viewer, Windows Logs, Application, or turn on `stdoutLogEnabled` in the backend's `web.config` and look in `App_Data\logs` |
| IIS: `https://localhost/api/health` opens the app or a 404 page | The application inside the site isn't called `api`, or its physical path isn't the backend folder |
| IIS: health says `"connected":false` | PostgreSQL isn't running, or the connection string in `publish\backend\.env` is wrong. `"configured":false` means that the `.env` isn't in that folder |
| IIS: health says `"canSaveFiles":false`, or people are signed out after every restart | IIS may not write to `publish\backend\App_Data`. Run the second `icacls` line from *Hosting on IIS* again |
| IIS: **HTTP Error 401.3** or 500.19 with `0x80070005` | IIS may not read the folders. Run the first `icacls` line from *Hosting on IIS* again |
| IIS: opening pages works, but saving or deleting gives error 405 | The Windows feature **WebDAV Publishing** is on and refuses it. Turn it off |
| IIS: scheduled posts only go out after somebody opens the site | Set **Start Mode** to `AlwaysRunning`, **Idle Time-out** to `0` and **Preload Enabled** to `True`, and turn on the Windows feature **Application Initialization** |
