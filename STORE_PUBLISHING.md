# Publishing StreamsPlayer to the Microsoft Store (MSIX)

Reusable, StreamsPlayer-specific playbook, adapted from the CyrFlip/FastMediaSorter
MSIX pattern. The product is already reserved in Partner Center; this document is
the step-by-step to build, submit, and update.

## Reserved identity (permanent - supply on every submission)

| Field | Value |
| --- | --- |
| Store title (reserved app name) | `Streams Player` |
| In-app / docs wordmark | `STREAMS Player` |
| `Package/Identity/Name` | `SZA.StreamsPlayer` |
| `Package/Identity/Publisher` | `CN=F98ACEDB-1E22-4C39-AF63-F9FCFE807DCD` |
| `Package/Properties/PublisherDisplayName` | `SZA` |
| Package Family Name | `SZA.StreamsPlayer_fdk7e19xt9z9j` |
| Store ID | `9NBTD5SXB8TB` |
| Store link (live) | `https://apps.microsoft.com/detail/9NBTD5SXB8TB` |
| IARC Global Rating ID | `7fd02683-3ef9-8606-8fb0-3f68aa55f8fc` |
| IARC rating date / storefront | `2026-07-23` · Microsoft |

`publishing/msix/build-msix.ps1` reads the three identity values from `publishing/msix/identity.json` (and stops without it), so a plain build is correctly identified.

## Why this path

Microsoft re-signs the MSIX at certification, so no paid code-signing certificate
is needed, and a Store-signed build avoids SmartScreen/AV false positives. The
individual developer account is free.

---

## Phase 1 - Pre-flight (code)

- Release-parity gate green: `./scripts/check.ps1` → Release build + `dotnet test` (expected: 0 errors, all tests pass).
- Version set in `Directory.Build.props` (`YY.MMDD.HHmm`), later than every published version. The MSIX version is remapped to `YY.MMDD.HHmm.0` by the build script.
- Local state already lives under `%LOCALAPPDATA%\StreamsPlayer`; catalog refresh is explicit (no background downloads). No MSIX file/registry-virtualization changes are required - the app writes only to its own per-user profile and does not rely on other processes reading those files.

## Phase 2 - Build the package

```powershell
# Uses the reserved identity by default. Unsigned = Store-ready (Microsoft signs at certification).
# ALWAYS pass -Version on a release. Without it the script stamps the clock at the moment it runs,
# not the version being released, and you get a package whose name and Identity Version disagree with
# the tag, the GitHub Release and the winget manifest (observed on 26.0819.0156, which first built as
# 26.0819.0217). The argument takes the four-part form - the released YY.MMDD.HHmm plus ".0".
./publishing/msix/build-msix.ps1 -Version <YY.MMDD.HHmm>.0

# Ad-hoc local package, where a fresh clock stamp is exactly what you want:
./publishing/msix/build-msix.ps1

# Local sideload test only (never upload a self-signed package):
./publishing/msix/build-msix.ps1 -SelfSign -Version <YY.MMDD.HHmm>.0
```

The package declares one `Application`. The console companion's `Application` and its alias `StreamsPlayerCli.exe`
are left out unless the build runs with `-Companion`, because Partner Center refuses a second `Application` hidden
from the Start list from an account without the `HeadlessAppBypass` waiver (it rejected 26.1117.1838 for it; the
waiver was requested on 2026-11-17, support request 2611170050005443). Pass `-Companion` only once the waiver is on
the account - `publishing/msix/README.md`, "The console companion (SP-0275)".


Output: `publishing/msix/dist/StreamsPlayer-<version>-windows-x64.msix`.
The package bundles `LICENSE.txt` (MIT) **and** the repo-root `THIRD-PARTY-NOTICES.txt`
(LibVLC/VLC LGPL+GPL, FFmpeg/Flyleaf) - required because the app redistributes
LGPL/GPL native media libraries. Do not remove the notices file. The same file
ships inside the portable release zip, for the same reason - the obligation
belongs to the redistribution, not to one packaging format.

Requires the Windows SDK (`makeappx.exe`, and `signtool.exe` for `-SelfSign`):
`winget install Microsoft.WindowsSDK`.

## Phase 3 - Verify locally

