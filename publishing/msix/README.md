# Microsoft Store package

`build-msix.ps1` publishes the WPF app self-contained for x64, copies the
required StreamsPlayer tile logos from `assets/msix/` and packs a full-trust MSIX. Generated `stage/`
and `dist/` folders are intentionally ignored by Git.

The generated manifest declares every shipped interface language, read from
`InterfaceLanguages.All` through `tools/InterfaceLanguages.ps1`.

It requires the Windows SDK tools `makeappx.exe` and (for `-SelfSign`)
`signtool.exe`. Install them with `winget install Microsoft.WindowsSDK`.

## Reserved Partner Center identity (permanent)

The product is reserved in Partner Center. These values are permanent for this
product and must be supplied on every update. They are pinned in one machine-readable
file, `publishing/msix/identity.json` (`IdentityName`, `Publisher`, `PublisherDisplayName`, `StoreId`,
`PackageFamilyName`, `IarcRatingId`), which `build-msix.ps1` reads through `MsixIdentity.ps1`, so a
plain `./publishing/msix/build-msix.ps1` produces a correctly-identified Store package. A run that finds no
`identity.json` stops before it builds. The file holds no account identifier and no credential.
`publishing/msix/Test-MsixIdentity.ps1` (fast, in `scripts/check-fast.ps1`) proves the file agrees with the table below and
with the read-back's own constants. The release flow's read-only Store preflight
(`scripts/Invoke-StorePreflight.ps1`, release checklist item 4b) reads the Store ID from the same file and stops
before it talks to the Store when the file or its `StoreId` is missing.

| Field | Value |
| --- | --- |
| `Package/Identity/Name` | `SZA.StreamsPlayer` |
| `Package/Identity/Publisher` | `CN=F98ACEDB-1E22-4C39-AF63-F9FCFE807DCD` |
| `Package/Properties/PublisherDisplayName` | `SZA` |
| Package Family Name (PFN) | `SZA.StreamsPlayer_fdk7e19xt9z9j` |
| Package SID | `S-1-15-2-4100386097-3268198982-3756533809-2958099874-1231345077-408212136-1048749765` |
| Store ID | `9NBTD5SXB8TB` |
| Store deep link | `ms-windows-store://pdp/?ProductId=9NBTD5SXB8TB` |
| Web Store URL (after live) | `https://apps.microsoft.com/detail/9NBTD5SXB8TB` |

