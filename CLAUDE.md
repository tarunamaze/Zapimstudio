# Zapim Studio — project brief

Internal multi-brand marketing portal: AI plans, writes and designs social posts; people review and approve; posts publish
through Metricool or direct platform tokens. ASP.NET Core 10 minimal API (`Program.cs`), EF Core on SQL Server (SQLite
locally), plain HTML/CSS/JS front end in `wwwroot` (no build step). See `README.md` for features and configuration.

## Live deployment
- URL: https://zapimmarketing.duckdns.org (DuckDNS, Let's Encrypt via win-acme). Sign-in only works over HTTPS.
- Server: Windows, IIS site `zapimmarketing` on 169.58.88.219 (same box as HRMS and SalaryBridge). Site folder
  `C:\inetpub\wwwroot\zapimmarketing`, data folder `C:\ZapimMarketingData` (assets, Data Protection `keys`, and the
  encrypted `metricool.json`, `openai.json`, `link-tracking.json` settings). Back up the data folder with the database.
- Database: SQL Server default instance, database `ZapimMarketing`, connection as `sa` (set in
  `appsettings.Production.json` in the site folder; never in Git).
- First admin: `admin@zapim.com` (password set on the server by the owner; there is no password-reset flow yet).
- Live publishing is ON: `web.config` sets the environment variable `Publishing__Enabled=true` (overrides
  `appsettings.Production.json`). To pause it, set it to `false` and publish again.

## Deploying
- Publish with `.\deploy\iis\publish.ps1`: Web Deploy as `Administrator` to https://169.58.88.219:8172 using
  `Properties/PublishProfiles/zapimmarketing.pubxml`; it prompts for the password and checks `/health`. Run it in a
  terminal the user can type into, and let the user type the password; never ask for it or handle it.
- `web.config` in the project removes IIS WebDAV (otherwise PUT/DELETE return 405 on the server). Keep it.
- Static files are served with `Cache-Control: no-cache`, so a normal reload picks up a new version.
- After publishing, check the live site serves the change (e.g. `curl` `/app.js` for a new function name).
- One-time server setup is `deploy/iis/setup-server.ps1` (see `deploy/iis/README.md`); already done on this server.

## Git
- Repo `tarunamaze/Zapimstudio`; work branch and default branch: `claude/eager-ritchie-rhccnc`.
- The GitHub login used here lacks the `workflow` scope, so commits touching `.github/workflows/` are rejected on push.
  Keep the workflow commit last and push `HEAD~1`, or run `gh auth refresh -h github.com -s workflow` first.
  One local-only commit ("Skip the self-hosted deploy job until ZAPIM_SITE_PATH is set") may not be on GitHub yet.

## Verifying changes
- `dotnet build`, `node --check wwwroot/app.js wwwroot/autopilot.js`, `python3 tests/smoke.py` (142 checks). The smoke
  test runs the app on a temporary SQLite database with a local stand-in server for Metricool, OpenAI (text and images)
  and a brand website; it never calls real services.
- For UI checks, run the built dll with `AI__BaseUrl`/`Metricool__BaseUrl` pointing at a local stand-in (import
  `FakeMetricool` from `tests/smoke.py` and serve it) and drive the browser.

## How things work (non-obvious)
- Schema is created with `EnsureCreated`, which never alters existing tables: avoid schema changes. New data has gone
  into existing columns (e.g. a draft's suggested publish time is `Post.ScheduledAt` while not Scheduled; a brand's
  Metricool mapping is a `SocialAccount` with Platform `Metricool`) or into encrypted JSON files in the storage
  folder (`SavedSettings<T>`).
- Brand context: `Services/ZapimContext.cs` (Zapim, written from zapim.com) and `Services/BrandPresets.cs`
  (Vesper Telecom, Welco Infotech). Created once at startup, never recreated or overwritten. They list only facts each
  website states; the AI is told never to invent statistics, customers or prices.
- AI: `Services/ContentService.cs` (OpenAI Responses API with strict JSON schemas; plans over weeks or on specific
  dates, single posts, carousels, SEO articles, repurposing a page). The server re-validates everything the AI returns
  (channels, dates, layouts, times).
- `Services/PageFetcher.cs` reads only https pages on the brand's own host, from public IPs checked at connect time.
- Channels: LinkedIn, Instagram, Facebook, and Google (Google Business Profile, Metricool only). LinkedIn carousels are
  PDFs built in the browser (`makePdf` in `wwwroot/app.js`).