`./publishing/msix/build-msix.ps1 -SelfSign` prints the `Import-Certificate` (run as admin)
and `Add-AppxPackage` commands. Install, launch from the Start menu, and confirm:
catalog refresh, audio playback, Grid thumbnails, the video player (always-on-top,
F11/Escape fullscreen), and language switching - including one right-to-left
language, where the whole layout mirrors.

## Phase 4 - Listing materials (all present in this repo)

| Item | Source |
| --- | --- |
| Copy deck, one file per listing language | `publishing/msix/listing/<listing-code>.txt` - see `publishing/msix/listing/README.md` |
| Shared rows, search terms, forbidden terms | `publishing/msix/listing/shared.txt`, `search-terms.txt`, `forbidden-terms.txt` |
| Import-ready listing CSV (all thirteen columns) | built by `tools/store/build-store-listing-csv.ps1` - see "Listing import via CSV" below |
| Real in-app screenshots, one per language - the lead image, the video-channel grid | `assets/store/app-<listing-code>.png` - regenerate with `tools/store/capture-store-screenshots.ps1`; the site's copy follows with `tools/site/export-site-screenshots.ps1` |
| Screenshots | `assets/store/app-<code>.png` - captured from the real build by `tools/store/capture-store-screenshots.ps1` |
| Real in-app screenshots (recommended to add before submit) | `tools/store/capture-app.ps1 -Name <shot>` |
| Banner | `assets/store/banner-1280x360.png` |
| Privacy policy | `docs/privacy.html` → `https://serzhyale.github.io/StreamsPlayer/privacy.html` |
| Category | Primary **Entertainment**, secondary **Music** |
| Price | Free (Retail price dropdown) |

**Screenshots - do this before submitting:** the lead image in every language is the
video-channel grid from `tools/store/capture-store-screenshots.ps1`, recaptured from the
build being submitted. Extra genuine captures are stronger than composed cards; take them
with `tools/store/capture-app.ps1` for: (1) catalog List mode, (2) the video player with
controls, (3) the compact radio panel, (4) the Tools window. Upload the real shots; keep
1-2 composed cards only if you want a titled
lead image.

### Listing import via CSV

The copy lives in `publishing/msix/listing/` as one plain-text deck per listing language. The CSV is **built**,
never hand-edited: Partner Center requires the `Field`, `ID` and `Type` columns to match the file it
generated for the current submission, and the `ID` numbers are account-specific and undocumented, so
the export is the column contract.

1. **Add every language to the submission first.** Store listings → *Manage additional languages*.
   An import cannot create a column. A language that is not already there has its copy dropped
   **silently** - no error, no warning, nothing in the report.
2. **Re-take the export every time.** App overview → **Store listings → Export listing**. The export
   carries the current submission's asset URLs and defines which columns the next import will accept;
   yesterday's export is not safe to reuse.