A one-off package under another identity needs `-TestIdentity` together with the three values (they override the file's values for that run); the read-back then judges against them, and the package is reported as not Store-valid:

```powershell
.\publishing\msix\build-msix.ps1 -TestIdentity `
  -IdentityName 'Test.StreamsPlayer' `
  -Publisher 'CN=Test' `
  -PublisherDisplayName 'Test'
```

The version always comes from the `vYY.MMDD.HHmm` tag at HEAD: the script
refuses a dirty working tree (it would pack edits no commit carries) and
refuses a HEAD that is not exactly at the version tag, so a Store package
always carries a version a tag publishes. It also runs scripts/Assert-AuditVerdict.ps1 for that version, so a
package is never packed from a tag whose code-audit verdict is missing or not PASS. Build it from a clean checkout at
the tag - `git worktree add <dir> v<version>` when the main tree is busy - or
follow scripts/release.ps1, which tags before the package is built. MSIX
requires a fourth numeric component and **forbids leading zeros** in any part,
so the script maps the tag's version by dropping the zero-padding:
`26.0723.0959` becomes package identity `26.723.959.0`. This stays monotonic
and unique per minute. The three-part `YY.MMDD.HHmm` value is embedded in the
application and shown in Settings.

The Store package must remain unsigned because Microsoft signs it during
certification. For local sideload testing only, use
`./publishing/msix/build-msix.ps1 -SelfSign`, trust the generated certificate, then install
the generated package. Never upload a self-signed test package to Partner Center.

## The package is checked, not trusted

Every build ends in `publishing/msix/Assert-MsixPackage.ps1` (SP-0190, `WINDOWS-STORE` rules 1-4), which reads the *packed*
archive - not the values that were substituted into the manifest - and prints one `msix-package: PASS|FAIL <assertion>`
line each for: the output name, the archive, `AppxManifest.xml`, Identity `Name` and `Publisher`,
`PublisherDisplayName`, the version (equal to the tag's remap, four parts, revision 0, no leading zeros, parts at
most 65535), the signature (none in the upload candidate, present in the self-signed test package) and
`THIRD-PARTY-NOTICES.txt`. The reserved identity is held in that script as constants of its own, so a wrong default in
`build-msix.ps1` cannot agree with itself. A missing archive, an unreadable manifest or an absent value is a failure.
A package that fails is deleted and the build exits non-zero.

The two builds write different files, so neither can overwrite or pass for the other:

| Build | Output | Signature |
| --- | --- | --- |
| `./publishing/msix/build-msix.ps1` | `dist/StreamsPlayer-<version>-windows-x64.msix` | none - this is the upload |
| `./publishing/msix/build-msix.ps1 -SelfSign` | `dist/StreamsPlayer-<version>-windows-x64-selfsigned.msix` | self-signed - local test only |

To run the read-back alone on a package already built:

```powershell
pwsh -NoProfile -File ./publishing/msix/Assert-MsixPackage.ps1 -PackagePath <file.msix> -ExpectedVersion 26.1003.30.0
```

`publishing/msix/Test-AssertMsixPackage.ps1` pins every refusal on throwaway archives (no Windows SDK needed) and runs inside
`scripts/check.ps1` as `msix-gate`.

The build script refuses a dirty tree and a HEAD off a tag, so it is the last place a manifest schema error could be
found, not the first. `publishing/msix/Test-AppxManifest.ps1` (SP-0238) closes that gap from any tree state: it fills the template,
stages it with a placeholder executable and the product logos, and runs the Windows SDK's own `makeappx pack` over it,
then repeats the pack with an attribute no schema defines to prove the gate refuses one. It runs inside
`scripts/check.ps1` as `msix-manifest` and answers `COULD NOT VERIFY` (exit 2) when the SDK is not installed.

## The console companion (SP-0275)

The package carries a second executable, `StreamsPlayerCli.exe`, the console companion of the command line
(`APP-COMMANDS` rule 9): a caller that pipes reads its standard output and its exit code. The file reaches the package
with no edit to the stage copy: the application project publishes it into its own publish folder, which `build-msix.ps1`
copies whole, and `scripts/Assert-ConsoleCompanion.ps1` judges that folder before it is packed.

**The Store package does not declare it.** The template holds the companion's `Application` (`StreamsPlayerCli`, hidden
from the Start list with `AppListEntry="none"`) and its execution alias between the lines `<!-- companion:begin -->` and
`<!-- companion:end -->`, and `build-msix.ps1` leaves that block out unless it runs with `-Companion`
(`publishing/msix/MsixManifest.ps1` does the fill for the build and for the gate alike). Partner Center treats a hidden second
`Application` as a headless app and refuses the package from an account without the `HeadlessAppBypass` waiver: it
rejected the package of 26.1117.1838 with "specifies a headless app. You don't have permission to create a headless
app", and the 26.1117.1838 Store submission went out without the block. The waiver was requested on 2026-11-17 (support
request 2611170050005443). So a Store install puts only `StreamsPlayer.exe` on the PATH, and its first `Application`,
alias, tile, `.spres` association and `Identity` are as they shipped. Pass `-Companion` only once the waiver is on the
account; it adds the second `Application` and the alias `StreamsPlayerCli.exe`, with the first one untouched. One
`Application` cannot carry the companion's alias instead: the schema allows one `windows.appExecutionAlias` extension per
`Application`, and `makeappx` refuses a second one ("must only be declared once").

`publishing/msix/Test-AppxManifest.ps1` packs both manifests: the default one must declare one `Application`, none hidden from the
Start list, and no alias `StreamsPlayerCli.exe`; the `-Companion` one must declare two, each alias once, for the
executable of the same name.

## Google sign-in in the package

The package must carry the Google Desktop client, or Google sign-in is unavailable in the Store build. `build-msix.ps1` loads it the way `build.ps1` does: the process values `SP_DRIVE_CLIENT_ID` and `SP_DRIVE_CLIENT_SECRET` first, then the JSON named by `-DriveClientFile` or `SP_DRIVE_CLIENT_JSON`, then `~/.fms-secrets/google-oauth/streamsplayer-desktop.json`. The values live in the environment of the build only and are restored afterwards. After the publish the script reads the client id key back out of `StreamsPlayer.dll` and fails the build when it is missing; `-AllowNoDriveClient` accepts a package without it and is for local sideload tests only, never for a package that is uploaded.
