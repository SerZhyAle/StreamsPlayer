# StreamsPlayer UI Profile Record

Recorded product decisions and permanent design variants for the unified UI contracts (`STRWIN-0231`, updated for the hybrid `Sza.UiKit 0.6.0` desktop and `Sza.UiKit.Web 0.1.0` adoption in `STRWIN-0340` / `STRWIN-0350` / `STRWIN-0353`..`0357`). This document describes what the working tree implements; conformance claims in the external contract registry advance only after measured release-tier and live-device verification.

## 1. Contract Baseline

| Contract | Read / target version | Role |
| --- | --- | --- |
| `WINDOWS-UI` | 0.16 | Consumer (hybrid `Sza.UiKit 0.6.0` + 5 retained native-WPF windows) |
| `WINDOWS-SCALE` | 0.4 | Consumer (`PerMonitorV2` + `UiProfileService` + `KitMetrics.ForProfile`) |
| `UI-SIZING` | 1.5 | Consumer |
| `APP-STYLE` | 0.15 (0.16 additive) | Owner and consumer (`ThemeService` + `IKitPaletteBridge`) |
| `APP-BEHAVIOUR` | 0.15 (0.16 additive) | Owner and consumer |
| `BUTTONS` | 2.4 (2.5 additive) | Consumer |
| `BOOLEAN-OPTION` | 2.3 | Consumer |
| `COLLAPSIBLE-GROUP` | 1.3 (1.4 additive) | Consumer |
| `SETTINGS-NAVIGATION` | 2.7 (2.8 additive) | Consumer (`KitSettingsShell` + `SettingsUiStateBridge`) |
| `APP-SETTINGS` | 0.9 (0.10 additive) | Consumer |
| `ABOUT-PAGE` | 1.1 | Consumer (`KitSettingsAboutPage`) |
| `ICON-SET` | 0.50 (0.51 additive) | Consumer (`Glyphs.map.json` + `IKitGlyphProvider`) |
| `ICON-RENDER` | 0.28 (0.29 additive) | Consumer |
| `CONTEXT-HELP` | 0.8 (0.9 additive) | Consumer (`help/help-map.json` + `HelpService`) |
| `PAGE-STYLE` | 3.16 | Consumer (site and offline help; `Sza.UiKit.Web` 0.1.0) |

## 2. Hybrid `Sza.UiKit 0.6.0` Desktop Architecture

- **Package feed and bootstrap (`STRWIN-0353`):** `StreamsPlayer.App` consumes pinned `Sza.UiKit 0.6.0` from the committed repo-local feed (`packages/uikit/Sza.UiKit.0.6.0.nupkg`, registered additively in `nuget.config` without `<clear/>`). `StreamsPlayer.Core` and `StreamsPlayer.Cli` carry zero `Sza.UiKit` references. `StreamsPlayerKitBootstrap.Ensure()` wires `StreamsPlayerKitHost` (`IKitHost`, `IKitPaletteBridge`, `IKitGlyphProvider`) additively in `App.xaml.cs` while preserving `Localization.*.xaml`, `Glyphs.xaml`, and `Ui*` tokens.
- **Migrated `Sza.UiKit` surfaces (`STRWIN-0354`..`0356`):**
  - 16 modal dialogs and prompts routed through `KitDialogHelper` (`KitDialogs.Show` frames, modal `KitWindow` `WindowKind.Canvas` shells, and themed non-activating `RemoteCommandPrompt`).
  - 8-page settings window (`KitSettingsShell`, `KitSettings*Page`, `KitSettingsSession`) with `WindowKind.Shell`, model-driven `SettingRow`/`SettingGroup` pages, live search, narrow drawer below `720 * scale`, and `SettingsUiStateBridge` over `settings-ui.json`.
  - 8 management, companion, diagnostic, and showcase windows (`CollectionsWindow`, `HiddenChannelsWindow`, `ListeningHistoryWindow`, `ExchangeDiagnosisWindow`, `BroadcastsWindow`, `BroadcastAudioWindow`, `ExternalControlWindow`, `UiShowcaseWindow`).
- **Retained native-WPF windows (`STRWIN-0356`):** `MainWindow`, `PlayerWindow`, `CompactPanelWindow`, `ExchangeCameraScanWindow`, and `BroadcastWindow` (+ `BroadcastSourceCard`) stay on native WPF for video airspace, custom grid virtualization, compact 600x80 geometry, or live capture controls, sharing palette and sizing metrics via `IKitPaletteBridge` and `UiProfileService`.

## 3. Permanent Product Variants (V1 - V6)