3. Build the import file:
   ```powershell
   pwsh -NoProfile -File tools/store/build-store-listing-csv.ps1 `
     -Export tmp/exported-listing.csv
   ```
   Add `-ReplaceCopy` when a claim has changed - by default the builder fills only empty cells, so a
   listing that already reads "English and Russian interface" would keep saying it. Add
   `-ImportFolder publishing/msix/dist/store-listing-import` to stage the CSV beside the screenshots instead.
4. **Import listings → Upload .csv** (or **Upload folder** for the staged variant).

Recorded Partner Center behaviour - all of it learned the hard way, and all of it now enforced by the
builder rather than remembered:

- **Every run writes UTF-8 without BOM** (`WINDOWS-STORE` 0.6 item C). Partner Center exports may
  carry a BOM; `-FillNothing` still writes UTF-8 without BOM and compares after normalising a
  leading BOM and record breaks. A BOM alone does not prove why an import failed
  (`WINDOWS-STORE` amendment 2026-10-17).
- Every field is quoted, records are separated by CRLF, and there is **no** trailing newline.
- Imports can fail per language or be refused whole with an empty error report. The progress label
  need not name the offending language. Start from the last accepted fresh draft export and bisect
  with complete files; never blank cells to isolate the fault. Re-export the draft and compare bytes
  with the complete upload after normalising any leading BOM and record breaks to prove acceptance. A partial import changes the submission, so take a
  new export before another attempt (`WINDOWS-STORE` amendment 2026-10-17).
- A relative image path is rejected in a flat CSV upload - confirmed 2026-07-27, `The value you
  provided is not valid (app-uk.png)`, which is why the flat output carries no image path at all.
  The only value the field accepts is the asset URL of an image **already uploaded to the current
  submission**, so the import can reference screenshots but never create them: upload a new
  language's screenshot in the UI first, then re-export to pick up its asset URL. Whether *Upload
  folder* would accept a relative path is **untested** - the one attempt used the flat upload. Do not
  restate it as fact until someone has actually run it.
- A listing is Incomplete until it has **both** a description and at least one screenshot. A
  text-only language just sits there; Partner Center reports nothing. The builder prints a
  per-language completeness table for exactly this reason.
- **Never copy `OverrideLogosForWin10 = True` into a language with no `StoreLogo` rows of its own.**
  It holds the listing Incomplete with nothing shown on the page - it stranded ten listings once. The
  builder forces it to `False` for any language without its own logos.
- `Title` and `CopyrightTrademarkInformation` are identifiers, not prose: they come from
  `publishing/msix/listing/shared.txt` and are written identically into every column.
- Search terms are **written per listing language** in `publishing/msix/listing/search-terms.<code>.txt`, falling
  back to the English `search-terms.txt` for any language without one. At most seven per language, no
  duplicates within a set, and nothing matching `publishing/msix/listing/forbidden-terms.txt` - the builder exits
  non-zero rather than warning, and checks every set, not just one.
  This reverses the original SP-0034 decision to keep one English set in all thirteen columns. That
  decision bought reviewability and cost discoverability: Store search matches terms literally, and
  nobody types "internet radio" into a Hindi or Arabic query box. The reversal reinstates the risk it
  was avoiding - thirteen sets, of which the owner reads two - so the forbidden list now carries the
  non-Latin transliterations of `iptv` and the per-market competitor names, and the guard is the build
  rather than a reader.
- `-TermsOnly` writes the SearchTerm rows and nothing else. Use it when the submission's copy is
  already right and only the terms are wrong: the import is all-or-nothing per language, so every
  field you re-send is another chance to have a language rejected.
- `ReleaseNotes` ("What's new") is left alone by default; pass `-ReleaseNotesVersion <version>` (with
  `-ReleaseNotesOnly` to leave every other row untouched, or run `tools/store/write-release-notes.ps1 -Export <exported.csv> -Version <version>`)
  to fill `ReleaseNotes` for all thirteen shipped languages from `publishing/msix/listing/release-notes/<version>.<code>.txt`
  (authored `en-us`, `ru`, and `uk` plus any per-language note files, falling back to `en-us` for the rest).
  The builder enforces the 1500-character CRLF-normalised limit, verifies every shipped language column is present,
  and validates the finished CSV with `Assert-ListingCsvDialect` (UTF-8 without BOM, CRLF everywhere, no trailing newline).
- The Russian and Ukrainian bodies call the app "Трансляции" / "Трансляції". The Store *title* is
  "Streams Player" in every language regardless.

`publishing/msix/store-listing-export.sample.csv` is a committed fixture: a real 453-row export with the copy
cells emptied and all thirteen language columns present. It exists so the round trip is checkable
without a Partner Center session:

```powershell
pwsh -NoProfile -File tools/store/build-store-listing-csv.ps1 -FillNothing
```

Given nothing to fill, the output must be **byte-identical** to the input. That is the guarantee that
the builder cannot corrupt an export it does not understand. `.gitattributes` marks the fixture
`-text` so git never normalizes its line endings.

## Phase 5 - Age rating (IARC)

**Status: complete and live.** The IARC questionnaire was answered **fresh** for
this app, producing Global Rating ID `7fd02683-3ef9-8606-8fb0-3f68aa55f8fc`
(rating date 2026-07-23, Microsoft storefront).

The SZA portable rating ID used by FastMediaSorter does **not** transfer here:
StreamsPlayer can open arbitrary third-party live audio/video URLs, which changes
the questionnaire answers (uncurated online content). It was answered honestly: no
accounts, no purchases, no ads, no user-to-user content publishing; the app can
display uncontrolled third-party streams. Keep this rationale for any future
re-rating - do not reuse a rating ID from another app.

## Phase 6 - Content-policy note (StreamsPlayer-specific)

Apps that open third-party streams draw extra review under the Store's
infringing-content policy. Pre-empt it:

- Frame the app as an **internet-radio / live-stream catalog player** (it is), not a
  piracy tool. The listing already leads with the curated catalog.
- The search term `IPTV player` was the most likely trigger. It is **gone**: it now sits in
  `publishing/msix/listing/forbidden-terms.txt`, and the builder fails the run rather than warning if anyone
  puts it back. Do not re-add it to please a keyword tool.
- Paste the runFullTrust justification from `publishing/msix/store-listing.md` verbatim (it
  explains the LibVLC media components, the explicit-refresh network model, and the
  absence of accounts/ads/telemetry, with the source link).

## Phase 7 - Submit / update in Partner Center

1. Partner Center → **Apps and games → Streams Player** (Store ID `9NBTD5SXB8TB`).
2. **Packages** → upload `publishing/msix/dist/StreamsPlayer-<version>-windows-x64.msix`.
3. **Store listings** → add every language in *Manage additional languages* **first**, then export,
   build and import as described in "Listing import via CSV". Upload screenshots.
4. **Properties** → category Entertainment; **Age ratings** → complete IARC.
5. **Pricing and availability** → Free, markets.
6. Submit for certification (a few business days). For an update, *Create new
   submission*, replace the package (same identity, higher version), refresh copy, submit.
   **What's new in this version is copied forward from the last submission, in every language, and nothing
   replaces it unless you update it.** The submission of 26.1117.1838 went out with the text of 26.1010.0106 in all
   thirteen listings. Export the listing CSV (*Store listings* → *Export listing*), run
   `pwsh -NoProfile -File tools/store/build-store-listing-csv.ps1 -Export <exported.csv> -ReleaseNotesVersion <version> -ReleaseNotesOnly`
   (or `tools/store/write-release-notes.ps1 -Export <exported.csv> -Version <version>`), and import
   `publishing/msix/dist/store-listing-import.csv` once (*Store listings* → *Import listing*) before submitting;
   `scripts/New-ReleaseDossier.ps1` reads the pending or live submission and names every language whose text does
   not start with the released version.

> The upload, the listing and the submit stay in the Partner Center web UI. The Microsoft Store
> Developer CLI (`msstore`) answers read-only calls for this account once the owner has configured it in
> their own terminal: `msstore apps list`, `msstore submission status 9NBTD5SXB8TB` and
> `msstore submission get 9NBTD5SXB8TB` show whether a submission is pending and which package is live.
> Read the `Status` and the second output line, never the mere existence of JSON (with no pending
> submission the command returns the last published one), and strip the raw line breaks of the
> 80-column wrapped JSON before parsing it. Nothing in this repository writes to the Store through the
> CLI or the API: a write needs the owner's words naming the product and the package version, and a
> submission made in Partner Center is changed in Partner Center only. The credential belongs to the
> owner and never enters a repository, a log or an agent chat.
>
> Before the tag, item 4b of the release checklist (`scripts/release.ps1`) runs
> `scripts/Invoke-StorePreflight.ps1`. It calls the shared read-only preflight of the `sza` plugin with the
> Store ID from `publishing/msix/identity.json` and the package version in its MSIX form, and holds no `msstore`
> call of its own. The release stops there (exit 1, do not tag) when a submission is pending, the version
> is not greater than every live package, the price is not `Free`, or the product has no live
> submission. When the channel is unconfigured, the credential is missing or expired, or the token is
> refused, it prints one line that the Store step is manual and exits 0: the release goes on as it does
> without the channel, and the channel never fails a release after the tag. It does not test the package
> signature (the package is built after the tag and read back by `publishing/msix/Assert-MsixPackage.ps1`),
> Store-managed consumables, a console edit of a submission, the credential's expiry unless
> `-CredentialExpiry` is passed, or that a write would succeed; it writes nothing, and the upload, the
> listing and the commit stay manual. Each run appends one line - the Store ID, the package version, the
> mode and the classifications, never an account identifier, a credential or an upload address - to
> `release-verdicts/<version>.store-preflight.jsonl`, which is committed with the verdict files.

---

## winget channel (separate from the Store)

Identifier `SerZhyAle.StreamsPlayer`. Gated on a public GitHub Release (setup EXE + SHA256),
so it can only be updated **after** an approved release. The single procedure - templates,
substitution, validation and the pull request to `microsoft/winget-pkgs` - is in
[`publishing/winget/README.md`](publishing/winget/README.md); follow it there and nowhere else.

`wingetcreate update` is not that procedure: it rebuilds the manifest from the one already
published, so a `Tags`, `Description` or address edit made in `publishing/winget/templates/` never reaches
the catalog.
