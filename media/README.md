# Sprout media kit

Everything for showing Sprout to people: the pitch, the messages, post outlines and
the pictures. The front page ([`README.md`](../README.md)), social posts and any
slide deck should all tell the same story, so they all start here.

- [The pitch](#the-pitch)
- [The story, beat by beat](#the-story-beat-by-beat)
- [Key messages](#key-messages)
- [What we can and can't say](#what-we-can-and-cant-say)
- [Voice](#voice)
- [Post outlines](#post-outlines)
- [The pictures](#the-pictures)
- [Still to make](#still-to-make)
- [GitHub page settings](#github-page-settings)

## The pitch

**Who it's for** (a first guess, to be confirmed): people who keep a lot open on a
Windows PC, such as developers, students and anyone with thirty browser tabs, who
notice the PC getting slow but don't want to live in Task Manager.

**One line**

> Sprout is a little plant in your Windows tray. Its mood shows how your PC is doing.

**One breath** (about 30 words)

> Sprout is a little plant that lives next to your clock. When your PC struggles, it
> shows it, names the app behind the problem and offers a fix. It always asks first.

**Short** (about 60 words)

> Your PC gets slow and you never quite know why. Sprout is a small potted plant in
> the Windows tray whose mood is your PC's health: wilted when memory runs out,
> scorched when the processor is flat out, drowsy on a low battery, root-bound when
> the disk is full. It names the app responsible and offers a fix, and nothing
> happens until you say yes.

**Long** (about 120 words)

> Most of us find out the PC is in trouble when it is already crawling, and then
> stare at Task Manager guessing which of two hundred processes to blame. Sprout
> turns all of that into one glance. It is a small potted plant that lives in the
> Windows tray, and its mood is your PC's health. Click it and it tells you in a
> sentence what is wrong and which app is behind it. Ask "Why?" and it shows the
> real numbers. Press Fix and it tells you exactly what will happen and what could be
> lost, then waits for your yes. It has no account and no tracking, needs no
> administrator rights, and everything it remembers stays on your PC. Look after
> your PC and the plant grows.

## The story, beat by beat

Use these beats in this order for a README, a thread, a video or a deck. Each beat
is one screen, one slide or one post.

| # | Beat | Say | Show |
|---|---|---|---|
| 1 | The problem | Your PC gets slow and you don't know why. | (text only, or a busy Task Manager you draw yourself) |
| 2 | Meet Sprout | A little plant that lives next to your clock. | `hero-light.png` |
| 3 | Its mood is your PC | Five moods, one for each kind of trouble. | `social/moods-square.png` |
| 4 | Glance | One click: what's wrong, in a sentence. | `screenshots/flyout-wilted-light.png` |
| 5 | It names the app | Not "memory is high" but "this app is using the most". | `screenshots/flyout-scorched-dark.png` |
| 6 | Ask why | Real numbers, the limit, and how long. | `screenshots/flyout-why-dark.png` |
| 7 | It asks first | What will happen, what could be lost, then your yes. | `screenshots/confirm-restart.png` |
| 8 | It remembers the week | A timeline, and who caused the trouble. | `screenshots/report-window-dark.png` |
| 9 | It grows with you | Seed to bloom in about a month. Never dies, never guilt-trips. | `growth-light.png` |
| 10 | It keeps to itself | No account, no tracking, no administrator rights. | (text only) |
| 11 | Get it | One installer from the Releases page. | link |

A short post uses beats 2, 3, 7 and 11. A thread or a deck uses all of them.

## Key messages

Lead with the first three. Each one has something on screen that proves it.

1. **One glance instead of a dashboard.** The plant's mood is the status report.
   Proof: the five moods and the flyout.
2. **It names the app.** Sprout says which app is behind the problem.
   Proof: the flyout's "BigBrowser is using the most".
3. **It always asks first.** No automatic quitting, killing or deleting. Every fix
   says what will happen and what could be lost.
   Proof: the confirm dialogs.
4. **It keeps to itself.** No account, no telemetry, no network calls, no
   administrator rights. It never opens your files, only adds up their sizes.
   Proof: the promises in the README, and the code is public.
5. **It's kind.** The plant never dies and never guilt-trips. It grows when the PC is
   looked after.
   Proof: the growth stages.

## What we can and can't say

Say only what is true today. When one of these changes, update this list, the
README and any pinned post in the same change.

| Say | Don't say (yet) |
|---|---|
| "The code is public on GitHub." | "Open source". The repository has no licence file yet. |
| "No account, no telemetry, no network calls." | Anything that sounds like a security or antivirus product. |
| "Built to be light on the PC it watches." | A number for its processor or memory use. It hasn't been measured over a long run. |
| "Heat is worked out from how busy the processor is." | "Shows your temperature". Windows gives no dependable reading without administrator rights. |
| "An early preview." | "Stable", "finished" or a version 1.0. |
| "Original character and art, inspired by the idea of a macOS app." | The other app's name, its character names or a side-by-side comparison. |
| Quotes, stars and download counts that really exist and can be linked. | Made-up reviews, rounded-up counts, "loved by thousands". |
| "The installer isn't code-signed yet, so Windows will warn about it." | Nothing. Say this up front wherever the download is linked. |

Also: "Sprout" is a working name. Before any real promotion, check that the name is
free to use for software, and decide whether it stays.

## Voice

- Plain words, short sentences. Say "memory", "disk" and "processor", not "RAM
  pressure" or "I/O".
- Warm, never cute at the reader's expense. The plant can be drowsy; the reader is
  never lazy.
- No fear. Never "your PC is at risk". Sprout is calm, so the posts are calm.
- No hype words: no "revolutionary", "blazing", "game-changing", "AI-powered".
- Show, don't claim. A screenshot of the confirm dialog beats the word "safe".
- Every picture of the app is simulate mode with made-up apps and numbers, and says
  so when it could be mistaken for a real PC. Never post a picture of a real
  desktop, taskbar or app list.

## Post outlines

These are outlines, not finished posts. Write each one fresh in your own voice.

### Short post (X, Bluesky, Mastodon, Threads)

1. Hook: the problem in one line, or the plant in one line.
2. What it does, in one sentence. End on "it always asks first".
3. Picture: `social/moods-square.png`, or the flyout and confirm dialog side by side.
4. Link to the repository.

> Example shape: "I made a little plant that lives in the Windows tray. When my PC
> struggles, it wilts, tells me which app is to blame and offers to fix it. It
> always asks first. [link]"

### Thread or carousel (5 posts or slides)

| Post | Beat | Picture |
|---|---|---|
| 1 | Meet Sprout (beats 1 and 2) | `social/social-preview.png` |
| 2 | Five moods (beat 3) | `social/moods-square.png` |
| 3 | Glance and why (beats 4 to 6) | `screenshots/flyout-wilted-light.png` + `screenshots/flyout-why-dark.png` |
| 4 | It asks first (beat 7) | `screenshots/confirm-restart.png` |
| 5 | It keeps to itself, and where to get it (beats 10 and 11) | `hero-light.png` + link |

### Longer post (Reddit, Hacker News "Show", a blog, LinkedIn)

1. Why you built it: the moment the PC crawled and Task Manager didn't help.
2. What it is: the short pitch.
3. How it behaves: glance, why, fix, with two or three pictures.
4. The rules it keeps: asks first, protected apps, private, no administrator rights.
5. What's honest: early preview, unsigned installer, heat is an estimate, what's
   still to come (copy from the README's "Where it stands").
6. Ask for one thing: try it and say what it got wrong about your PC.

Communities for makers dislike adverts and like honesty. Lead with the build story
and the limits, answer every comment, and don't post the same text in several
places on the same day.

### Short video or GIF (15 to 20 seconds, not recorded yet)

Record in simulate mode at 100% scale, light theme, with a plain desktop background.

1. (0 to 3 s) The tray icon, thriving. Caption: "This is Sprout."
2. (3 to 7 s) It wilts. Click it: the flyout names the app.
3. (7 to 11 s) Press Why?: the numbers appear.
4. (11 to 16 s) Press Restart: the confirm dialog. Caption: "It always asks first."
5. (16 to 20 s) Back to thriving. Caption: "A little plant for your PC." and the link.

## The pictures

```
media/
  README.md                 this file
  hero-light.png            README banner (3200 x 1120, shown at 880 wide)
  hero-dark.png             the same for dark pages
  growth-light.png          Seed, Sprout, Sapling, Bloom strip
  growth-dark.png
  moods/                    one sprite per mood at 4x (128 x 128), transparent
  social/
    social-preview.png      1280 x 640: GitHub's link preview, and X, LinkedIn, Discord cards
    moods-square.png        1080 x 1080: "One plant, five moods", light
    moods-square-dark.png   the same, dark
  screenshots/
    flyout-<mood>-<light or dark>.png   the flyout in each mood (528 wide)
    flyout-why-dark.png                 the flyout with Why? open
    confirm-<fix>.png                   one confirm dialog per kind of fix
    confirm-every-fix-light.png         all seven side by side
    nudge-wilted.png, nudge-scorched.png, nudge-daily-recap.png
    report-window-dark.png              the report as a real window
    report-week-light.png               the whole report, full length
    settings-top-light.png, settings-light.png
    welcome-1.png, welcome-2.png, welcome-3.png
  tools/
    make-banners.js         draws the banners and social images from the sprites
```

Where they come from:

- **Banners and social images** are drawn by `tools/make-banners.js` from the
  sprites in [`work/assets/sprites`](../work/assets/README.md). To change the words
  or colours, edit the script and run `node media/tools/make-banners.js` (needs Node
  with Playwright, and the Inter font). Don't edit those PNGs by hand.
- **Screenshots** are pictures of the app in simulate mode (`Sprout.exe --simulate`,
  or `--snapshot <folder>` to save a set), cut to one window each. When the app's
  look changes, take them again and replace the files under the same names so the
  README keeps working.
- **New sizes** for a platform go in `social/`, named for what they are
  (`story-1080x1920.png`), and get a line here.

Sizes that are worth having:

| Use | Size | Have it? |
|---|---|---|
| GitHub social preview, link cards | 1280 x 640 | yes |
| Square post (Instagram, LinkedIn, X) | 1080 x 1080 | yes |
| Vertical story or short video | 1080 x 1920 | not yet |
| Video thumbnail | 1280 x 720 | not yet |
| App icon, large | 512 x 512 | not yet |

## Still to make

- A short screen recording or GIF (outline above). It needs recording on Windows.
- One picture of Sprout on a real taskbar, on a clean test desktop with nothing
  personal in view.
- A licence, if the project is to be called open source.
- A decision on the name.
- A vertical image and a video thumbnail, once there is a video.

## GitHub page settings

These live in the repository's settings on github.com, not in a file.

- **Description:** A little plant in your Windows tray whose mood shows how your PC
  is doing. It names the app behind a problem and always asks before fixing anything.
- **Topics:** `windows`, `system-tray`, `pc-health`, `system-monitor`, `desktop-pet`,
  `virtual-pet`, `pixel-art`, `wpf`, `dotnet`, `csharp`, `privacy`, `mcp`
- **Social preview:** Settings, General, Social preview, then upload
  `media/social/social-preview.png`. This is the picture shown when the link is
  pasted into a chat or a post.
