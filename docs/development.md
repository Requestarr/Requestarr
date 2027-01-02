# Development

## Local build

Prerequisites: .NET SDK 10 (`global.json` accepts 10.0.100 or any later 10.0 feature band), and Node 24. There is no global yarn; `npx yarn@1.22.22` works.

```bash
npx --yes yarn@1.22.22 install --frozen-lockfile
npx --yes yarn@1.22.22 build --env production          # web UI -> _output/UI
dotnet build src/Requestarr.sln -c Debug -p:Platform=Windows
_output/net10.0/Requestarr.Console.exe -nobrowser -data=C:\path\to\data
```

On Linux or macOS, use `-p:Platform=Posix` and run `_output/net10.0/Requestarr`.

The app listens on http://localhost:9797.

**The container image from source,** in the repository's folder:

```bash
docker build -f docker/Dockerfile -t requestarr:local .
```

Then follow [Install](setup-guide.md#2-install) with `requestarr:local` as the image. A build of your own has no built-in key for The Movie Database.

## Tests

Every test, as the full suite runs them (which tests run when: [Continuous integration](#continuous-integration)):

```bash
cd _tests/net10.0
dotnet test Requestarr.Api.V1.Test.dll Requestarr.Common.Test.dll Requestarr.Core.Test.dll Requestarr.Host.Test.dll \
  "--filter:Category!=ManualTest&Category!=LINUX&Category!=IntegrationTest&Category!=AutomationTest"
```

On Linux, add `Requestarr.Mono.Test.dll` (the Linux platform code the image runs) and swap `LINUX` for `WINDOWS`. GitHub runs them on Linux only; the few Windows-only tests (category `WINDOWS`) run only here, on Windows.

Test projects, one folder each under `src/`, with namespaces that follow the folders (`Requestarr.Core.Test.Requests`):

- `Requestarr.Core.Test`: Requestarr's rules and the base code it runs on (database, configuration, messaging, health checks, providers), grouped by behavior.
- `Requestarr.Common.Test`, `Requestarr.Host.Test`, `Requestarr.Api.V1.Test`: the shared, host and web code.
- `Requestarr.Mono.Test`: the Linux platform code; it runs on Linux only.
- `Requestarr.Test.Common`: the test base classes. `Requestarr.Test.Dummy`: a stand-in process for the process tests.

Tests of inherited code Requestarr doesn't run (release parsing, the self-updater, the Windows and macOS platform code, error reporting) were removed; the code stays. A Servarr test brought in later needs its namespace changed to the folder it lands in.

## Clean code

Requestarr's code is written to be read and reviewed by people. These standards hold for every change; checks in the build enforce what a tool can see, and review covers the rest. Follow the surrounding code's style (Servarr's conventions in the backend, the web app's existing patterns) rather than a textbook, and don't split code into layers or tiny functions just to meet a number.

| Standard | Limit | Checked by |
|---|---|---|
| **No unused code**: functions, classes, fields, parameters, locals, imports, exports, files, packages | none | C#: IDE0051, IDE0052, IDE0060, CA1823 and Sonar's S1144, S1172, S1481, S4487 (private members, parameters, locals); unused public members: below. Web: ESLint's unused-variable rules and TypeScript's unused locals and parameters; knip for files, exports and packages |
| **One thing per function** | cognitive complexity 15; nesting 4 deep; C#: 60 lines a method; web: at most 4 parameters and 50 lines a function in `.ts` (80 in `.tsx` and `.js`, which hold markup) | C#: Sonar's S3776, S134, S138 (limits in `src/SonarLint.xml`). Web: `sonarjs/cognitive-complexity`, `complexity` (15, a whole `switch` counted once), `max-depth`, `max-params`, `max-lines-per-function` |
| **Clear names**: full words, verbs for functions, names a reader understands without the code around them | C#: `_camelCase` private fields, PascalCase constants and static fields, `I` before interfaces, `Id` not `ID`. TypeScript: no `I` prefix, acronyms as words (`loadHttpUrl`) | C#: naming rules (IDE1006) for fields and constants; the rest in review |
| **No nested ternaries**, no copied branches or methods | | C#: S3358, S1871, S4144. Web: `no-nested-ternary` (upstream) |
| **No commented-out code; comments say why**, never what | | C#: S125; the rest in review |
| **No unnamed numbers or strings** for limits, timeouts, identifiers or paths | named constants or settings | review: the tools for this flag every `0`, `1` and color in markup, so it stays a review rule |
| **React**: derived values computed during render, logic for a user's action in its handler, effects only to sync with something outside | | the react-hooks plugin's 17 recommended rules |

**Limits are review triggers, not proof.** A limit hit means look again: simplify (early returns, fewer conditions, a clearer data shape), or leave it and say why in a comment on the same line. Never split code just to get under a number: cognitive complexity ignores method calls, so moving a nested block into a helper lowers the score without making anything simpler. A good split extracts a piece with a purpose you can name that hides detail from the caller; a bad one leaves the reader jumping between helpers that only make sense together.

```ts
// Bad: three helpers that must be read together to follow one decision
const isDue = checkDue(item); const isOwned = checkOwner(item, user); return decide(isDue, isOwned);

// Good: one function with early returns
if (!item.dueAt) return false;
if (item.ownerId !== user.id) return false;
return item.dueAt <= now;
```

**Suppressions need a reason on the same line**: `// eslint-disable-next-line max-params -- mirrors upstream's API` in the web app, a `//` comment after `#pragma warning disable` or a `Justification` on `[SuppressMessage]` in C#. CI's Changelog job runs `.github/suppression_check.py` on every pull request: it fails on a suppression without a reason (a Servarr file put back exactly as the import had it keeps its own), on a baseline that grows, and on a rule turned down or a limit raised.

**C#: Requestarr's code only.** The backend checks apply to Requestarr's own code: its `Requestarr` folders, its migrations, and the few files it added beside inherited ones, listed in the "Requestarr additions" section at the end of `.editorconfig` (a file Requestarr adds outside a `Requestarr` folder joins that list in the same pull request). Inherited code keeps upstream's settings, so it needs no baseline and upstream merges stay easy. Warnings fail the build (`TreatWarningsAsErrors`), so a new violation in Requestarr code stops the build. The rules come from .NET's analyzers and from Sonar's analyzer for .NET (`SonarAnalyzer.CSharp` 9.32, the last LGPL-3.0 release; 10.x is under Sonar's own license, so Dependabot skips it). `src/Sonar.globalconfig` switches every Sonar rule off, and the additions switch the chosen ones back on for Requestarr code. Tests and migrations are exempt from the length and complexity limits only: a test reads as the steps a person takes, a migration as the schema, and splitting either would hide that.

**Unused public members in C#** can't be seen by an analyzer, which looks at one project at a time. Roslynator's command line (`roslynator find-symbol --unused`, Apache-2.0, a repository tool in `dotnet-tools.json`) searches the whole solution, and CI's Linux backend job runs it through `.github/unused_check.py` on Requestarr's own code (the files `.editorconfig`'s "Requestarr additions" covers; inherited Servarr code is left as it is). Constructors (dependency injection, records), controllers (routing), migrations (the migration runner) and the properties of records that are API answers as a whole (the admin portal's, read by the JSON serializer; `ANSWERS` in the script) are set aside, since something other than code reaches them. Anything else unused fails the build unless `.github/unused-symbols.txt` lists it with the reason it stays: written to a database column, sent in an API answer, read from a file, kept with the outside answer it mirrors. A listed line that's no longer found fails too, so the list stays current. Locally: `dotnet tool restore`, then `python3 .github/unused_check.py` (about 25 seconds).

**Inherited code and the baselines.** The checks were added after most of the code existed. The web app is almost all inherited, so its existing violations are recorded and only new ones fail:

- **ESLint**: `frontend/eslint-suppressions.json` (ESLint's bulk suppressions) holds the violations that existed when a rule was added, counted per file and rule. `yarn lint` fails on any new one, and on a suppression that is no longer needed, so the file can only shrink: fix a violation, then `npx eslint --config frontend/eslint.config.js --suppressions-location frontend/eslint-suppressions.json --prune-suppressions frontend/`. Never add to it by hand. The one way it grows: a Servarr file put back exactly as Prowlarr had it at the import (`cb5838d`) brings its own violations back with it, and the suppression check allows that for those files only (the owner, 2026-11-20).
- **knip**: `frontend/knip-baseline.json` holds the unused files, exports and packages knip found when the check was added. `python3 .github/knip_check.py` (CI's Frontend job) fails on anything new and on an entry that is fixed but still listed; `--update` rewrites the file after a fix. knip's package findings include build plugins it can't see being loaded by name (babel, postcss and webpack loaders), so check before removing a package. Servarr's own files, exactly as the import had them, are never reported: they're kept to be used as Servarr builds them ([Servarr first](servarr-reuse.md)).
- **Inherited files** are not edited to meet these limits, so upstream fixes keep applying (`docs/upstream.md`). Servarr's generic web parts are never removed as unused, even while nothing uses them yet ([Servarr first](servarr-reuse.md)); only Requestarr's own code is held to "no dead code".

**How the baselines shrink.** Every fix to inherited web code removes its entry (the checks fail until it's removed). Removing whole unused files shrinks knip's baseline the most; the first sweep took it from 367 to 260 findings. Inherited C# has no baseline: it isn't held to these limits.

The web app's lint configuration is `frontend/eslint.config.js` (ESLint 9's format: ESLint 10 removed the old one, and ESLint 10 itself waits for the React and file-name plugins to support it). Upstream's rules are in it unchanged, and Requestarr's own checks are in a marked block at the end.

### No tool names

Anything can run Requestarr's automation, so nothing in the repository names the AI tool that happens to run it: code, comments, data, logs, the audit log, bug reports, the checklist, the changelog, docs, scripts, commit messages and file metadata (images included) say "automation" or "automated checks". The automated checks are recorded as `automation` (the audit log's author, and who passed or failed a checklist item, shown as "Passed automatically"). `.github/tool_names_check.py` (CI's Changelog job, with a self-test) fails on any tracked file whose bytes, or whose PNG metadata once decompressed, name such a tool or its maker; run it with `python3 .github/tool_names_check.py`. Images carry only what draws them: strip anything else (text, times, editing software, content credentials) before adding one. The coding tool's own settings and notes are untracked and listed in `.gitignore`.

### App names

What users and admins read never holds a fixed list of app names ("Sonarr and Radarr", "Sonarr or Radarr", "Sonarr/Radarr"): such a list is wrong when only one app is connected and goes stale when Lidarr or a second instance arrives. Build the words from the connected instances (a failed test names the instance that failed), or say it generically: "every connection", "your media managers", "the library", "the app that downloads it". One app's own field names that app, taken from the instance. Code comments and these docs may name apps. `.github/app_names_check.py` (CI's Changelog job, with a self-test) fails on such a list in `en.json`, in the strings of Requestarr's own C# code (comments and log lines left out) and in the web app's strings; an intended case goes in `.github/app-names-allowed.txt` as `path: the exact words  # why`. Run it with `python3 .github/app_names_check.py`.

**Media servers** (owner, 2026-12-30: "we need to be CERTAIN that all these functions and their help text don't hardcode the media server brand"). A text says the kind of the one that's connected, read when the text is made: `MediaServerDefinition.Kind` in C#, `useMediaServer` or the row's own `server` in the web app, not the name the admin gave the connection. What's only true of one kind (Plex's sign-in, Plex Pass, Fix Match) is written in that kind's own files (`Plex*.cs`). A changelog line says "your media server", and Discord and the web app put the connected one's name there. `MediaServerNamesFixture` reads every text in the repository's code, `en.json` and the unreleased changelog entries, and fails on a server's name outside its own files.

### Turned off, kept for later

Requestarr's own code that nothing reaches, kept on the owner's word for a feature that will reuse it. Each is listed here with why it stays.

**Submit Fix** is turned off (the owner, 2026-12-05: "it's just creating a custom profile from a different place and not linking to anything"). The fix that's wanted is an admin submitting a release profile they already made in their own app to a shared index of fixes, voted on and approved; it isn't built yet. Until then Settings, Series Fixes has no Submit Fix button and the API has no library, prefill, preview or submit route, so nothing files an issue. Its code is kept, unreachable, for what that feature can reuse: the web app's `Settings/SeriesFixes/SubmitFixModal.tsx`, `SubmitFixFields.tsx` and `useSubmitFix.ts` (knip's entries in `package.json` list the window, as for Servarr's Updates page), and the server's `ISeriesFixPage` library, prefill, preview and submit with `SeriesFixText`, still covered by their unit tests.

### Deviations from Servarr

The web app uses Sonarr's, Radarr's and Prowlarr's own parts and patterns (`docs/servarr-reuse.md`). Where the owner chose otherwise, it's listed here:

- **System, Updates lists each version's changes from Requestarr's changelog** (2026-12-05, the owner's ask to merge Updates and What's new). Requestarr updates only through its container image, so Servarr's own Updates page (`System/Updates/Updates.tsx`) would offer to install what it can't. The page Sonarr's Updates shows, each version's changes, is the changelog Requestarr already posts, so System, Updates shows that; the old What's new address opens it. In a container, a line above the versions says where updates come from, as Sonarr's Updates page shows its external updater (the image's package_info message). Versions that are out and not installed yet are listed first, and the one running has Servarr's Currently Installed label. Servarr's Updates page is kept, unrouted (knip's entries in `package.json` list it, so it and what it uses aren't reported as unused).
- **The health warning that a newer version is out comes after a day** (2026-12-30). Servarr's `UpdateCheck` waits until the running build is 14 days old. Here a version is told of only once it has been out for a day ([New versions](#new-versions)), and the warning comes with the message in Discord. Servarr's updater never installs one: Requestarr's versions have no file to download, only an image.
- **Actions on what's picked are in the toolbar** (the owner, 2026-11-20). Servarr's select mode puts them in a bar along the bottom (Prowlarr's `IndexerIndexSelectFooter`). On Requests and Members they are toolbar buttons to the left of the page's own (Refresh, Add member), shown in select mode. One is greyed out only when no pick allows it, and pressing it acts on the picks that do; with one pick they include everything that item's page offers. On Members, onboarding is the Onboard button itself (it was Add member), which with picks opens one window over the list for those it can onboard. There's no bar along the bottom and no selected count, and rows, posters and overview entries have no action buttons of their own. The Onboard page's list has its Onboard button in the toolbar too, always with its boxes, as Sonarr's Activity, then Queue has its actions on the picks.

## Continuous integration

`.github/workflows/build.yml` runs on standard GitHub-hosted runners, on Linux only: the image that ships is. The `build` job is the single required status for `dev`, `qa`, `staging` and `main`, which accept changes only through a pull request with this check passing (see [Release flow](#release-flow)).

**What runs when** (the owner's rule, 2026-11-14 and again 2026-11-24: test only the change on dev, the full suite only on promotion):

| When | Build and code checks | Tests | Code scan |
|---|---|---|---|
| a pull request into `dev` | yes | Requestarr's own: its Core folders and the API tests | no |
| a pull request or push into `qa`, `staging` or `main` (a promotion) | yes | every test project | yes: a finding fails `build` |
| a run by hand (Actions → Build → Run workflow): the promotion's first step, on `dev` | yes | every test project | no |
| a Dependabot pull request: an update can break the inherited code | yes | every test project | no |
| a push to `dev` (a merge) | yes, reported as `dev checks` | none: they ran on the pull request | no |
| a push to any other branch | no | none: its pull request runs them | no |
| once a week on `dev`, and by hand (Actions → Code scan → Run workflow) | no | none | yes: on `dev` a finding becomes an issue |

A push to `dev` has its own name so it can never stand in for the full suite's `build` when that commit is promoted, and `Promotion record` has its name only on a pull request into `qa`, `staging` or `main`: GitHub keeps required checks per commit, not per pull request, so a check with one name everywhere could answer for another pull request of the same commit. The push also saves the caches every pull request starts from (yarn, image layers); pull requests save no image layers, which took most of their time.

| Job | Runs |
|---|---|
| Backend build | solution build with the analyzers (`Platform=Posix`) |
| Unused C# code | Roslynator's search for unused public and internal members ([Clean code](#clean-code)) |
| Tests | `.github/run_tests.py own` or `full`, built without the analyzers: Requestarr's Core tests as several processes side by side, then (`full`) the inherited tests one process after another, excluding categories ManualTest, IntegrationTest, AutomationTest, WINDOWS. `own` leaves out Core's folders of Servarr's own tests and the Common, Host and Mono projects; the script lists them, and a new Core folder is Requestarr's own until it's listed there |
| Frontend | `tsc --noEmit`, ESLint (with its suppressions baseline), knip's unused-code check against its baseline, Stylelint, production webpack build (see [Clean code](#clean-code)) |
| Docker image | full `docker/Dockerfile` build (not pushed) |
| Changelog | the checkers' self-tests (changelog, QA checklist, QA gate, version rules, knip, suppressions, tool names, app names, test runs, code scan), the tool-names check ([No tool names](#no-tool-names)), the app-names check ([App names](#app-names)), on pull requests the suppression check ([Clean code](#clean-code)), then `CHANGELOG.md` against the changelog rule; on pull requests also the rules for the kind of pull request (see [Changelog](#changelog) and [Versions](#versions)) |
| Code scan | on a promotion: [GitHub's code scan](#code-scan) |
| Promotion record | a pull request into `qa`, `staging` or `main` is a promotion of the branch below it, and its description has a `Requested by:` line; anything else is refused (see [Release flow](#release-flow)) |

`.github/workflows/drift.yml` runs on every push to `dev`, `qa` or `staging`, daily, and by hand (Actions → Drift → Run workflow, with any branches): it fails while `qa` has a commit `dev` doesn't, or `staging` one `qa` doesn't. It isn't a required check, because a staging promotion's release commit is drift until the promotion merges it back into `dev`, at its end.

`.github/workflows/image.yml` publishes the container image (see [Published images](#published-images)).

Not run in CI: the live checks, which are tagged `ManualTest` (see the test harness section below).

### Code scan

`.github/workflows/code-scan.yml` is GitHub's code scan (CodeQL: the C#, the web app, the scripts and the workflows, with its default queries). It replaced GitHub's default setup, a repository setting that scanned every pull request (the owner, 2026-11-25: promotions and once a week). That setting stays off: GitHub refuses a workflow's results while it's on.

- **On a promotion** `build.yml` calls it, and `build` waits for it: an open finding on the pull request fails `build`, so the promotion stops as it does for a failing test.
- **Once a week on `dev`** (Mondays), and by hand: `.github/code_scan.py` opens an issue labelled `security` for each open finding that has no open issue, titled `Code scan finding 27: …`. Issues are public and findings aren't, so the issue names the rule and links to the finding, which only maintainers can open. By hand on another branch, a finding fails the run instead.
- **A finding that isn't a problem** is dismissed with its reason on GitHub (Security, Code scanning); a dismissed finding counts nowhere.

## The guides

What admins read: [Install Requestarr](setup-guide.md), [Optional setup](optional-setup.md), [Admin guide](admin-guide.md), [Reference](reference.md), [Troubleshooting](troubleshooting.md), [Beta](beta.md) and the [command reference](commands.md). When you change one:

- Each page has one job.
- A task has numbered steps, then **Result**.
- Settings, buttons and messages go in tables.
- No sentence that only announces, connects or repeats.
- Links name the page or task, never a number.

## Changelog

The changelog records what changed for the people who use Requestarr, and Requestarr posts it in Discord: when a server starts on a new version, the whole entry goes to the admins' updates channel and the **For users** lines go to the announcements channel, word for word (which versions each server shows: [Version posts](#version-posts)). The web app's System, then What's new, shows the same.

**It's kept as entries** (owner, 2026-11-24: "maintain the changelog as a database or with metatags … mark things as each type and flag them as superseded by other changes"): one small file per change under `changelog/entries/`, reviewed in pull requests and kept in git history like the code. `CHANGELOG.md`, the Discord posts and the web app's page are all written from them; `CHANGELOG.md` is never edited by hand (`python3 .github/changelog_entries.py write` writes it, and the check fails when it doesn't match). An entry, `changelog/entries/2026-11-24-long-tv-shows.txt`, is one `name: value` field a line:

```text
audience: users
kind: new
replaces: 2026-11-20-season-picker
line: **Long TV shows:** you can now pick any season, not just the 24 most recent.
line_if_seen: **Long TV shows:** the season picker now goes past the 24 most recent.
```

- **audience:** `users` or `admins`. **kind:** `new`, `fixed` or `changed`; lines show under **New**, **Fixed** and **Changed** in that order inside each audience, as Sonarr's and Radarr's System, Updates page groups them.
- **build:** left out; the staging promotion fills it in with the build's number and lists the build in `changelog/builds.txt` (`version | day | notes`). Builds 0.3.4 and older are marked `flat` there: written before kinds, they're shown as they were, not grouped.
- **replaces:** the entries a change reworks, undoes or replaces. **line:** for readers who never got what it replaces, the change in its final form. **line_if_seen:** for readers who did, what changed for them; needed when it replaces a released entry of another kind, and `line` is used for both when it's left out.
- The file's name is its ID: the day it was written and its bold lead, as above. Plain `name: value` lines rather than YAML or JSON: nothing to escape, a line reads exactly as written, and the check and Requestarr read it with no library.

**What each feed shows.** Every server records the entries it has actually posted in its what's new cards, in its own database (a post that failed counts as never posted). An entry another one replaces is left out where it was never posted, and the replacing entry shows alone, as if the change arrived in its final form: New when the replaced one was New. Where it was posted, readers already have it, so the replacing entry shows its `line_if_seen` as its own line. Chains fold all the way. Only entries of the builds a server runs count: a later build's change hides nothing yet. `CHANGELOG.md` is written for readers who got every released build. **Released entries never change**: removing something already released is its own Changed entry, and `replaces` only hides an entry from readers who never got it.

Pull requests carry no version number ([Versions](#versions)); every pull request does one of these:

1. **Add its entry files**, one per real change, following the changelog rule, and write `CHANGELOG.md` again. Until the next build sent to testers they show under `## Unreleased`, what changed since the last build the beta testers got. An entry not released yet may be edited until it says where things ended up (the logo went through several looks before a build; testers hear only the last one), or removed if the change was taken out again. A change to something testers already have is a new entry that `replaces` the released one. The checklist works the same way ([QA checklist](#qa-checklist)).
2. **Or, when nothing changes for users or admins** (tests, build and CI, refactoring, the dev and QA tools), add no entries and say so in the pull request's description, on a line of its own: `No changelog: <why>`. A dependency update from Dependabot counts as one without saying it.

**The changelog rule** (the same rule as the workspace's "Changelog: hard rule"):

- **Two audiences only.** Exactly two sections, **For users** and **For admins**. There is no "Internal" section: work that changes nothing a user or an admin sees or does is left out and lives in the pull request. A section or group with nothing in it is left out; a build with nothing for either has only its heading and posts nothing anywhere.
- **What changed and why it matters, in plain English.** Lead each line with the thing that changed in bold, then what it means for the reader: "**Long TV shows:** you can now pick any season, not just the 24 most recent."
- **No code-style text:** no backticks, file names, paths, commands or flags, settings keys, environment variable names, branch names or internal jargon. Name things the way the reader sees them in Discord ("the request message", "the admin panel"). Discord commands such as /request are fine.
- **Summary words only with substance.** "Minor fixes" or "various improvements" may lead a line only if the same line says what changes for the reader. No placeholders ("nothing this time", "n/a").
- **Short (owner, 2026-11-23: "every note should be like 1-3 sentences not a bible").** Each line is one to three short sentences, at most 50 words after its bold lead. Details that belong in the setup guide or the docs stay there.
- **One line per real change, with no cap on how many** (owner, 2026-11-24: "if it's a big patch it should have bullets for each item that changed"): a big build lists each thing that changed, and Read changes carries on in more messages when Discord needs it. Fixes say what was wrong in the reader's terms ("Fixed: approving a request sometimes left the old Cancel button working.").

**The checks.** CI's `Changelog` job runs `.github/changelog_check.py` (its own self-test first, so a broken rule can't pass silently) and fails a pull request when an entry has an unknown field, a name that isn't lower-case words, an audience other than users or admins, a kind other than new, fixed or changed, no line, or a build that isn't listed; when a line breaks the rule above (code-style text, a placeholder, a summary without substance, over 50 words or three sentences); when `replaces` names an entry that doesn't exist, a chain of them loops, or an entry replaces a released one of another kind without `line_if_seen`; or when `CHANGELOG.md` isn't exactly what the entries write. There's no cap on entries. Run it yourself with `python3 .github/changelog_check.py CHANGELOG.md`. Then `./release.sh check-changelog` (`.github/build_numbers.py check`, which has its own self-test) applies the rules for the kind of pull request:

- **Into `dev`:** no released entry changes or goes, and no numbered version of `CHANGELOG.md` changes, except a build the owner approved rewriting, recorded on a line of its own in the description with his words: `Rewrite of a numbered version: 0.7.0010, approved by the owner on 2026-11-24: "<his words>"`. The QA checklist's numbered sections never change. The version is also listed in `APPROVED_REWRITES` in `.github/build_numbers.py`, so that until promotions carry the new words up, a merge-back keeps the lower branch's words instead of stopping. That has happened twice, both for 0.7.0010: its lines were cut short on November 23, 2026, and on November 24 the cut was undone into one short entry per real change. No two lines in one part of Unreleased lead with the same bold words, and Unreleased gains at least one line, or the description has a `No changelog:` line and gains none.
- **The staging promotion's release commit:** every entry without a build gets the next number, and the build is listed (a security entry may be added, below).
- **A merge-back:** the entries of both branches, merged as files, and `CHANGELOG.md` written from them.
- **A promotion** of commits already on the branch below was checked there. Any other pull request into `qa`, `staging` or `main` is refused.

Until `qa` and `staging` have the entries (the next promotions carry them up), the check reads only their Unreleased lines, a staging promotion refuses before anything moves, and a merge-back refuses when only one side has entries and the other's `CHANGELOG.md` changed (written from the entries, it would lose that change): its lines are added as entries by hand. An entry never `replaces` another that isn't released yet: that one is edited instead.

The QA checklist must have the same numbered versions as the changelog. Unit tests check that the build embeds every entry and shows what `CHANGELOG.md` says, how replaced entries fold (never posted, posted, a partly posted chain, a failed post), that a long build's Read changes stays within Discord's limits, and that **For users** lines avoid technical words. The pull request template has the same checklist.

## Versions

A version is **MAJOR.MINOR.BUILD**, with BUILD a running four-digit number: **0.7.0004**. A number says which build it is: every finished goal takes one (the owner, 2026-11-20).

1. **BUILD is taken when a goal finishes**, on its commit on dev (`./release.sh number`). QA and staging never take one: they carry the number of the build promoted to them, so a number always points at one tested commit. A number is never reused: a build that turns out bad keeps its number, and the fix, a goal of its own, takes the next.
   - **Dev** shows a numbered build as `0.7.0005-dev`; a build made between goals (a commit without a number) shows the next number and its commit, `0.7.0006-dev.4f2a9c1`.
   - **QA** only ever gets a numbered build (`promote-qa` refuses one without a number) and shows `0.7.0005-qa`.
   - **Staging and production** show `0.7.0005`. The staging promotion's changelog heading names the goals' builds it includes: `## 0.7.0011 (2026-12-01), with 0.7.0005 to 0.7.0011`.
2. **Production ships the file staging built.** "Ship it" never rebuilds: it moves `main` to staging's commit and adds the release tags (`0.7`, `latest`) to the image staging published as `0.7.0004`. The number always points at one tested file.
3. **MINOR rolls up when the owner declares a build ready for production** ("ship it"). Nothing is rebuilt for it; the next staging build carries the new MINOR and BUILD keeps counting: 0.7.0004 shipped, the next beta is 0.8.0005.
4. **MAJOR:** 1.0 at the version 1 scope (movies, TV, music and the admin web portal), on the owner's word (`./release.sh number --major "<their words>"`). After that, when admins must act on an upgrade (a settings or provisioning format change, data an older release can't read, a removed workflow): the pull request says what to do in a For admins line led by **Before you upgrade:**, and the next goal's number rolls MAJOR up on its own. MINOR goes to 0 and BUILD starts again: 1.0.0001.
5. **The beta server is told apart by its BETA strip**, not its number: there is no `-beta` label.

**Where the count lives.** Git tags, one per number: `v0.7.0005` on the goal's commit on dev. `.github/build_numbers.py` is the only thing that takes a number: it reads the tags (`git ls-remote --tags origin`, no login) and the numbered headings already on `qa` and `staging`, and which builds shipped (`main`'s changelog has them). It gives one more than the newest, a minor up once the newest has shipped.
- **`./release.sh number [<commit>]`** (`build_numbers.py number`): the last step of every goal. It tags the commit (default: dev's newest) and pushes the tag. Running it again on a numbered commit prints the same number; it refuses a commit that isn't on dev, and one that comes before a numbered commit (numbers only go up along dev).
- **The staging promotion** writes the carried number into the release commit's changelog heading; the Image workflow builds it, and accepts the number's tag on that commit or the goal's commit before it. It never takes a number itself.

**Where the number is stamped.** Nowhere in the source: the build is given it. The Image workflow and the local stacks' scripts pass it (`-p:RequestarrVersion=0.7.0004`, the Dockerfile's `BUILD_NUMBER`), and a build without one (tests, a local build) is 0.0.0. .NET's version is numeric, so it reads 0.7.4, with a last part each assembly takes from the second it was compiled (0.7.4.11935 in one, 0.7.4.11936 in the next); everything people see shows 0.7.0004 (`BuildInfo.Shown` and `BuildInfo.Display`): the version cards, System → Status, the logo and its hover text, the log's startup line and an error's lines, what's new in the log, backup files' names, bug reports and the QA checklist. The label (`0.7.0005-dev`, or `0.7.0006-dev.4f2a9c1` between goals; `build_numbers.py label`) is set in the image as `REQUESTARR_RELEASE_VERSION`.

**Earlier versions keep their numbers.** Up to 0.6.0 every pull request took an `x.y.z` version; those headings, checklist sections, tags and images stay exactly as they are. Three of those builds left for testers, the staging images of October 24, 2026, and they're what the count starts after:

| Build | Version then | Commit |
|---|---|---|
| 1 | 0.3.1 | `00239c8` |
| 2 | 0.3.3 | `bd92a1e` |
| 3 | 0.3.4 | `1bc61b8` |

So the first build under build numbers is **0.7.0004** (MINOR 7, the first not used before). The image published by hand as `test-org-move`, and every dev and QA build, went to no tester, so they don't count.

**Going back.** Database migrations only go forward, and Requestarr doesn't refuse a database a newer release has changed: an older release opening it may misbehave. So going back to an earlier build means restoring the backup taken before the upgrade, never only running the older image. Requestarr takes that backup itself: when it starts on a newer build than the one that last ran (the version it records on every start) or on a database its migrations will change, it backs the database and `config.xml` up first, as an **Update** backup under System → Backup, before migrating (`Requestarr.Core.Updates.UpdateBackup`). An older build on a newer database keeps running and says so, in its log and as a health warning on System → Status, with how to restore (`NewerDatabaseCheck`). Rolling back is the older tag, then that restore in the web app ([Go back to an older version](admin-guide.md#go-back-to-an-older-version)). The same holds for production when it's packaged.

**Worked example.**

| Step | dev shows | qa shows | staging | production |
|---|---|---|---|---|
| A goal finishes: its commit is numbered | **0.7.0004-dev** | | 0.3.4 | |
| Pull requests of the next goal merge | 0.7.0005-dev.(commit) | | | |
| That goal finishes | **0.7.0005-dev** | | | |
| "Promote to QA" (dev's newest numbered build) | | 0.7.0005-qa | | |
| "QA passed": promote to staging | | | **0.7.0005**, with 0.7.0004 to 0.7.0005 | |
| A problem found in staging: its fix is a goal on dev, promoted up again | **0.7.0006-dev** | 0.7.0006-qa | **0.7.0006** | |
| "Ship it" | | | 0.7.0006 | **0.7.0006** (the same image) |
| The next goal finishes | **0.8.0007-dev** | | | 0.7.0006 |

**Departures from the versioning model** this follows (the owner's model for products of several programs):
- One program, so one counter and no compatibility version.
- The counter is git tags instead of a committed counter file, because no branch takes a direct push, and a tag on the built commit can't drift from what was built.
- MINOR rolls up by being shipped (the newest build is on `main`) instead of by a command, so there's nothing else to keep.
- **Dev takes a number per finished goal** (the owner, 2026-11-20), where the model's pipeline table numbers only builds sent to testers and dev and QA take none. QA and staging reuse the number of the build promoted to them, as the model's "one number, one tested file" asks.

## QA checklist

`QA-CHECKLIST.md` at the repo root says what is tested on the QA server before a version goes to staging: by the automated checks, or by the owner by hand when a person has to. Requestarr is built with it and posts it in the QA server's `#requestarr-qa-checklist` channel, in an admin-only group of its own (Requestarr QA, so testing stays apart from running the server): a summary card, then one card per item with **Passes** and **Failing**, for every version QA has that staging doesn't. Only the QA server has the channel (the owner, 2026-11-20: the checklist is his QA work). The dev server keeps a record of the running version's items, where the automated results are recorded before a promotion, posts no cards, and removes the channel and group it had before; the live check that tries the checklist out makes a channel of its own and removes it when it's done. Other servers have none.

**A pull request adds its items under `## Unreleased`**, the way it adds its changelog lines, at the top of `QA-CHECKLIST.md`; the promotion to staging numbers both files together (`## 0.7.0004 (2026-11-20)`). The QA gate counts a bug report filed on a build by its build count, so one filed on 0.7.0005 still counts when shipping another build moves QA's minor (0.7.0005 becomes 0.8.0005):

```markdown
## Unreleased
- **Report a problem**
  - Steps:
    1. Open the bug reports channel.
    2. Press Report a problem, pick a part and send a short test report.
  - Expect:
    - A card for your report in the channel.
  - Checked automatically: the live bug reports check.
- **Bot picture and banner**
  - Steps:
    1. In the QA server, click the bot's name to open its profile.
  - Expect:
    - The plain Requestarr picture.
    - The yellow QA banner.
  - Checked by the owner, needs human eyes: the bot's profile only shows in the Discord app.
```

**Each item is short steps, not a paragraph** (the owner, 2026-11-20): a bold name of a few words; **Steps**, numbered, at most 5, each one short action ("Open Settings, then Import"); **Expect**, bullets, at most 4, each one thing to see; and who checks it, on the last line. No sentence over 20 words, and no more than 80 words in an item's name, steps and Expect together: an item that needs more is two items. Discord shows each card in the same shape: the name, the numbered steps and the Expect bullets a line each, with who checks it small underneath. The words are plain, the way an admin follows them in Discord: no code-style text, the same as the changelog. A change nobody can test by hand (build and CI work, tooling, dependency updates) adds no item; a build with nothing to test has only its heading. **Only what the QA server can test** (the owner, 2026-11-20): something that needs the beta or production server (installing or updating beta or production) comes only after a staging promotion, so as a QA item it would block the promotion it needs. It goes in the staging promotion's reply as an owner action. QA tests the build it runs, `0.7.0005-qa`: its Unreleased items, and every numbered version staging doesn't have yet.

**Who checks each item** is on the line under it, and isn't part of its wording (classifying an item keeps its result). The owner tests by hand only what a script can't check, or what the automation isn't sure is the behavior he wants (the workspace rules, "Build testing and the owner's QA checklist"):

- `Checked automatically: the <check> check.` when an automated check verifies it. The check is one of `CHECKS` in `docker/qa_checks.py`: a web app check (a real browser, below) or a live Discord check (the bot and the test member on the dev server, as every live check).
- `Checked by the owner, <reason>: <why>.` only for one of two reasons: **needs human eyes** (it has to be judged in the real Discord app or by look and feel, such as the bot's profile popout or how a card reads on a phone, or it takes a click only a person can make, such as Discord's page for adding a bot), or **unsure of the desired behavior** (a choice the owner hasn't made: phrase the item as the question, and say what was built and why). An owner item never asks him to repeat something the automation already proved: a message's lines, order, fields, buttons and wording are read back from Discord, so its item asks only how it looks.

**Whatever the owner has to look at or decide on QA is an item here** (the owner, 2026-12-30), never a question in a reply or anywhere else. It's written before the promotion's checks run, so the build promoted to QA carries it. "Couldn't verify" isn't a reason (the owner, 2026-11-27): build a check for it on dev. The checklist check refuses it on an Unreleased item; numbered versions that say it stay as they are.

Every Unreleased item says who checks it; an item in a numbered version without the line is the owner's ("not classified yet"). A change to what an item covers rewrites that item, and its checker line with it.

**The automated checks run before a promotion to QA, never on QA** (the owner's process, in the workspace rules' Testing section): QA is for the owner's manual checks. On dev, at the commit to be promoted, the automation runs the full suite (on GitHub, the Build workflow by hand), every live Discord check and its checklist items; QA gets the build only once all of it passed, and its checklist then shows only the owner's items (the automated items never appear there, and nothing the automation checks posts in any QA channel). The evidence goes in the promotion pull request and the reply.

```bash
git switch --detach <commit>                # the commit to be promoted (the checks are built from the checkout)
python3 docker/qa_checks.py run --commit HEAD   # all at once: full suite on GitHub, web checks on the dev stack at the commit, every live check in lanes; resets dev
python3 docker/qa_checks.py rerun --because "..."   # only when live checks failed for a reason outside Requestarr: just those again, once
python3 docker/qa_checks.py record          # after looking at every screenshot (a mismatch: --fail "Item name=what is wrong"): dev's checklist
./release.sh promote-qa '<who asked, in their words>'    # refuses unless that run passed
```

`run` has GitHub run the full suite on the commit (the Build workflow by hand, on `dev`, or on the commit's build number tag once dev has moved on; a run that already passed there, or is still going, is used; `run --only suite` does just this) and builds the solution. Then two things run at the same time. The web app checks bring the dev stack up at that commit with sign-in required and a throwaway login (`QaWebChecksFixture`: headless Edge or Chrome over the DevTools protocol, nothing downloaded, light and dark theme) and run on the owner's dev data there, while the web checks that need a Requestarr just set up run on a second one the run starts beside it (`FRESH_WEB`: Post History, which posts the whole server's imported history, so there the only imported history is the test member's, made up by the run; then the import from Requestrr, on the recorded channels the run copies in, which lists its history posting in System, Tasks). Meanwhile every live check runs on the dev server, in lanes (`LIVE_LANES`, below). Then come the read-back of the running stack and the results, and last the dev stack's reset, which changes no result. The checks that save connections in the web app (a Sonarr, Radarr or Lidarr's edit window) run on a throwaway Requestarr the run starts beside the dev stack, on its network and with no provisioning file, and removes afterwards. The server cards on Import use the dev bot's real import-only server, only read, and a made-up server for joining, leaving and coming back: Discord's own approval page, where a person adds a bot, is the one step no check exercises. The web checks run on the owner's dev data, or on a Dev just reset: with few requests there, the run also seeds made-up titles under every letter, so the letter bar shows and the list scrolls. Its seeded rows include a request for a series the run adds to the dev stack's test Sonarr (deleted from it again after the web checks, and the reset empties it anyway), so Open in Sonarr has a page to open, and a made-up member who asks for one title and follows another, for the filters on a member's page. Each live check removes what it posted (made-up versions, fixture items, their cards and bug reports) before it ends. Results, read-backs and screenshots go in `_qa-checks/<commit>/` (not in git). The dev stack shows the dev logo where QA shows QA's; the web checks load QA's own logo files where QA shows them, since the logo is the only part of the web app that differs between environments. A check that was skipped (a key it needs is missing) or logged nothing for its item counts as failing.

The automation then looks at every screenshot against its item's Expect; one that doesn't match is `--fail`. `record` marks the run reviewed and records the results in the dev stack's checklist record (the automation's server; it must run the checked commit; no cards, since dev has no checklist channel): "Passed automatically" with one short line of what the check saw and its screenshots, or failing with a bug report like an admin's **Failing**. QA refuses them. `promote-qa` (and its `--dry-run`) asks `qa_checks.py verify`: a full run for exactly that commit, the full suite passed, every live check passed, every web check passed (whether or not an item names it), every item passed, screenshots looked at. Without a run, a promotion runs the checks first and a dry run says it would; anything failing refuses the promotion until it's fixed on dev and the checks run again. The one exception is a live check that failed for a reason outside Requestarr (a public service's error, a dropped connection): `rerun --because "..."` runs just those checks again and the rest of the run stands (the owner, 2026-12-30). The reason and the first log are kept and the promotion pull request shows them; a check that fails again, a failed suite or a failed web check needs a full run. The promotion pull request carries the run's summary (`qa_checks.py summary`). A full run is meant to take about 10 minutes to its results; most of what's left is Discord's limits on the one dev server, where every lane's bot sets up its channels when it starts.

**Run checks in parallel, never one after another when they don't have to be (the owner's rule, 2026-11-27: "run as much of the test suite as possible on multiple parallel agents. not serialized"; the whole run finishes in 10 minutes or less).** The full suite on GitHub, the web checks and the live checks run at the same time, and the live checks run in lanes side by side (`LIVE_LANES` in `docker/qa_checks.py`, balanced by how long each check takes). Only checks that truly share something run one after another, in one lane. Each lane keeps apart from the others and from the dev stack the web checks use:
- Every name Requestarr gives a channel, group or role in the dev server takes the lane's prefix (`lane3-requestarr-admin`, `lane3-Requestarr Users`, `lane3-requestarr-<member>`): the run sets `QA_CHECKS_LANE`, and the test run sets it on `ChannelLayout.CheckLane`. Requestarr itself never sets it. The run removes everything named with a lane prefix before it starts and before it resets dev (`reset-discord.py --lanes`).
- Each lane has a test Sonarr, Radarr and Lidarr of its own: `compose.yaml`'s, under the compose project `requestarr-dev-lane<N>` on ports of its own, emptied before each check that adds titles and removed when the lane ends.
- No check clears the slash commands when it ends, and a prefixed bot doesn't register them: they'd be the same ones, Discord takes that call for a server one at a time, and other lanes read them. The dev stack's bot registers them.
- At most 5 checks hold the bot at once, signing in at least 8 seconds apart (`MAX_BOTS`, `SIGN_IN_APART_SECONDS`): each sets the server up when it starts, and Discord limits how fast one server gets new channels and messages.
- The web checks that need a Requestarr just set up run on a second one: `compose.yaml`'s stack under the next lane's project, with the dev bot, a fresh database and the lane's prefix on its Discord names (a local test stack takes it from `REQUESTARR_DISCORD_NAME_PREFIX`; any other install ignores it). It goes, with its data, when they end.
- A new live check goes into the lane that keeps the lanes about even. It uses only `ChannelLayout`'s names and `LiveDev`'s backends, so it never finds another lane's channels or titles. If it can't share, give it its own titles or channels rather than another serial step.
- A check that hangs is stopped after 10 minutes and counts as failed, so it can't hold up the run.
- The Plex checks wait only for the dev stack to be up (they use its test Plex), not for the web checks to end.
- What lanes still share is the one test member: their nickname and roles are seen by every lane.

**QA's checklist** shows the owner's items only, each saying why it needs him, and its summary and the gate count only those: every owner item passed, nothing failing, no open or unfiled QA bug report (the automated checks having passed is a condition of the promotion, already met). Automated results recorded on QA before November 15, 2026 are removed when QA starts; the owner's own results stay.

**The checks.** `./release.sh check-changelog` (CI's Changelog job) fails a pull request whose checklist doesn't have the changelog's numbered versions from 0.4.3 on (same versions, dates and order), has `## Unreleased` anywhere but on top, changes a numbered version, or has an item not in the shape above (a bold name, then Steps, then Expect, then who checks it), without Steps or Expect, with more than 5 steps, steps not numbered in order, more than 4 Expect bullets, a sentence over 20 words or more than 80 words, named twice in a version, repeated word for word from another version (one result would cover two cards), or with code-style text; and an Unreleased item that needs the beta or production server, one that doesn't say who checks it, an automated item naming a check `docker/qa_checks.py` doesn't have, or an owner item without one of the three reasons and its why. `python3 docker/qa_checks.py --self-test` checks how a run turns check results into item results (CI runs it). `.github/checklist_check.py` does the checking (with a self-test); run it with `python3 .github/checklist_check.py QA-CHECKLIST.md CHANGELOG.md`. A unit test checks the file is embedded and its newest numbered version is the changelog's.

**In Discord.** Pressing **Passes** records who and when, and the card shows it (the press has no reply of its own: Discord can't turn a card into a plain message, which is why every press used to answer "Something went wrong"); **Failing** opens a bug report (below) linked to the item, and the card shows it. An admin failing items isn't held to the members' report limit, so several can fail in a row. The record is Requestarr's (the portal will show it later); the cards show it. The checklist is complete when every item has passed.

**Unreleased is what to test since the last beta**, like the changelog's: a pull request that changes something an Unreleased item already tests rewrites that item (its result starts again, since what it tests changed) instead of adding another, and an item for something that's gone is removed. When the 0.4.3 to 0.6.0 items were folded into Unreleased (November 14, 2026), a merged item kept its pass if every item it came from had passed and it tests the same thing. Rewriting every item into steps (November 20, 2026) started them all untested again.

**Results follow the wording.** Each result is recorded against the item's name and words, not its heading: the same words under another heading (a promotion, a fold into Unreleased, the staging promotion turning Unreleased into a number) keep their pass, with who and when; changed words are a changed test and start untested, and a new item starts untested. A promotion to QA keeps QA's data (`.\docker\dev.ps1 up`, not a reset), so every pass, failure and bug report stays; it adds the new items and drops the versions staging now has. The summary card says how many items carried their pass from an earlier build and how many first appeared in this one (new, or reworded). A promotion that truly needs a clean QA (a migration that can't run forward) says so and asks the owner before `reset-qa`.

**The gate before staging.** `./release.sh qa-gate` (or `.\docker\dev.ps1 qa-gate`) reads the QA stack's checklist (`GET /api/v1/qa/checklist` with the API key) and lists the open GitHub issues labelled `env: qa` with one of the checklist's versions. It's clear when the checklist is complete (or has no owner items for QA's build, every item having been checked automatically before the promotion: the gate then says "no owner items"), nothing is failing, no such issue is open (whether or not it came from a checklist item) and every bug report from QA is on GitHub: one kept on the server (filing off, no access key, GitHub refused it) is an open QA bug the issue list can't show, so it blocks too, whatever its version, and the gate names it with the reason. `python3 docker/qa-gate.py --self-test` checks these rules (CI runs it). `promote-staging` refuses otherwise, unless the owner overrides it in so many words (`--owner-override "<their words>"`), which the promotion pull request records. At the start of every goal, the automation runs the gate; when it's clear, it promotes QA to staging first (the workspace rules).

**The owner's hold.** The owner can hold staging whatever the checklist says ("don't promote to staging until I say"): `./release.sh hold-staging "<their words>"` records their words, who recorded them and when in `.staging-hold` (on this machine, not in git). While it's there the gate answers HELD and blocked, and `promote-staging` refuses without `--owner-override "<their words>"`; that promotion records the hold beside the override and lifts it once staging has moved. `./release.sh lift-staging-hold` lifts it otherwise.

**Bug reports.** Every server has `#requestarr-bug-reports` in the Requestarr Info group: members and admins read it, nobody types in it, and its **Report a problem** button opens a menu of Requestarr's parts (one list, `BugReportComponents`, so it grows with the app) and a short form. Requestarr adds the environment, version, time and the reporter's Discord name, keeps the report, posts it as a card and, when the install files reports, opens a GitHub issue labelled `bug report`, `env: …`, `version: …` and `component: …` (and `test` from the dev server). Each person can send a few a day, a couple of minutes apart. The dev, QA and beta servers file whenever they have a key: `REQUESTARR_GITHUB_ISSUES_TOKEN`, a variable of the container (`DEV_GITHUB_ISSUES_TOKEN` and `GITHUB_ISSUES_TOKEN` in `docker/secrets.env` for the local stacks), never set in the web app. The maintainer's servers have one; anyone else's install hasn't, production or beta. Without a key a report stays on its server: nothing there says it reaches anyone else, and its card has **Open it on GitHub**, a new issue with the details filled in (`NewIssueLink`) and without the reporter's name, since they weren't told it would be public. It stays there even when a key is added later. A report GitHub refused is tried again each time the bot connects, without its reporter sending it again; the card then shows the issue. Settings: `bugReports:` in the provisioning file ([Other keys](#other-keys)).

**How the bug reports channel reads.** Reports in the order they came in, the **Report a problem** panel last. The panel moves below each new card as a new message (the old one is removed, never edited first, so nothing is marked "edited" for nothing). The reporter's private menu becomes "Sending your report…" and is removed once the card is posted: it replied to the panel, which moves, and would otherwise be left pointing at a deleted message. A report sent from a failing checklist item answers in the checklist channel instead.

## Release flow

Four branches, each with its own environment.

| Branch | What it's for | Where it runs |
|---|---|---|
| `dev` | Every pull request merges here once the `build` check passes. Automated and live testing. | The dev stack, on the dev Discord server and bot (`DEV_DISCORD_*`). |
| `qa` | The owner's manual QA of a version picked from `dev`. Moves only on the owner's word ("promote to QA"). | The QA stack, on the QA Discord server and bot (`DISCORD_*`). Never touched by automated testing. |
| `staging` | Beta testers, on a version the owner passed in QA. Moves only on "QA passed". | Anyone's beta, installed as [Beta](beta.md) says, and the maintainer's own ([The beta server](#the-beta-server)). Both run the published `beta` image. |
| `main` | Production: only released code. Moves only on the owner's "ship it". | Published as `latest` and version tags. |

`dev` is the repository's default branch, so Dependabot's pull requests (security fixes included) land there and move up like any other change (see [Dependency updates](#dependency-updates)). All four branches have the same rules on GitHub (one ruleset): a pull request is required, `build` must pass, no force push, no deletion, nobody bypasses.

**A change.** Branch from `dev`, open the pull request into `dev` with its changelog entries (or `No changelog:`, [Changelog](#changelog)), merge it after `build` passes. No version number: `./release.sh next-version` prints the number the next build sent to testers takes, and how dev and QA builds are labelled until then.

**Promote to QA** (only when the owner says "promote to QA", or names a commit):

```bash
./release.sh promote-qa 'the owner: "promote to QA"'
./release.sh promote-qa 'the owner: "promote 4f2a9c1 to QA"' --commit 4f2a9c1
./release.sh promote-qa 'a dry run' --dry-run
```

QA takes dev's newest numbered build (or the numbered commit named) and shows its number (`0.7.0005-qa`). `--dry-run` prints the commits that would move, the label and whether the automated checks passed on that commit, and changes nothing. It refuses a commit without a build number (a goal's build is numbered when the goal finishes), anything that isn't on `dev`, or that `qa` can't move to without losing a commit. It opens a pull request into `qa` whose description says who asked, in their words (`Requested by: …`), and lists the commits moving. The Promotion record check fails a promotion without that line, and the pull request stays as the record. The automation works with the owner's GitHub account, so GitHub can't tell the owner's approval from the automation's; the rule is that the automation promotes only on the owner's word, and the record says whose. Once `build` passes, `qa` is fast-forwarded to exactly that commit: the same commits as on `dev`, nothing newer, no merge commit. GitHub marks the pull request merged. Before any of this, the automated checks must have passed on dev at that commit, or the promotion runs them first and refuses on any failure ([QA checklist](#qa-checklist)); the pull request carries their summary. Then `.\docker\dev.ps1 up` (or `docker/dev.sh up`) so the QA stack runs `qa`, keeping QA's checklist results and bug reports; its checklist lists only the owner's items. Work on `dev` carries on meanwhile.

**Promote to staging** (when the QA gate is clear, checked at the start of every goal, or when the owner says so). Nothing runs again for it when QA's commit passed the checks before its promotion to QA: the reply cites that run, and the promotion's own pull requests run the full suite. Then:

```bash
./release.sh promote-staging 'the QA checklist, completed by <admin>'
./release.sh promote-staging 'the owner: "promote it anyway"' --owner-override 'the owner: "promote it anyway"'
./release.sh promote-staging 'the owner: "this is 1.0"' --major 'the owner: "this is 1.0"'
./release.sh promote-staging 'a dry run' --dry-run
```

Without `--owner-override`, it runs the QA gate ([QA checklist](#qa-checklist)) and refuses unless it's clear and staging isn't held; the pull requests record the checklist and who completed it, or the owner's override.

Staging takes QA as it is, as the next build number ([Versions](#versions)):

1. **The release commit.** On top of `qa`, on a branch `release/0.7.0004`: Unreleased becomes `## 0.7.0004 (today)` in `CHANGELOG.md` and `QA-CHECKLIST.md`, word for word. When a security fix in something Requestarr ships was merged since staging's last build (a pull request labelled **security** and **for admins**), its For admins section also says so ([Dependency updates](#dependency-updates)).
2. **Two pull requests from it,** into `qa` and into `staging`, each with `Requested by:`. Once `build` passes on both, `qa` and then `staging` are fast-forwarded to the release commit, so QA and staging run the same commit.
3. **`qa` is merged back into `dev`** (below), so `dev` has the numbered sections and keeps only its newer lines under Unreleased.

The push to `staging` runs the Image workflow, which builds that number and publishes it as `beta`, and on GitHub's registry as `0.7.0004-beta` too: the image plus what `docker/beta.Dockerfile` adds, `REQUESTARR_ENVIRONMENT=staging` ([Published images](#published-images)). That is the one deliberate difference between beta and production: "ship it" puts the number, the minor and `latest` on the image without it, so production ships exactly what the testers ran. `--dry-run` prints the number, the new section, the versions staging gets and the QA gate's verdict, and changes nothing. Then the beta server is updated ([below](#the-beta-server)), and `.\docker\dev.ps1 up` so the QA stack drops what staging now has from its posts. What only the beta server can show goes in the promotion's reply as owner actions, never on the QA checklist.

**Ship it** (staging to `main`, only on the owner's "ship it"):

```bash
./release.sh ship-it 'the owner: "ship it"'
./release.sh ship-it 'a dry run' --dry-run
```

Staging's commit must be a published build (its `v0.7.0004` tag on the commit its release commit sits on). A pull request into `main` with `Requested by:`, then a fast-forward of `main` to exactly that commit. Nothing is rebuilt and nothing changes in the changelog: the push to `main` runs the Image workflow, which takes the image `0.7.0004-beta` was made from, checks it was built from this commit, and publishes it as `0.7.0004`, `0.7` and `latest`. `--dry-run` says what it would retag and the number of the next build sent to testers (a minor up: 0.8.0005).

**A fix for something found in QA or staging** is a change like any other (the owner, 2026-11-24: "fixes are never made directly in qa. ever. all changes should always go back to dev before coming back up to QA"): a pull request into `dev`, then a promotion to QA, and from there to staging. `qa`, `staging` and `main` take nothing but promotions: `build`'s Promotion record job refuses a pull request into them whose commits aren't already on the branch below (`./release.sh check-promotion`; the staging promotion's release commit, which changes only the changelog and the checklist, is the one exception).

**The merge-back.** A staging promotion writes one commit of its own, the release commit, and ends by merging `qa` back into `dev` so dev has it. Only if it stopped before that:

```bash
./release.sh merge-back
```

It merges `qa` into `dev` through a pull request merged once `build` passes, and runs the drift check. It refuses when `qa` has any change a promotion didn't write. The merge is made on a branch from `dev` named `merge-back/…`, the changelog's entries are merged as files and `CHANGELOG.md` is written from them, and `QA-CHECKLIST.md` is always rebuilt from both sides, never left to git (a plain merge could carry items still unreleased below into the numbered build above): every numbered version of both, highest first, and under Unreleased the items of either that no build has yet. Any other conflict it leaves to you, saying how.

**Drift.** `dev` must always contain every commit on `qa`, and `qa` every commit on `staging`:

```bash
./release.sh drift                                   # origin/dev, origin/qa and origin/staging
./release.sh drift origin/dev origin/qa some-branch
```

It lists any commit a lower branch is missing and fails; the Drift workflow runs the same check on GitHub. A promotion refuses to run while there is drift.

#### The beta server

For whoever maintains Requestarr: a beta of their own, installed as [Beta](beta.md) says, that each beta promotion updates. Nobody else needs any of this.

When the server runs Portainer and it's set up on the machine that promotes, `promote-staging` ends by updating it: it waits until the Image workflow has published the image and read Docker Hub's copy back without a login, recreates `requestarr-beta` with the image downloaded again, waits until it's healthy, and says which build it runs (`docker/beta-server.py`). Never at any other time, and never on a schedule. If any of that fails, or without the setup, the promotion is still done and the script says how to do it by hand. If the promotion stopped before this, `./release.sh update-beta` does it alone.

```powershell
.\docker\dev.ps1 beta-server set-up    # asks for Portainer's address and the access token, checks them, keeps them
.\docker\dev.ps1 beta-server status    # which build the beta server runs
.\docker\dev.ps1 beta-server forget
```

- **A Portainer user of its own,** a standard user with access to the environment and to one container, `requestarr-beta` (the container's page, Access control, Change ownership, Restricted). Its token is made signed in as that user: its name at the top right, **My account**, **Access tokens**, **Add access token**. An administrator's token is refused.
- **Only `requestarr-beta`** is ever acted on, and only when exactly one container has that name. Portainer itself refuses the user every other container, and gives it the recreated one.
- **Kept on that machine,** in the `.requestarr` folder of its user, outside the repository and the stacks. The address and the token are never printed. A certificate Portainer made itself is remembered at setup, and only that one is accepted afterwards: run the setup again if Portainer gets a new one.
- **Closing the rest off for that user.** A standard user can otherwise make containers that reach the whole server. In Portainer, as an administrator: the environment, **Host**, **Setup**, turn on every **Hide … for non-administrators** switch under **Docker security settings** (bind mounts, privileged mode, host PID 1, Stacks, device mappings, container capabilities, sysctl settings, security-opt; older versions say **Disable**), then **Save configuration**. Checked on Portainer 2.45.6: the update still works, and making a container with any of those is refused. That user's own **Recreate** button disappears; an administrator's stays.

### Published images

`.github/workflows/image.yml` builds `docker/Dockerfile` for **linux/amd64** (most home servers and NAS boxes) and **linux/arm64** (Raspberry Pi 4 and 5, ARM NAS boxes, Apple silicon), the same pair the other Servarr apps publish, and pushes it to GitHub's container registry as `ghcr.io/requestarr/requestarr`, then copies them to Docker Hub as `requestarr/requestarr`:

| When | Tags |
|---|---|
| a push to `staging` (a promotion) | builds the number on top of the changelog: `beta`, and `0.7.0004-beta` on GitHub's registry only ([Versions](#versions)). It refuses a changelog with Unreleased on top, a number no goal's commit took, or another commit's |
| a push to `main` ("ship it") | builds nothing: `0.7.0004`, `0.7` and `latest`, on the image `0.7.0004-beta` was made from, after checking it was built from this same commit |
| Actions → Image → Run workflow on any branch, with a tag starting `test-` | that tag only, labelled `0.7.0004-test.<commit>`, to try the workflow (delete it afterwards from the package's page, and from Docker Hub's) |

**One repository, a tag per channel** (the owner, 2026-12-21), as linuxserver's, hotio's and Plex's images do: a plain number or `latest` is always production, and beta builds end in `-beta`. Two builds from before this, `0.7.0010` and `0.7.0027`, have plain beta numbers on GitHub's registry only.

Staging pushes the image production will ship without a tag, and the beta image names it (its digest) in the label `org.opencontainers.image.base.digest`; "ship it" reads that. So **never delete the untagged versions** on the package's GitHub page: the next release is one of them.

**Docker Hub's copy.** Docker and most Docker apps look on Docker Hub first, so the Image workflow's last step copies what it published to Docker Hub's `requestarr/requestarr` under the same tags, all but a beta build's own: Docker Hub has the one tag `beta` (the owner, 2026-12-24), and GitHub's registry keeps every beta build, to go back to. The image's version label says which build `beta` is. It's the same image, not rebuilt: the step then reads each copy back without a login and fails unless its digest matches GitHub's. Docker Hub's account is `requestarr` (a free personal account), and its access token, with Read & Write, is the repository secret `DOCKERHUB_TOKEN`. Without the secret, a push to `staging` or `main` fails at that step (GitHub's registry already has the image), and a test tag only lists what it would copy. `python3 .github/build_numbers.py image push staging <commit>` prints the copies as `copies=`.

**Installed as the beta is.** Dev's and QA's stacks have settings of their own, so `docker/image-as-installed.sh IMAGE VERSION` starts an image the way [Beta](beta.md) installs it: as the beta, port 9797, an empty `/config` and `TZ`, nothing else. It fails if the log says Requestarr changed its update setting, if the log's startup line or System, Status shows another version than the build's (0.7.0004), or if updates don't come from the container. A fresh install has no bot, so the dev and QA stacks' own check (docker/dev.ps1 and dev.sh) fails on either line in their log, where the bot runs. The build check's Docker image job runs it on every pull request (as 0.7.9999), and the Image workflow on what it publishes. The image says it is Docker's with Servarr's `package_info` (`UpdateMethod=Docker`, as linuxserver's and hotio's images do); without it Requestarr turns its update setting back to its own updater on every start.

The web UI and backend are built on the runner's own platform and the backend is published for the target, so only the last image stage runs emulated. Images contain no secrets but one, on purpose: Requestarr's own key for The Movie Database, built in from the repository secret `TMDB_API_KEY` as a secret mount (never a build argument, so it's in no image history), and the Image workflow fails in Requestarr's repository when it's missing. Everything else comes from committed files (`secrets.env` and every `.env` file are in `.gitignore` and `.dockerignore`), and the workflow checks each platform's published image for files that could hold secrets (outside the base image's public CA certificates), secret-looking environment variables and build steps, and that it starts and answers on its port. The image carries the `org.opencontainers.image.*` labels: version, commit, branch and source repository.

### Version posts

The "what's new" posts in `#requestarr-admin-updates` (both sections) and `#requestarr-announcements` (For users) are one-line cards with **Read changes**, which shows the full card privately (task 4e). They're a record that stays, kept in step with each environment. Requestarr reads `REQUESTARR_ENVIRONMENT` (`dev`, `qa`, `staging`), which the dev and QA stacks set and the beta image sets to `staging` (its one extra layer); the web app shows it read-only on the Discord card. Unset, a Beta role saved by hand before the beta image had the variable still counts as `staging` until the beta image provides it, then it's dropped; an install that sets nothing is production:

| Environment | Shows | How it knows |
|---|---|---|
| production, staging | every version, each posted once, oldest first, never removed. A new install's first start posts the full history. Each build is one card under its number (`Requestarr 0.7.0004 · November 20`); a card already posted is never edited, even when its version's words are rewritten later. | It records the versions it has posted. If its data is lost but the channels are kept, it finds its posts in the channels and doesn't repeat them. |
| QA | what changed since the last beta: its Unreleased lines, as the build it runs (`Requestarr 0.7.0005-qa`), and every numbered version staging doesn't have yet. One card per QA build: a promotion to QA brings a new number, so a new card, and the previous build's card goes; versions drop off when they're promoted to staging | Staging has what was last published for it. When the QA stack is built, `docker/staged-versions.py` asks GitHub (its public record, no login) which commit the newest successful Image workflow run on `staging` published, reads the versions in that commit's changelog, and the scripts pass them as `REQUESTARR_STAGED_VERSIONS`. Before anything is published for staging that's nothing, so QA shows every version; offline, it falls back to the `staging` branch. After a promotion to staging, once its image is published, `dev.ps1 up` refreshes them. |
| dev | only the build running now, its Unreleased lines under its label (`Requestarr 0.7.0005-dev`, or `0.7.0006-dev.4f2a9c1` between goals); a new build replaces the previous post, a new commit under the same number doesn't. A card keeps the label it was first posted under: one posted as `0.7.0006-dev.4f2a9c1` still says so after the goal numbers that build and Dev is rebuilt with `up` | Unreleased has no day yet, so the card has none |

QA and dev post each card once too (the owner, 2026-11-25: no reposts on QA or dev either), recording the versions each channel got a card for. A restart, `up` or a promotion never posts or edits a card already posted, even when its build's words change (dev between goals keeps one number across many commits; new words show in Read changes and the web app). The record is kept per channel, so a build whose first commit had nothing for users still gets its `#requestarr-announcements` card once a later commit adds a For users line, and a channel made again gets its cards again. On every start they delete the cards for versions that no longer apply. A version QA shows for the first time after a later one (staging went back past it) is posted after the cards already there; one that comes back to QA after reaching staging was posted before, so it isn't posted again. `reset-qa` and `reset-dev` remove the channels and wipe the database, record included, so the next start posts everything fresh. Cards already in the channels when the record was added are recorded on the first start, not posted again. Requestarr finds its own cards by their **Read changes** button (`whatsnew:a:x.y.z` in `#requestarr-admin-updates`, `whatsnew:u:x.y.z` in `#requestarr-announcements`), not their title, among the newest 1,000 messages of each channel, so a card keeps being found when its wording changes. A card's title is the version and its changelog date (`Requestarr 0.4.11 · October 25`, the year added when it isn't the current one), and its line is the main change and how many more (`Softer logo, and 2 more`). A card already sent stays as posted (the owner, 2026-11-24): new words show in Read changes and the web app. Text posts from before cards (`📋 **Requestarr x.y.z: what's new**`, `✨ **What's new in Requestarr x.y.z**`) are found too and replaced by cards: on QA and dev on every start, on production and staging once, keeping the whole history. Everything else in the channels is left alone.

**Cards from before `#requestarr-admin-updates`** were in `#requestarr-admin`. On the first start with the new channel they move: each is posted there as it was, oldest first and without a notification, and removed from the admin channel once its copy is there, before anything new is posted. A start cut short carries on where it stopped. While Discord won't let the bot make the channel, System, Status says so and the cards go to `#requestarr-admin`, then move once it can be made. A build with a **New compose file** line also gets a short message in `#requestarr-admin`, once; on QA and dev it goes when its build does.

### New versions

A beta or production server looks once a day, and when it starts, for a newer version of its own kind (`ReleaseFeed`). It reads two public addresses with no key, under the plain name `Requestarr`, and sends nothing else:

1. the Image workflow's finished runs for its branch (`staging` for beta, `main` for production), newest first: `api.github.com/repos/Requestarr/Requestarr/actions/workflows/image.yml/runs`. The newest one that finished at least a day ago is what's out.
2. `CHANGELOG.md` at that run's commit, from `raw.githubusercontent.com`. Every version in it above the running one is told.

No release step publishes anything extra for this: the staging promotion's push and "ship it" (which moves `main` to staging's commit) each run the Image workflow and bring the changelog with them.

`NewVersionNotice` keeps one message in `#requestarr-admin` right: posted silently, changed when a still newer version is out, gone once the server is updated. System, Updates lists the same versions, and `UpdateCheck` warns on System, Status. When GitHub can't be read, or answers something odd, nothing is said and the next look tries again. **Tell me about new versions** (Settings, General) turns all of it off.

**What must not change,** because servers of every age read it: the repository's address and that it's public, the workflow's file name (`image.yml`), the branch names, `CHANGELOG.md`'s place and its headings (`## 0.7.0072 (2026-12-30)`, `### For admins`, `#### New`), the leads **Before you upgrade:** and **New compose file:**, and what **How to update** opens: the `34-updating` anchor in `docs/setup-guide.md` and, for older betas, the `b6-updating` anchor in `docs/beta.md`. The book icon beside a health message opens `dev`'s setup guide, so a heading it uses (`GuideLinksFixture` lists them) that has to change leaves an anchor with its old name. A heading an older version doesn't know is skipped, so new ones may be added. If one of these has to move, release a version that reads the new place first, and leave the old one as it was.

GitHub keeps a workflow's runs for about 400 days. A branch with none left says nothing until its next release.

**QA and dev never look.** QA has a made-up version (`docker/new-version.md`, passed as `REQUESTARR_NEW_VERSION_STAND_IN` by `dev.ps1` and `dev.sh`), so the message can be seen without a release; give it a higher number before QA runs 1.1. Beta and production ignore that variable.

## Dependency updates

`dev` is the repository's default branch, so Dependabot's pull requests, version updates and security fixes alike, go into `dev` and move up through `qa`, `staging` and `main` like any other change. `main` stays production with the same rules as before.

**What arrives, and when** (`.github/dependabot.yml`). Four kinds of dependency, each checked every Monday:

| Kind | Where | Groups |
|---|---|---|
| Backend packages (NuGet) | every project in `src/Requestarr.sln` | `backend` (patch and minor), `backend-major`, `backend-security` |
| Web app packages (npm, yarn) | `package.json`, `yarn.lock` | `frontend`, `frontend-major`, `frontend-security` |
| GitHub Actions | `.github/workflows` | `actions`, `actions-major`, `actions-security` |
| Base images (Docker) | `docker/Dockerfile` | `images`, `images-major`, `images-security` |

So each kind sends at most one pull request a week for its patch and minor updates and one for its major updates. Security fixes come as soon as GitHub publishes the advisory, also one pull request per kind.

**What happens to them** (`.github/workflows/dependency-updates.yml`, `.github/dependency_updates.py`):

- A new update is sorted. Patch and minor get the **automatic update** label. Major updates, and updates Dependabot can't size, get **needs review** and a comment, and wait. A security fix follows the same rule by size, and also gets **security**. It gets **for admins** too when the fix is in something Requestarr ships: the backend, the base images, or a web app package the built app contains (followed through `yarn.lock` from `dependencies`, not `devDependencies`).
- Automatic updates go one at a time, oldest first. Nothing is committed to an update: it carries no version and no changelog lines (a dependency update changes nothing users or admins see, and the Changelog check knows Dependabot's pull requests), so its own `build` runs on Dependabot's commit like any pull request's. The workflow waits for that `build`, merges the update if it passed (with every test project, since an update can break the inherited code; [Continuous integration](#continuous-integration)) and starts on the next one. Until build numbers, the workflow added a version commit, and GitHub held the builds of those commits for an approval; that's gone with it.
- A security fix labelled **for admins** is named in the next build sent to testers: the staging promotion adds one line to that build's For admins section, "**Security update:** parts Requestarr is built from were updated to fix known security problems, so update when you can."
- If an automatic update fails `build`, or its build is held for an approval, it is moved to **needs review** with a comment. One that conflicts with `dev` is rebased by Dependabot on its own.
- The workflow runs when an update opens or changes, when `dev` moves, and every hour as a fallback (GitHub can run scheduled workflows late or skip them). It waits for an update's build itself, because GitHub starts no workflow when a merge it made lands.
- A package used in more than one project must have its version set in one place, or an update moves only some of them and `build` fails. NUnit, for example, comes only from `Requestarr.Test.Common`.

**Major updates and held updates** are resolved at the start of the next goal, before any new feature: fix what breaks and merge, or close with the reason. A big group is split into pull requests that each pass on their own.

**Versions held to Servarr's.** The packages, .NET and Node that Requestarr shares with Servarr move to a new major version when Servarr does, so code taken from Prowlarr or Sonarr keeps working. `.github/dependabot.yml` ignores the next major version of each; patch and minor updates still come, and GitHub still raises an alert for a security problem in any of them. `python3 .github/held_updates.py`, run at the start of every goal, lists the packages Prowlarr has moved past ours on. .NET, and System.Drawing.Common with it, follows Prowlarr's `global.json`; Node follows the version in Sonarr's `package.json`. FluentAssertions also stays on 7 because 8 needs a paid license for commercial use.

**Security fixes reach the owner** three ways: the pull request carries the **security** label; a fix in something Requestarr ships puts a "Security update" line in the next build's For admins section, so it shows in the admins' version post; and the automation checks for security fixes merged into `dev` that `qa` doesn't have yet at the end of every task and names them in the completion banner's "Needs you" line, so the owner can promote sooner than usual.

Repository settings this relies on: default branch `dev`, auto-merge allowed, Dependabot security updates on.

## Docker stack

Two local stacks run side by side, each with its own Requestarr and dedicated Sonarr, Radarr and Lidarr test instances:

| Stack | Runs | Discord | Who uses it |
|---|---|---|---|
| **QA** (the default) | the `qa` branch | the QA server and bot: `DISCORD_*` in `docker/secrets.env` | the owner's manual QA |
| **dev** (`-Stack dev`) | the `dev` branch | the dev server and bot: `DEV_DISCORD_*` | Automated and live testing |

One command builds Requestarr from the stack's branch, starts it, waits for every health check, and runs the checks. On Windows, from a normal PowerShell tab in the repo folder:

```powershell
.\docker\dev.ps1 up               # the QA stack, from qa
.\docker\dev.ps1 -Stack dev up    # the dev stack, from dev
.\docker\dev.ps1 stacks           # both, side by side
```

With Git Bash, Linux or macOS, `docker/dev.sh up` does the same (`--stack dev` for the dev stack). Both scripts have the same commands; the examples below use `dev.ps1`, and every command acts on the QA stack unless you add `-Stack dev`.

The image is built from the branch as it is on GitHub (`origin/qa` or `origin/dev`, fetched first), from committed files only, so a stack runs exactly that commit whatever is checked out or changed locally. `--ref <branch or commit>` builds another one (for trying a branch before it merges). `check` and `stacks` show which branch and commit each stack was built from.

**How they keep apart.** Each stack is its own Compose project (`requestarr-qa`, `requestarr-dev`), so container names, volumes and the network are separate. Each has its own image (`requestarr:qa`, `requestarr:dev`) and its own ports, and its Requestarr gets only its own bot's token and server: the compose file passes nothing else from `docker/secrets.env`.

**What it needs.** Docker Desktop, running, and Git. Python 3 for `check`'s Discord lines, the resets and `fake-download` (from https://www.python.org/downloads/, with "Add python.exe to PATH" ticked); `dev.ps1` checks for both and says what's missing. Don't run `dev.sh` by typing `bash` in PowerShell: that can start WSL's bash, which may not reach Docker Desktop or Python the same way. Use `dev.ps1`, or Git Bash.

**If PowerShell says running scripts is disabled.** That message comes from PowerShell before the script starts. Run this once, then `dev.ps1` works in every new tab:

```powershell
Set-ExecutionPolicy -Scope CurrentUser RemoteSigned
```

If you can't change the policy, `.\docker\dev.cmd` takes the same commands and runs `dev.ps1` for that one run whatever the policy is.

Ports come in one band per environment, so the first digit says which one you're on, counting down to the standard ports: dev 3xxxx, QA 2xxxx, and the standard 9797, 8989 and 7878 are left for a real install. Inside Docker every container keeps its standard port, so Sonarr and Radarr reach Requestarr's webhook as `http://requestarr:9797` whatever the band.

| Service | QA stack (localhost only) | Dev stack (localhost only) | Notes |
|---|---|---|---|
| Requestarr | http://localhost:29797 | http://localhost:39797 | provisioned from `docker/provisioning.yml` |
| Sonarr (test) | http://localhost:28989 | http://localhost:38989 | root folder `/data/tv`, no login (localhost-bound) |
| Radarr (test) | http://localhost:27878 | http://localhost:37878 | root folder `/data/movies`, no login (localhost-bound) |
| Lidarr (test) | http://localhost:28686 | http://localhost:38686 | root folder `/data/music`, no login (localhost-bound) |
| Plex (test) | http://localhost:23400 | http://localhost:33400 | a real Plex Media Server, claimed by the throwaway test server owner's Plex account (see Plex test accounts below) as "Requestarr QA test Plex" or "Requestarr Dev test Plex"; its libraries are the test Sonarr's, Radarr's and Lidarr's folders |
| SABnzbd (test) | none | http://localhost:38080 | dev only, and only when started with `real-apps` (see Real downloads on dev below) |
| plex.tv stand-in | none | http://localhost:33401 | dev only: plays Plex's account service, so Plex sign-in, the server list and sharing work without a Plex account, for the fast checks; `/stand-in/shares` lists the shares it holds, and `/stand-in/plex-pass?active=false` (a POST) takes Plex Pass off its account until it restarts. QA's Requestarr uses real plex.tv |

Other commands:

- `check`: health and status checks: which branch and commit the stack runs, Requestarr, whether fast votes are on, its Discord bot (online, which server, registered commands, the latest what's new posts; read only), and the test backends.
- `stacks`: both stacks side by side: branch and commit, version, address, and whether each bot is online.
- `reset-test-backends`: wipes the stack's test Sonarr, Radarr and Lidarr back to empty and reconfigures them.
- `reset-qa`: a clean slate for QA. It deletes Requestarr's channels, categories, the members role and any role of a member's own left from before members were named on their channels, in the QA Discord server. It keeps the bot's role, the Requestarr Admin role and everything else. It also wipes the QA stack's Requestarr database and test backends, then starts Requestarr again from `qa`. The bot recreates `#requestarr-admin` and its pinned panel, so the server is ready for testing. Fast votes are always off after it. Add `--stopped` to leave Requestarr stopped. The old name, `reset-uat`, still works.
- `reset-dev`: the same for the dev stack and the dev server. Live tests run after `reset-dev --stopped`, and `reset-dev` afterwards brings the dev stack back.
- `down`: stops the stack; data is kept. `up` starts it again.
- `logs requestarr`: follows the Requestarr logs (Ctrl+C to stop).
- `init`: creates `docker/secrets.env` (see Secrets below); `up` runs it.
- `plex-sign-in`: signs in the two throwaway Plex test accounts (see Plex test accounts below), then claims the stack's test Plex. `plex-status` says which are signed in.
- `real-apps`: dev only, off unless asked for: your own Prowlarr's indexers and a test SABnzbd for the real download test (see Real downloads on dev below).

### Helpers for testing by hand

The test Sonarr, Radarr and Lidarr have no indexer or download client, so nothing ever downloads, and removal votes take days. These helpers reach those states by hand. They only ever touch the chosen stack's own containers (Compose project `requestarr-qa`, or `requestarr-dev` with `-Stack dev`).

| Command | What it does | What to expect in Discord |
|---|---|---|
| `stop-backend sonarr` (or `radarr`) | Stops only that test instance. | Within a minute Requestarr notices; after 3 minutes it posts a down alert in `#requestarr-admin`, new requests of that type say they're paused, and the instance waits in `/admin requests`. After 30 minutes the alert offers **Announce to users**. |
| `start-backend sonarr` (or `radarr`) | Starts it again. | Within a minute, "… is back after N minutes" in `#requestarr-admin` (if it had alerted), and requests work again. |
| `fake-download movie "Dune"` | Makes a movie that is already in the test Radarr look downloaded: a placeholder file (it takes no disk space) is handed to Radarr's own Manual Import, owned by its app user, exactly as a real download is imported. Radarr then sends its normal import webhook to Requestarr (the backup poll would find it too). Request the title in Discord first. | The request message is reposted as **Available**, mentioning the requester and followers; its card in `#requestarr-feed` says it's ready. |
| `fake-download tv "Severance" 1` | The same for every aired episode of that season in the test Sonarr. Each file is named like a release, `Severance.S01E02.1080p.WEB-DL.x264-FAKE`, which Sonarr records for the import. | **Partly available** while other requested seasons are missing; **Available** once every requested season is there. |
| `fake-download music "Portishead" "Dummy"` | The same for every track of that album in the test Lidarr: each track gets a second of silence as a WAV file (Lidarr reads the file, so it can't be empty), named for the track, and handed to Lidarr's Manual Import for the album's monitored release. | The album's tracks have files; music requests for it become **Available**. |
| `fake-download movie "Dune" "Bluray-1080p"` (or `music "Portishead" "Dummy" "FLAC"`) | The same, as a copy of the quality named (the app's own name for it), over the files already there. | An upgrade waiting for it finishes: the title leaves its temporary profile within 5 minutes. |
| `fake-download blackhole on` (or `off`) | Makes (or removes) `/data/blackhole/torrents` and `/data/blackhole/watch` in the test Sonarr's container, for a **Torrent Blackhole** download client with Save Magnet Files on. A release pushed to Sonarr (its API's release push, with a magnet link) is then recorded as grabbed, so a grab can be marked failed and blocked; the live replace episode check does this. | Nothing by itself. |
| `fast-votes on` | Local test stacks only: new removal votes close after **5 minutes**, requesters have **5 minutes** to answer, reminded at **minute 3** (instead of 7 days, 7 days and day 5). Removals already open keep their times. | Within a minute, a **🧪 Dev: fast votes are on** notice in `#requestarr-admin`, naming the real settings, so nobody takes the minute timings for them. |
| `fast-votes off` / `fast-votes status` | Back to the real settings / says which is on. | **🧪 Dev: fast votes are off** in `#requestarr-admin`. |

**A throwaway Bazarr.** `docker/test-bazarr.py` starts one linked to the dev stack's (or a lane's) test Sonarr and Radarr for the live subtitles check, and removes it afterwards: `up` with the title folders to use, `files`, `stop`, `down`. It first puts a small real video over the placeholder ones in those folders, with English (Full, SDH and Forced), French, Japanese and Icelandic subtitles inside. The video itself is Bazarr's only source of subtitles, so the check decides what can be found and no subtitle site is asked.

**Test apps for movie and show versions.** `docker/test-editions.py` gives the dev stack (or a lane) a second Radarr and Sonarr for Special editions, and gives all four test apps `docker/stand-in-indexer.py`, an indexer with invented releases, for the live versions check: `up`, `deliver` (what the apps have asked for arrives and is imported), `releases`, `down`. The apps do all the searching, choosing and importing themselves; nothing is downloaded and no real indexer is asked. Another check can use the indexer on its own: `TITLES` in it says which titles it has and in which versions.

**Titles that are easily mixed up** (they differ only by "The", or one's name starts the other's)**.** `docker/test-similar-titles.py` lets the test Sonarr and Radarr of the dev stack (or a lane) find and download from `docker/stand-in-downloads.py`, and starts a Plex with no account that matches the test media itself, for the live similar titles, fix in Plex, other titles' files and library repair checks: `up`, `down`, `damage "<path>"`, which makes one of its files unreadable, and `make`, `song`, `remove`, `away`, `back` and `files`, which change and list the library behind everyone's back. That Plex may delete files, so a check can prove none goes. Plex reads a file once: one damaged after that still counts as playable there. The check tells the stand-in what can be found: each release with the ID an indexer lists it under, which can be another title's.

Fast votes can't be on anywhere but a local test stack: they need a marker file in Requestarr's data folder (what `fast-votes on` creates) *and* the `REQUESTARR_DEV_STACK` variable that only `docker/compose.yaml` sets; any other install ignores the file. They stay on across `up`/`down` until you turn them off, and `reset-qa` and `reset-dev` always start with them off.

Host ports can be changed in `docker/secrets.env`: `REQUESTARR_PORT`, `SONARR_TEST_PORT` and `RADARR_TEST_PORT` for the QA stack, the same names starting `DEV_` for the dev stack (and `DEV_SABNZBD_TEST_PORT`). Neither stack touches another deployment.

### Real downloads on dev

The real download test searches real indexers and downloads real files, which no other check does. It's started by hand, never by a promotion's checks or GitHub. Two things are entered once, by hand, and kept:

```powershell
.\docker\dev.ps1 real-apps prowlarr    # asks for your own Prowlarr's address and its API key (Settings, General)
.\docker\dev.ps1 real-apps sabnzbd     # starts the test SABnzbd at http://localhost:38080: add your servers there
```

| Command | What it does |
|---|---|
| `real-apps prowlarr` | Asks for the address and the key (hidden while you type), checks them, and keeps them. Run it again to change them. |
| `real-apps sabnzbd` | Starts the test SABnzbd, reachable from this PC only. It downloads to `/data/real-test`, a scratch folder on the test media. |
| `real-apps start` | Starts SABnzbd and links the test Sonarr and Radarr to it and to every Usenet indexer turned on in Prowlarr, each through Prowlarr's own address for that indexer. RSS and automatic search are off on every one, so only the test grabs anything. The links are made afresh each time. |
| `real-apps stop` | Removes those links and stops SABnzbd. What was entered stays. |
| `real-apps status` | Whether Prowlarr is entered, whether each test app is linked, and whether SABnzbd is on. |
| `real-apps unlink` | Only removes the links. A promotion's checks run it first, so their results never depend on an indexer. |
| `real-apps forget-prowlarr` | Removes the links, then forgets the address and the key. |

**`/replace` and `/upgrade` with real downloads** (`LiveRealDownloadsFixture`): old films and an old show, picked to be small, downloaded for real and then replaced or upgraded through the dev server's own bot, as the test member. In Git Bash, with the dev stack's Requestarr stopped (it watches the same test apps) and `real-apps start` done:

```bash
set -a; . docker/secrets.env; set +a
cd _tests/net10.0
QA_CHECKS_LANE=lane1- dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveRealDownloadsFixture" --logger "console;verbosity=detailed"
```

Run one test at a time and look at what it says. `the_titles_have_releases_at_both_qualities` only searches: run it first, since what the indexers have changes. Each test turns automatic search on for the linked indexers and off again after; turn Interactive Search off on one in the test Sonarr and Radarr to leave it out. A test removes its titles, downloads and messages; then `python docker/reset-discord.py --lanes` removes its channels, and `real-apps stop` the links.

- **Kept through everything.** The address and key are on one Docker volume and SABnzbd's settings on another. `up`, a rebuild, `reset-dev`, a promotion's checks and a restart of the PC leave both alone. A reset deletes the test Sonarr's and Radarr's settings, links included; `real-apps start` makes them again. SABnzbd is started again after a reset if it was on. Only deleting the volumes `requestarr-dev_real-apps` and `requestarr-dev_sabnzbd-test-config` in Docker loses them.
- **Prowlarr is only read and searched.** `docker/real-apps.py` lists its indexers and changes nothing there. Searches and grabs count against the limits set in it.
- **Nothing entered is shown.** The commands never print the address, the key or an indexer's name.

### Secrets

`init`, which `up` runs, creates `docker/secrets.env` from `docker/secrets.env.example`. It generates random local test keys (and adds any a newer `secrets.env.example` has, to an existing file, without showing them) and leaves the Discord and Plex values for you to fill in: `DISCORD_BOT_TOKEN`, `DISCORD_APPLICATION_ID` and `DISCORD_TEST_GUILD_ID` for the QA server's bot, and `DEV_DISCORD_BOT_TOKEN`, `DEV_DISCORD_APPLICATION_ID` and `DEV_DISCORD_GUILD_ID` for the dev server's bot (a separate bot application, invited only to the dev server). `docker/secrets.env` is gitignored. Never commit real values, and never put them in code, docs, or comms.

### Plex test accounts

The live plex.tv check runs Plex sharing against real plex.tv, with two free throwaway Plex accounts made only for it: a **test server owner**, whose account claims each stack's test Plex, and a **test member**, who gets the invite, accepts it and reads back what they see. Never use a real Plex account for either.

Sign them in once, with Plex's own sign-in (nobody types a token or password):

```powershell
.\docker\dev.ps1 -Stack dev plex-sign-in --owner-email <test owner's email> --member-email <test member's email>
```

For each account in turn it shows `https://plex.tv/link` and a code: open the link in a private window, signed in to Plex as that account, and enter the code. The tokens go into `docker/secrets.env` (`PLEX_TEST_OWNER_TOKEN`, `PLEX_TEST_MEMBER_TOKEN`) and are never printed. The emails are recorded the first time, and a later sign-in as any other Plex account is refused, so a real account can't be stored by mistake. An account still signed in is skipped, so running it again only asks for what's missing.

Once the test server owner is signed in, `up`, `reset-qa` and `reset-dev` claim the stack's test Plex for that account (each stack's under its own name) and give it its test libraries. Before that, the test Plex runs unclaimed and only the stand-in checks use it.

### The test member on the stacks

After claiming the test Plex, `up`, `reset-qa` and `reset-dev` set up the Discord test member (the first of `DISCORD_TEST_MEMBERS`), so their member page in the web app shows a linked Plex account as a real member's would (`docker/test-member.py`, the owner, 2026-12-04). Everything goes through Requestarr's own paths, never a database edit:

1. **Plex connected**, only when the stack's Requestarr has no Plex connection: signed in at dev's plex.tv stand-in, or on QA (which uses real plex.tv) as the test server owner; the stack's own test Plex picked by its name (never another the account lists) and its libraries mapped as Requestarr first guesses them.
2. **The test member onboarded** from Add member with the server's default access, or unsuspended, or onboarded again after a removal.
3. **Their Plex account linked** from their member page to the test member Plex account, by the username plex.tv gives its stored sign-in (no address is written anywhere). Requestarr shares the libraries their access allows: on dev with the stand-in, on QA on real plex.tv, where the invite is accepted as the member.
4. **Dev only: Pokémon (1997) requested as theirs**, approved if it waits, so its page shows the shipped series fix and the test Sonarr holds it with the fix's tag and release profile. Nothing downloads (the test Sonarr has no indexers). No live check removes it. If the test Sonarr loses it anyway (`reset-test-backends` on its own), the setup says so: Requestarr can't send an approved request again, and `reset-dev` makes it afresh.

Each step is skipped, saying why, when what it needs is missing (the bot isn't connected, the member isn't in the server, the Plex test accounts aren't signed in); the stack still starts. Nothing already in place is changed, so it's safe on every `up`. The stack check's Discord section has a line for how the test member stands.

The request in step 4 uses `POST /api/v1/dev/requests`, which makes a member's request through the request service as theirs (every season). It answers only on a local test stack (`REQUESTARR_DEV_STACK`, which only `docker/compose.yaml` sets) and not found anywhere else: a member's request otherwise only ever comes from Discord, and the stack can't press Discord's buttons as a member.

Dev's plex.tv stand-in keeps its shares on its own volume, so a restart of the stand-in (or of the PC) doesn't lose the member's share while Requestarr still has it; a link made after a reset ends any share the stand-in kept for that account from before. The live Plex checks leave the test member's share alone: the stand-in checks end only their own shares (by account, or one share by its id), and the plex.tv checks end only the dev test Plex's shares and invites on real plex.tv, keeping the two accounts Plex friends, which QA's share needs. The live checks that onboard and remove the test member act in their own Requestarr, so the stack's data is untouched; `reset-dev` afterwards, as usual, sets the member up again in the dev server.

## Provisioning file

Sets Requestarr's settings from a file at every start, instead of in the web app. Optional.

### Set it up

Create both files in the folder with `compose.yaml`.

1. Create `secrets.env`. Keep it out of version control. On Linux, run `chmod 600 secrets.env`.

   ```ini
   REQUESTARR_ADMIN_USERNAME=admin
   REQUESTARR_ADMIN_PASSWORD=choose-a-long-password
   # At least 20 random characters, such as from: openssl rand -hex 16
   REQUESTARR_API_KEY=
   # Developer Portal: Bot
   DISCORD_BOT_TOKEN=
   # Developer Portal: General Information
   DISCORD_APPLICATION_ID=
   # Discord, Developer Mode on: right-click the server, Copy ID
   DISCORD_GUILD_ID=
   SONARR_API_KEY=
   RADARR_API_KEY=
   ```

2. Create `provisioning.yml`:

   ```yaml
   version: 1

   general:
     instanceName: Requestarr
     logLevel: info

   auth:
     method: forms
     required: enabled                   # or disabledForLocalAddresses
     username: ${REQUESTARR_ADMIN_USERNAME}
     password: ${REQUESTARR_ADMIN_PASSWORD}
     apiKey: ${REQUESTARR_API_KEY}

   discord:
     botToken: ${DISCORD_BOT_TOKEN}
     applicationId: ${DISCORD_APPLICATION_ID}
     guildId: ${DISCORD_GUILD_ID}

   availability:
     webhookUrl: http://requestarr:9797  # Requestarr's address for media managers

   backends:
     sonarr:
       - name: Sonarr
         url: http://sonarr:8989
         apiKey: ${SONARR_API_KEY}
         qualityProfile: HD-1080p
         rootFolder: /tv
     radarr:
       - name: Radarr
         url: http://radarr:7878
         apiKey: ${RADARR_API_KEY}
         qualityProfile: HD-1080p
         rootFolder: /movies
   ```

3. In `compose.yaml`, change these parts under `requestarr:`

   ```yaml
       env_file: secrets.env
       environment:
         TZ: Etc/UTC
         REQUESTARR_PROVISIONING_FILE: /provisioning/provisioning.yml
       volumes:
         - ./config:/config
         - ./provisioning.yml:/provisioning/provisioning.yml:ro
   ```

4. Run `docker compose up -d`.

**Result:** the log says `Provisioning applied from /provisioning/provisioning.yml`. Settings from the file are read-only in the web app.

### Change a setting

1. Edit `provisioning.yml` or `secrets.env`.
2. Run `docker compose up -d --force-recreate`.

### Rules

| In the file | Effect |
|---|---|
| `${NAME}` | Replaced with the value from `secrets.env` |
| `${NAME:-default}` | Uses `default` when the value is empty |
| A key that's set | Overrides the web app |
| A key that's left out | Keeps the web app's setting |
| A connection you remove | Turned off, not deleted |
| A mistake | Shown under **System → Status** and in the log, with the line or variable |

Upgrades and Plex can only be set in the web app.

### Connection keys

`sonarr`, `radarr` and `lidarr` each take a list.

| Key | Required | Values | Default |
|---|---|---|---|
| `name` | Yes | Unique name | |
| `url` | Yes | Address, without `/api` | |
| `apiKey` | Yes | `${NAME}` from `secrets.env` | |
| `browserUrl` | | Address for links | Same as `url` |
| `qualityProfile` | | Name or ID | The first one |
| `rootFolder` | | A folder that exists in the app | The first one |
| `seriesType` | | Sonarr: `standard`, `daily`, `anime` | |
| `metadataProfile` | | Lidarr: name | Standard, or the first one |
| `purpose` | | `everything`, `anime` (Sonarr), `specialEditions` (Sonarr, Radarr), `nothing` | |
| `defaultAccess` | | `auto`, `approval`, `off` | `auto` |
| `applySeriesFixes` | | `global`, `on`, `off` | `global` |
| `defaultVersion` | | See below | `standard` |
| `extendedEpisodes` | | Sonarr: `replace`, `separate` | `replace` |
| `enabled` | | `true`, `false` | |
| `pollingOnly` | | `true`: check downloads on the timer only | |

**`defaultVersion` values:**

| App | Values |
|---|---|
| Sonarr | `standard`, `extended` |
| Radarr | `standard`, `extended`, `directors`, `final`, `unrated`, `uncut`, `uncensored`, `ultimate`, `imax`, `openmatte`, `remastered`, `restored`, `special`, `collectors`, `anniversary`, `assembly`, `rogue`, `imperial`, `diamond`, `signature`, `redux`, `encore`, `despecialized`, `fanedit` |

**`anime`, for a Sonarr.** A list you leave out keeps its default.

```yaml
      anime:
        enabled: true          # false: no Dub or Sub on this Sonarr
        language: dub          # dub (default) or sub
        dub:
          required: [Dual Audio, Dual-Audio, Dubbed, English Dub]
        sub:
          ignored: [Dubbed, English Dub]
```

### Other keys

All optional. Values shown are the defaults, unless a comment says there's none. Add each line under its heading if your file already has that heading.

```yaml
general:
  urlBase: /requestarr                     # no default: for a reverse proxy with a path
  allowedHosts: requestarr, 192.168.1.10   # no default: any name is accepted

discord:
  adminRoleName: Requestarr Admin
  adminRoleId: 123456789012345678          # no default: use a role you already have

availability:
  pollMinutes: 15                          # at least 5

removal:
  voteDays: 7
  requesterTimeoutDays: 7
  reminderDay: 5                           # 0: no reminder
  deleteFiles: false

accessRequests:
  denialCooldownDays: 7
  spam:
    windowMinutes: 60
    shortCooldownClicks: 5
    shortCooldownMinutes: 1
    longCooldownClicks: 10
    longCooldownHours: 24
    blockClicks: 5
    blockWithinHours: 24

auditLog:
  keepFor: 1 year                          # 90 days, 6 months, 1 year, 2 years or forever

importedHistory:
  whenOnboarding: false

botProfile:
  keepUpToDate: true
  takeOver: false

tmdb:
  apiKey: ${TMDB_API_KEY:-}                # your own key instead of the included one

bugReports:
  fileIssues: false                        # true: each report becomes a public GitHub issue. Always on in the beta.
  githubToken: ${GITHUB_ISSUES_TOKEN:-}
  repository: Requestarr/Requestarr
  reportsPerDay: 5                         # per person
  minutesBetween: 2                        # per person, between two reports
```

| Key | Note |
|---|---|
| `allowedHosts` | List every name and address Requestarr is reached by, including the one your apps use. Others are refused. Not needed when sign-in is required everywhere. |
| `githubToken` | Needs permission to write issues on `repository`. Without it, no report is filed. |

The port is set in `compose.yaml`.

## Discord interaction harness

Handlers implement `IInteractionHandler` (`src/NzbDrone.Core/Requestarr/Discord/Interactions`). They see only `DiscordInteraction` and `IInteractionResponder`, never Discord.Net types. Tests drive them through the real dispatcher with no Discord connection:

```csharp
var harness = new InteractionHarness(handlerUnderTest);
var run = await harness.SendAsync(FakeInteraction.SlashCommand("request movie").WithOption("query", "Dune").By(userId).InChannel(channelId));
run.LastReply.Content.Should().Contain("Dune");

await harness.SendAsync(FakeInteraction.Button("request-approve:42").By(adminId).WithRoles(adminRoleId));
```

See `src/Requestarr.Core.Test/Discord/Harness`. `FakeRadarr` and `FakeSonarr` stand in for the backends in the same scenarios.

Live checks are tagged `ManualTest`, so they never run in CI. They read their keys from `docker/secrets.env`, and they only ever use the dev environment: the dev Discord server and bot (`DEV_DISCORD_*`) and the dev stack's test Sonarr, Radarr and Lidarr (`LiveDev` in the test harness; in the automated run, its lane's own). Run by hand, outside a lane, they use Requestarr's real names in the dev server, so stop the dev stack's Requestarr first (`reset-dev --stopped`). Nothing in them reads the QA server's or the QA stack's values, and a unit test keeps it that way, so automated testing never interrupts the owner's QA.

They only ever onboard, suspend or request as the members named in `DISCORD_TEST_MEMBERS` (comma-separated Discord IDs or usernames of your test accounts; an ID keeps working if the account is renamed) who are in the dev server. Everyone else is left alone. Set it in your shell, or in `docker/secrets.env`; with no named member in the dev server, the checks that need one are skipped. `LiveAnnouncementsFixture` shortens the outage thresholds to 15 and 30 seconds; set `LIVE_REAL_THRESHOLDS=1` to wait the real 3 and 30 minutes.

```bash
set -a; . docker/secrets.env; set +a
export DISCORD_TEST_MEMBERS=yourtestaccount
cd _tests/net10.0
dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveDiscordFixture" --logger "console;verbosity=detailed"
dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveBackendFixture" --logger "console;verbosity=detailed"
dotnet test Requestarr.Core.Test.dll --filter "FullyQualifiedName~LiveReadBackFixture" --logger "console;verbosity=detailed"
```

For each change, test in this order, all on the dev stack:

1. `.\docker\dev.ps1 reset-dev --stopped` (or `docker/dev.sh reset-dev --stopped`)
2. Run the Discord live check. It runs its own bot, so the dev stack's Requestarr must be stopped.
3. Merge into `dev`, then run `.\docker\dev.ps1 reset-dev` (or `docker/dev.sh reset-dev`). It runs `dev` on a clean dev server with the admin channel and panel.
4. Run the read-back.

- **Discord:** checks the admin role, the registered commands, onboarding (no role of the member's own, their channel naming them), permission read-back, moving a member off an old role of their own, the next users group's name, and the pinned panels in the dev server. It then deletes what it created. It never onboards a member who already has a request channel.
- **Read-back:** reads the running dev stack's registered commands, panels and each member's pinned welcome over REST. It changes nothing.
- **Backends:** requests a movie and a show into the dev stack's test Radarr and Sonarr only, and reads back what they stored. The titles are left there. Automating Discord user accounts is not allowed. End-to-end checks use the bot's real effects in the dev server, plus a short manual pass in the Discord app.
