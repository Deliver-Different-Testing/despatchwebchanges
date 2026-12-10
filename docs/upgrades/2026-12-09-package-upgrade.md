# Package upgrade plan — 2026-12-09

Baseline (origin/develop 1f822387e): 11,111 tests (unit + integration vitest, xUnit), 0 failed, 12 skipped; .NET build 371 warnings; tsc and oxlint clean.

## Plan

| Group | From → To | Bump | Decision | Notes |
|---|---|---|---|---|
| npm minors/patches (mantine, tanstack, assistant-ui, vite, vitest, oxlint, msw, lucide-react, react-resizable-panels, etc.) | see package.json | minor/patch | upgrade | one commit |
| NuGet minors/patches (AWSSDK.*, Anthropic, AgentAlerts.Rendering, Test.Sdk, Linq.Dynamic.Core, DeliverDifferentReporting, Serilog.Sinks.Console, coverlet, xunit.v3, ASP.NET/EF/Extensions 10.0.14→10.0.16) | see Directory.Packages.props | minor/patch | upgrade | one commit |
| Serilog.AspNetCore | 10.0.0 → 11.0.1 | major | upgrade | net10.0 asset ships; only core API used; research found no impact (no developer-report search was done) |
| Magick.NET-Q8-AnyCPU | 14.17.2 → 15.1.2 | major | upgrade | Apache-2.0 both; only ImageConversionHelper uses it, none of the removed/renamed APIs; covered by ImageConversionHelperTests / PodReport tests |
| @testing-library/jest-dom | 7.0.1 → 8.0.0 | major | upgrade | only adds vitest 5 support; `toHaveTextContent` strictness claim unconfirmed, tests will show |
| jsdom | 30.1.3 → 31.0.1 | major | upgrade, own commit | new CSS engine; expect computed-style / media-query assertion drift; defer if not recoverable |
| Microsoft.AspNetCore.*, EntityFrameworkCore.*, Extensions.Caching.StackExchangeRedis, System.Security.Cryptography.* | 10.0.x → 11.0.1 | major | **held** | needs net11.0; repo is net10.0 |
| PdfSharp | [6.2.4] → 6.5.0 | minor | **held** | licence: 6.2.4 is last MIT; 6.5+ AGPL/commercial (existing comment in Directory.Packages.props) |
| @types/node, @types/react etc. | in minor commit | | | |

## Findings / expected code changes
- Serilog.AspNetCore 11: none. Check restore for NU1605 against Microsoft.Extensions.* 10.x pins.
- Magick.NET 15: none. Native ImageMagick 7.1.2-33→37 security fixes could reject malformed images; worth a staging spot-check of HEIC/iPhone JPEG POD photos.
- jest-dom 8: none expected.
- jsdom 31: fix assertions case by case; never weaken tests to pass.

## Outcome

| Package(s) | Result | Reason |
|---|---|---|
| npm minors/patches (Mantine 9.8.3, TanStack Query 5.108, Vite 8.4.0, Vitest 5.1.2, oxlint 1.96, msw 3.0.8, lucide-react 1.85, react-router 8.5.3, …) | upgraded | tests identical to baseline. Versions published <7 days ago left alone (repo `min-release-age=7`) |
| NuGet minors/patches (AWSSDK.*, Anthropic 13.18.0, AgentAlerts.Rendering 1.1.0, ASP.NET/EF Core/Extensions 10.0.16, xunit.v3 4.0.4, …) | upgraded | one test fixed, see below |
| Serilog.AspNetCore 10.0.0 → 11.0.1 | upgraded | no code change |
| @testing-library/jest-dom 7.0.1 → 8.0.0 | upgraded | no code change |
| Magick.NET-Q8-AnyCPU 14.17.2 → 15.1.2 | **deferred** | `DeliverDifferentReporting` (private package, built against 14.x) calls `IMagickImage.Alpha(AlphaOption)` in `SignatureBackgroundRemover.RemoveFlatBackground`; 15.0 renamed `AlphaOption`→`AlphaAction`, so it throws `MissingMethodException`. 5 `PodReportServiceIntegrationTests` fail, plus `AlertLabelRenderingTests.LabelWithBarcodes_RendersToPdf` ("Cannot decode the provided image"). Needs DeliverDifferentReporting (and check AlertLabel.Data) rebuilt against Magick.NET 15 first. Research missed this because it only inspected this repo's call sites. |
| jsdom 30.1.3 → 31.0.1 | upgraded | jsdom 31 resolves/drops `var()` in computed styles, so 13 `toHaveStyle` assertions on authored `var(--x)` values failed. Rewritten to assert the inline declaration via `test/utils/inlineStyle.ts` (same values asserted, no coverage dropped); SideNav's box-shadow regex now accepts jsdom 31's reordered serialisation (`rgb(...) 3px 0px inset`). Production code unchanged. |
| Microsoft.AspNetCore.*, EntityFrameworkCore.*, Extensions.Caching.StackExchangeRedis, System.Security.Cryptography.* 11.0.1 | **held** | require net11.0 |
| PdfSharp 6.5.0 | **held** | licence: 6.2.4 is last MIT |

## Behaviour notes
- Anthropic 13.18 no longer escapes `<` in serialised request JSON. `AutoMateChatServiceTests.GroundingBlock_IsInTheLastUserMessage_NeverTheSystemPrompt` had a vacuous `DoesNotContain("<knowledge-base>")` against the raw JSON (the system prompt legitimately names the tag); it now asserts on the grounding block's own text. Test-code fix only.

## Results
Final vs baseline: build warnings 371 → 371, tsc and oxlint clean, 0 failures (xUnit 5232 run, 0 failed; vitest unit + integration 0 failed).