- UTM tags are added in `Publisher` when a post is sent (`Services/LinkTracking.cs`); stored captions stay clean.
- Theme follows zapim.com: `#0038C9`, blue gradient buttons, violet-pink accents, Plus Jakarta Sans + Inter
  (self-hosted in `wwwroot/fonts`).
- One post can go to several networks: `Post.Platform` is comma-separated ("LinkedIn,Instagram,Facebook"; `Post.Networks`).
  One caption serves all; `Rules.NetworkCaption` (and `networkCaption` in `wwwroot/autopilot.js`, keep them in step)
  adapts it per network when sent: Instagram links become "Link in bio", Google drops hashtags and is cut to 1,500.
  Per-network results are JSON in `Post.RemoteId` (`Post.Deliveries`: sent / live / failed / unknown, Metricool id,
  public link); older posts hold a single remote ID there. Metricool gets one scheduler post per network. "Retry"
  resends only networks without sent/live.
- Autopilot (`Services/Autopilot.cs`, Settings → Autopilot): a worker writes posts with premium creatives into each
  enabled brand's free posting slots (days × times in the chosen time zone, `AheadDays` ahead) once a day at `WriteAt`,
  or on "Run now", status InReview. Autopilot posts have `CreatedBy = -1` (`Post.AutopilotUser`; 0 is the starter
  drafts) and keep their slot in `ScheduledAt`. Approving one books it into its slot (next free one if passed) when
  publishing is on; otherwise the worker books approved ones once it is turned on. Settings in `autopilot.json`, working
  state (runs, monthly image spend, topics used, per-post kicker/art direction) in `autopilot-state.json`, both in the
  storage folder. Saved settings start paused; nothing is written until an admin turns it on or presses Run now.
- Premium creatives: GPT image artwork (default `gpt-image-2.6-flare`; gpt-image-1 was shut down 23 Oct 2026) (high quality, counted at $0.17 against the monthly budget) composed on the
  server with SkiaSharp (`Services/Creative.cs`) into a 1080×1080 JPEG with headline, eyebrow, logo chip and website as
  real text; fonts are static files in `Fonts/` (woff2 in wwwroot can't be used by Skia).
- Design styles (Design styles page, `Services/DesignStyles.cs`, `wwwroot/design-styles.js`): per-brand saved image
  styles in `design-styles.json` (storage folder): style rules, "never" notes, up to 8 theme designs/reference images (brand
  assets). Styled images go through OpenAI `images/edits` with the pictures as JPEG data URLs (shrunk to 1024 px);
  layout `overlay` = AI art + `Creative.Compose` text, `full` = AI draws the whole post. "Describe from images" sends
  them to the text model (Responses API `input_image`). Autopilot uses ticked styles (`DesignStyleIds`), least-used
  first; the style used is kept per post in `autopilot-state.json`. Not model training: OpenAI has none for images.
- Master prompt (Design styles page, top panel): per-brand art direction in `design-master.json` (`DesignStyles.Master`),
  added by `ContentService.MasterBrief` to every premium/AI image of the brand (styled or not) and passed to Autopilot's
  art direction as `visualBrief`. With a master prompt the default palette line is dropped. All image prompts also carry
  `DesignerLook` (designer-made, no hacker/neon/robot sci-fi). Styled images treat attached pictures as a style guide only.
- Image style "ai" (AI-designed post): a random text layout per post (`Creative.Layouts`: left, right, top, card, bottom);
  the AI is told which area to keep calm (`LayoutBrief`), the text area gets a soft lavender tint (not white); `Creative.ComposeClean`
  also varies per post the accent (button / small label above / none) and the headline emphasis (gradient line + underline,
  gradient line, highlighter, gradient box, dark with bar above);
  sets one logo, a tight heavy headline (Plus Jakarta, -3% tracking; last line in a brand-purple gradient with a curved
  underline), a gradient pill button with the
  eyebrow, and a footer with phone, website and email in black icon circles (phone/email saved with the master prompt). Prompts end with `NoMarks`
  (no logos, wordmarks or text anywhere, incl. clothing) so the AI never adds a second logo.
- Scheduling: one post per brand per minute (`AutopilotService.Clash` on scheduled/sending/sent posts; 409 otherwise);
  several per day are fine. Scheduled posts can be rescheduled ("schedule" action on a Scheduled post; they are only sent
  when due). Autopilot `Book` and restoring an archived Autopilot post move to the next free slot instead of taking a held one.
- Every composed post carries the same contact footer (`Creative.DrawFooter`: phone, website, email from the master prompt):
  "ai" and styled "overlay" posts use `ComposeClean`; styled "full" posts get it stamped on by `Creative.WithFooter` (the AI is
  told to leave the bottom 12% empty and draw no contact details); the older "art" layout shows it in white. Autopilot `VisualMix`
  (mix/people/graphic): `ContentService.PickVisual` gives each post a random cast, place and shot, or a graphic idea, passed to
  the copy (`visualType`) and the image. Topic rotation is a round robin (`AutopilotStateData.TopicOrder`).
- Metricool also feeds: live confirmation (`GET /v2/scheduler/posts/{id}` every 10 minutes for 7 days after sending),
  and Reports → Social analytics (`/v2/analytics/timelines`, `/v2/analytics/brand-summary/posts`,
  `/v2/scheduler/besttimes/{network}`). The full spec is at https://app.metricool.com/api/swagger.json.

## Open items
- Not yet tried live: a LinkedIn carousel and a Google Business post through Metricool; plans, articles, Autopilot
  and premium creatives with the real OpenAI key; Metricool analytics and live confirmation with the real account
  (response shapes follow the swagger spec, not yet a real response).
- Before Autopilot posts go out: set `Publishing.Enabled` true and `PublicBaseUrl` to the https site address on the
  server (Metricool downloads images from `/media/{id}`), then turn Autopilot on.
- Upload each brand's logo (Brands); remove `Bootstrap.Password` from the server's `appsettings.Production.json`.
- welcoinfotech.com has an expired HTTPS certificate and leftover template text.
- Ideas raised but not built: password reset, video posts, Instagram carousels, Metricool inbox (comments/messages),
  competitor tracking, daily email to approvers.

## Website connection (in progress)
- Studio is taking over managing zapim.com (a Laravel site; source in the parent folder, `D:\Zapim Website`), in steps:
  1. connection + Website dashboard (done), 2. blogs (done), 3. SEO (done), 4. news (done), 5. forms/enquiries (done),
  6. team (done). Still open: retiring the site's old `/admin` panel (only with the owner's go-ahead) and going live.