- **V1 - Input profile (`ui-profile.json`).** Stored beside `catalog-state.json` (never inside `CatalogState`, which rewrites every channel on save). Default is `Pointer`, read once at startup by `UiProfileService.Initialize`, and changed only on explicit selection in Settings, General (`KitSettingsGeneralPage`). Input events never switch the profile.
- **V2 - Size steps and declared smallest targets.** Four explicit interface sizes (`Compact` = 0.75, `Standard` = 1.0, `Large` = 1.25, `VeryLarge` = 1.5), clamped in `SizeScales` to `0.75 .. 2.0`. Declared smallest targets are **24** (pointer) and **36** (touch), proven numerically by `UiMetricsTests`. Windows `TextScaleFactor` is read once at startup and applied independently of glyph scaling and forwarded into `KitMetrics.ForProfile`.
- **V3 - Type roles.** Body and option caption baseline is 12 units (semibold for option captions, muted for explanations). Hint text uses the body role floor (12 units).
- **V4 - Group packing.** Header packing is not enabled because Settings groups start expanded rather than forming runs of collapsed headers (`ExchangeDetails` starts collapsed). Group expansion and per-page viewport anchors persist in `settings-ui.json` through `SettingsUiStateBridge`.
- **V5 - Navigation rail and narrow drawer.** Settings navigation stays a single flat list of eight destinations with no child level (About last), using identity-coloured `NavInk*` glyphs (`StreamsPlayerKitHost.IdentityInk`), a non-colour selected cue, and `Sza.UiKit`'s narrow drawer below `720 * scale`.
- **V6 - Token-driven scaling.** Native WPF windows use `Ui*` `DynamicResource` tokens and root `FontSize="{DynamicResource UiFontSize}"` rather than a window-wide `LayoutTransform`, while kit-hosted windows receive live scale and text-scale updates via `StreamsPlayerKitHost.Metrics()`, so combo drop-downs, popups, tooltips and native video airspace (`LibVLC` / `FlyleafLib`) scale without distortion or clipping.

## 4. Surface Policies and Resolved Decisions

- **Text-only command sets.** The five whole-table operations of the External control access table (Deny everything, Safe only, Ask about everything, Allow everything, Same for all devices) are text actions that name a level and draw no glyph, as one sibling set (`BUTTONS` 2.5 section 2 rule 1, `ICON-RENDER` 0.25 section 25). View tabs (External control, TV guide) are tabs, not commands, and are text only. `AnswerButtonConformanceTests` names both lists.
- **External and folder markers.** `SettingsLinkButton` exposes `LocalizedControlType="link"` and a trailing `nav.open-external` marker; `OpenFolderGlyphButton` carries the same trailing external marker; kit command/link rows set `glyph: "nav.open-external"`.
- **Player overlay.** Out-of-theme literal overlay colours over live video (`APP-STYLE` section 5) are retained and declared; `PlayerOverlayRecordGlyphButton` keeps >= 3:1 glyph contrast across normal, hover and pressed states.
- **System message boxes.** Two-answer system `MessageBox.Show` prompts retained alongside `KitDialogs.Show` (`BUTTONS` section 1) pass an explicit safe default (`MessageBoxResult.No` or `MessageBoxResult.Cancel`).
- **Main header overflow policy.** `Viewbox` shrinking on the command bar is removed. When header width narrows, `MainWindow.Header.cs` switches secondary header commands (`SettingsButton`, `OperationsButton`) to `GlyphOnlyButton` and collapses the search row into a toggleable strip while keeping primary playback controls visible.
- **Compact panel and grid-tile chips.** `CompactPanelWindow` (600 x 80 always-on-top strip) binds `UiFontSize`, keeps 8-unit gaps and carries menu markers. Grid-tile overlay chips remain under their declared compact profile and exception entry.
- **Website and offline help (`PAGE-STYLE` 3.16).** `docs/assets/sza-kit.css` and `docs/help/sza-kit.css` are byte-identical vendored copies of the kit pinned in `tools/site/kit-provenance.txt`, extended additively by vendored `Sza.UiKit.Web` 0.1.0 (`docs/assets/uikit/*` and runtime copy `docs/help/uikit/*`, `tokenSource: Sza.UiKit 0.3.0`, linked in strict order `sza-kit.css`, `uikit/tokens.css`, `uikit/glyphs.css`, `uikit/sza-uikit.css`, page layer, plus classic `uikit/sza-uikit.js`, `STRWIN-0350`). The header theme toggle (`.theme-btn`, `#themeButton`) is icon-only (`app.theme` SVG glyph, localized `aria-label` and `title`, `aria-pressed` synced in `site.js`, no visible text caption on pointer or `@media (pointer: coarse)` per `PAGE-STYLE` 3.14 item 3 / `canon:CANONR-0293`) and writes only `dark` or `light` to `sza-theme` (never `contrast`). `data-ui-profile` resolves once before first paint (`_head.html`), with no size selector on web pages. Locale query links accept `?lang=` and legacy `?l=` (mapping `ua` to `uk`). Each page keeps at most one primary button, with the header GitHub button demoted to ordinary `.btn`. Offline help pages stay in their own `PAGE-STYLE` section 2 role and work directly via `file://` with zero runtime network requests.

## 5. Verification Instruments

- **Component showcase:** launch `StreamsPlayer.exe --ui-showcase` with `STREAMSPLAYER_DATA_DIRECTORY` set to a throw-away directory (`UiShowcaseWindow`).
- **Settings page timing log:** set `STREAMSPLAYER_SETTINGS_TIMING_LOG` (`KitSettingsShell.TimingLogVariable`) to a JSONL path to capture first-visit and warm page-switch timings recorded by `StreamsPlayerKitHost.TimingComplete`.
- **UiKit consumption guard:** run `pwsh -NoProfile -File ./scripts/Test-UiKitConsumption.ps1` (`release-scripts-b` fast-tier area).
- **Site UI gate:** run `pwsh -NoProfile -File ./tools/site/Test-SiteUi.ps1` (static) or `-Rendered` (headless browser).