- Team page: Website page → "Team page" tab (named so to avoid confusion with Studio's own Team page). Members show on
  About us, newest first, when status is `active`; photos in `public/team-uploads`; SVG photos are refused.
- Forms: the site's contact/demo/partner handlers (`WebController`) now also save each submission through
  `App\Support\Enquiries::save` (only into columns the table has; never blocks the CRM/email). Times are saved as UTC
  `Y-m-d H:i:s`. Website page → Forms tab lists, searches, views, deletes and exports CSV (formula-like cells prefixed).
  Testing a form locally calls the real CRM unless `Http::fake()` is used.
- News: Website page → News tab. Items link to outside articles (unique link, ignoring a trailing slash); "Fill in from
  link" reads the article's title/publication/summary/picture through the site (`/api/studio/news/preview`, public
  http(s) hosts only). Unlike blogs, news with no status is shown (`NewsModel::active`), and new items are shown.
- SEO: Website page → SEO tab. The site reads `seo_tbl` by a fixed page ID per page (`WebController`); the page list is
  `Studio/SeoController::PAGES`. Without a row, a page shows its template's fallback: a generic site title on some pages,
  no title or description at all on others (the API reports which as `fallback`).
- Blogs: Website page → Blogs tab (list, editor with its own toolbar, cover upload, publish/unpublish, delete) and
  "Send to website" on Blog & SEO articles (creates a draft). The site applies the old admin's rules (unique slug, cover
  in `public/blog-uploads`, only status `active` is shown) and strips scripts/event handlers from content. Studio's CSP
  allows `img-src https:` (plus localhost in Development) so website images show in Studio.
- Websites are per brand: only Zapim's is connected for now; other brands' sites come later, once their code is
  available (they need the same `/api/studio` API, or an equivalent plugin for non-Laravel sites).
- The website exposes `/api/studio/*` (`routes/api.php`, `app/Http/Controllers/Studio/`), guarded by
  `Authorization: Bearer <STUDIO_API_KEY>` (`config/studio.php`, middleware `studio.key`). In Studio a brand's connection
  is its `SocialAccount` with Platform `Website` (ExternalId = address, key encrypted; `Services/Website.cs`), set up
  under Accounts. Studio calls sites from the server only; Website pages are admin-only.
- The live site caches config (`bootstrap/cache/config.php`): after adding `STUDIO_API_KEY` run `php artisan config:cache`.
- Locally the site runs in Docker (`D:\Zapim Website\.localdev`, http://localhost:8088); its database is rebuilt from the
  code, so live column names are unconfirmed. Its session cookie is `zapim_local_session` (SESSION_COOKIE in
  docker-compose) because a stale secure `zapim_session` cookie for localhost made every form fail with CSRF 419.
