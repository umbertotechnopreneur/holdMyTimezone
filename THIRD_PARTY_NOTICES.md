# Third-Party Notices

HoldMyTimezone's project-authored software and documentation are governed by the
[MIT License](LICENSE), unless a file states otherwise. The HoldMyTimezone name and
brand assets are governed separately by [the trademark and brand policy](TRADEMARKS.md).
Each third-party component, data set, or asset retains its own license terms;
this inventory does not relicense third-party material as MIT.

This file inventories the direct `PackageReference` dependencies declared in
tracked `.csproj` files and distributed world-clock data/media assets.

- NuGet scope covers direct dependencies declared in the tracked project files. Transitive packages are outside this source inventory.
- Source of truth: repository `*.csproj` files, official NuGet package metadata, and installed package license/notice files.
- Special cases: packages that publish a bundled license file instead of a NuGet SPDX expression are called out explicitly below.
- When distributing binaries, include notices for the published runtime closure, including redistributed transitive and native components.

## Summary

- Runtime dependencies: 20 unique packages.
- Test-only dependencies: 4 unique packages.
- Open-source licenses observed: `MIT` and `Apache-2.0`, plus the separately recorded Creative Commons/public-domain asset terms.
- Additional Microsoft package terms observed: `Microsoft.WindowsAppSDK`, `Microsoft.Windows.SDK.BuildTools`.

## Runtime Dependencies

[Noda Time 3.3.7](https://www.nuget.org/packages/NodaTime/3.3.7) provides
time-zone calculations using TZDB 2026f and CLDR 49 Windows mappings. It is
distributed under [Apache-2.0](https://licenses.nuget.org/Apache-2.0).
Time-zone updates require updating this package; they do not arrive through
Windows time-zone updates. The original package archive had SHA-256
`19A0721939061E86911C01EFB044A148D5AD40558FE46FE5FD02BF5BAF81D243`.
On 2026-12-04 Microsoft Defender scanned that archive and its extracted contents;
both scans completed without detected threats.

Added on 2026-10-22: [Microsoft.Graphics.Win2D 1.4.0](https://www.nuget.org/packages/Microsoft.Graphics.Win2D/1.4.0)
provides the launcher's animated watercolor saturation. The NuGet binary is covered by
the [Microsoft Win2D software license terms](https://www.microsoft.com/web/webpi/eula/eula_win2d_10012014.htm)
declared in its package metadata, rather than this project's MIT license.

First-import evidence for this unchanged package: downloaded from
`https://api.nuget.org/v3-flatcontainer/microsoft.graphics.win2d/1.4.0/microsoft.graphics.win2d.1.4.0.nupkg`,
SHA-256 `E13866088B3C50205AAE36E9E4CB3C23B21D11C4B4590DDCBEAAFA9EA2C79F48`.
Microsoft Defender scanned the staged archive and extracted files with
`MpCmdRun.exe -Scan -ScanType 3 -File <staged-import-directory>` on 2026-10-22;
the command completed with exit code 0 and reported no threats.

The following direct runtime package references apply to the Windows x64 and ARM64 targets. The framework-dependent distribution also requires the shared .NET and Windows App Runtime.

| Package | License or terms | Project |
| --- | --- | --- |
| [CosineKitty.AstronomyEngine 2.1.19](https://www.nuget.org/packages/CosineKitty.AstronomyEngine/2.1.19) | [MIT](https://github.com/cosinekitty/astronomy/blob/v2.1.19/LICENSE) | HoldMyTimezone.Core |
| [Microsoft.Data.Sqlite 11.0.1](https://www.nuget.org/packages/Microsoft.Data.Sqlite/11.0.1) | [MIT](https://licenses.nuget.org/MIT) | HoldMyTimezone.Core |
| [Microsoft.Extensions.DependencyInjection 11.0.1](https://www.nuget.org/packages/Microsoft.Extensions.DependencyInjection/11.0.1) | [MIT](https://licenses.nuget.org/MIT) | HoldMyTimezone |
| [Microsoft.Extensions.Logging 11.0.1](https://www.nuget.org/packages/Microsoft.Extensions.Logging/11.0.1) | [MIT](https://licenses.nuget.org/MIT) | HoldMyTimezone |
| [Microsoft.Extensions.Logging.Abstractions 11.0.1](https://www.nuget.org/packages/Microsoft.Extensions.Logging.Abstractions/11.0.1) | [MIT](https://licenses.nuget.org/MIT) | HoldMyTimezone.Core |
| [Microsoft.Graphics.Win2D 1.4.0](https://www.nuget.org/packages/Microsoft.Graphics.Win2D/1.4.0) | [Microsoft Win2D software license terms](https://www.microsoft.com/web/webpi/eula/eula_win2d_10012014.htm) | HoldMyTimezone |
| [Microsoft.WindowsAppSDK 2.7.2](https://www.nuget.org/packages/Microsoft.WindowsAppSDK/2.7.2) | [Microsoft Software License Terms](https://www.nuget.org/packages/Microsoft.WindowsAppSDK/2.7.2) | HoldMyTimezone |
| [NodaTime 3.3.7](https://www.nuget.org/packages/NodaTime/3.3.7) | [Apache-2.0](https://nodatime.org/) | HoldMyTimezone.Core |
| [Serilog 4.4.2](https://www.nuget.org/packages/Serilog/4.4.2) | [Apache-2.0](https://licenses.nuget.org/Apache-2.0) | HoldMyTimezone |
| [Serilog.Extensions.Logging 11.0.1](https://www.nuget.org/packages/Serilog.Extensions.Logging/11.0.1) | [Apache-2.0](https://licenses.nuget.org/Apache-2.0) | HoldMyTimezone |
| [Serilog.Sinks.Console 6.1.2](https://www.nuget.org/packages/Serilog.Sinks.Console/6.1.2) | [Apache-2.0](https://licenses.nuget.org/Apache-2.0) | HoldMyTimezone |
| [Serilog.Sinks.File 8.0.0](https://www.nuget.org/packages/Serilog.Sinks.File/8.0.0) | [Apache-2.0](https://licenses.nuget.org/Apache-2.0) | HoldMyTimezone |
| [SGP.NET 1.6.2](https://www.nuget.org/packages/SGP.NET/1.6.2) | [MIT](https://licenses.nuget.org/MIT) | HoldMyTimezone.Core |
| [SkiaSharp 4.159.0](https://www.nuget.org/packages/SkiaSharp/4.159.0) | [MIT](https://licenses.nuget.org/MIT) | HoldMyTimezone.Core |
| [SkiaSharp.NativeAssets.Win32 4.159.0](https://www.nuget.org/packages/SkiaSharp.NativeAssets.Win32/4.159.0) | [MIT](https://licenses.nuget.org/MIT) | HoldMyTimezone.Core |
| [SQLitePCLRaw.lib.e_sqlite3 3.53.3](https://www.nuget.org/packages/SQLitePCLRaw.lib.e_sqlite3/3.53.3) | [Apache-2.0](https://licenses.nuget.org/Apache-2.0) | HoldMyTimezone.Core |

Noda Time includes [upstream notices and acknowledgements](https://github.com/nodatime/nodatime/blob/main/NOTICE.txt).

### Build-only dependency

The Windows SDK build tools provide build-time tooling and are excluded from the in-app runtime inventory.

| Package | License or terms | Project |
| --- | --- | --- |
| [Microsoft.Windows.SDK.BuildTools 10.0.28000.3231](https://www.nuget.org/packages/Microsoft.Windows.SDK.BuildTools/10.0.28000.3231) | [Microsoft Windows SDK license terms](https://aka.ms/WinSDKLicenseURL) | HoldMyTimezone |

## Offline national holidays and Latin sanctoral selection

`HoldMyTimezone.Core/Data/celestial-calendar.json` bundles 49 national calendars.
Most cover 2026-01-01 through 2028-03-31; each country records its actual period.
The rule-based records were generated with
[holidays 0.107](https://github.com/vacanza/holidays/tree/v0.107) (MIT license),
using national or federal baselines rather than subdivision calendars. They are
rule-based data; future lunar and bridge dates
may change. The asset marks estimated and provisional entries, and the agenda
does not present make-up workdays as holidays.

Hong Kong and Indonesia use the official 2026 and 2027 dates recorded in
`scripts/official-holidays.json`, with government source links on each event.
Optional collective leave is excluded. The holidays library's MIT copyright and
permission notice is included in `HoldMyTimezone/Assets/Celestial/ThirdParty/holidays-license.txt`.

The same JSON contains 211 Latin fixed-date sanctoral entries covering 191
distinct recurring dates. Their calendar keys and Latin labels come from the
[Liturgical Calendar API](https://github.com/Liturgical-Calendar/LiturgicalCalendarAPI)
at revision `1bb2b7c503a701a9713b2f881795afe46044af3b` (Apache-2.0),
except for the owner-supplied Our Lady of Mercy example, whose Latin title is
supported by the [Vatican text](https://www.vatican.va/content/john-paul-ii/la/apost_letters/1982/documents/hf_jp-ii_apl_19820203_cultum-sanctorum.html).
This is a selected General Roman Calendar subset, not a complete martyrology
or a computed movable liturgical calendar. `scripts/Generate-CelestialCalendarData.py`
records the pinned source and quality rules used to build the JSON.

## Celestial star catalog subset

`HoldMyTimezone.Core/Data/sky-catalog.json` includes 83 J2000 ICRS stellar coordinates and available V-band
magnitudes retrieved from the [SIMBAD astronomical database, CDS, Strasbourg](https://simbad.cds.unistra.fr/)
on 2026-09-19 through its [TAP service](https://simbad.cds.unistra.fr/simbad/sim-tap).
This small selection of scientific facts is attributed to SIMBAD and its original
catalog references; it does not relicense the SIMBAD database. SIMBAD reference:
Wenger et al. (2000), Astronomy & Astrophysics Supplement 143, 9,
[2000A&AS..143....9W](https://simbad.cds.unistra.fr/simbad/sim-ref?bibcode=2000A%26AS..143....9W).

The selection covers Orion, Cassiopeia, the Big Dipper in Ursa Major, the Little
Dipper in Ursa Minor, Crux and twelve zodiac constellation figures. The seven
Little Dipper stars use the SIMBAD identifiers `* alf UMi`, `* bet UMi`, `* gam UMi`,
`* del UMi`, `* eps UMi`, `* zet UMi` and `* eta UMi`; their coordinates and available
V magnitudes were queried from the TAP `basic` and `allfluxes` tables on the same date.
Missing system-level V magnitudes, including Mizar, Acrux and Eta Ursae Minoris,
remain absent. Coordinates are rounded to six decimal degrees. Proper
motion and stellar aberration are omitted in this schematic bright-star view;
precession, nutation and standard atmospheric refraction are applied. The
17 connecting figures are project-authored schematic line segments, not IAU
constellation boundaries. Astronomy Engine's MIT-licensed algorithms calculate
the dynamic solar-system and event data; no event is inferred from a decorative image.

The sky catalog records ISS (NORAD 25544) and the Chinese Tiangong/CSS Tianhe
(NORAD 48274) identities. Current orbital elements are requested from
[CelesTrak's public GP STATIONS group](https://celestrak.org/NORAD/documentation/gp-data-formats.php)
subject to its [usage policy](https://celestrak.org/usage-policy.php). They are
not bundled, redistributed or a source of historical orbital positions. SGP.NET
propagates recent elements for an approximate local-sky marker; this does not
establish optical visibility or a predicted pass. The 24 project-authored
decorative sky keyframes and glow colors are stored separately in
`HoldMyTimezone.Core/Data/sky-palette.json`.

## Curated annual meteor shower data and celestial event definitions

`HoldMyTimezone.Core/Data/meteor-showers.json` contains eight selected activity periods
and peak solar longitudes from the International Meteor Organization's
[2026 Meteor Shower Calendar, Table 5](https://www.imo.net/files/meteor-shower/cal2026.pdf):
Quadrantids, April Lyrids, eta-Aquariids, Perseids, Orionids, Leonids, Geminids and
Ursids. This small selection of factual catalog parameters is attributed to IMO
and the calendar's contributing observers; the calendar itself is not
redistributed or relicensed. The upstream site's maintenance state can affect
availability of the source link.

Solar longitudes are evaluated in the catalog's J2000 ecliptic frame. Each entry
is an approximate recurring annual peak, not a year-specific forecast,
outburst prediction or promise of visibility. Fixed activity month/day ranges
are approximate and may change as meteor streams evolve. Runtime presentation
must preserve the expected/approximate distinction. The application uses this
catalog parametrically across its supported 1900–2100 request range; historical
or future activity is not asserted to have been observed or predicted by IMO.

Moon/planet conjunctions are computed by Astronomy Engine as equality of
geocentric ecliptic longitude, with geocentric angular separation reported at
that instant. They are not necessarily the instant of minimum separation and
do not establish local observability. Tropical zodiac signs are twelve equal
30-degree sectors measured from the March equinox, distinct from the
[IAU's astronomical constellation boundaries](https://iauarchive.eso.org/public/themes/constellations/).
They are informational coordinate labels, not astrological predictions.

## Test-Only Dependencies

| Package | License or terms | Project |
| --- | --- | --- |
| [Microsoft.NET.Test.Sdk 18.13.0](https://www.nuget.org/packages/Microsoft.NET.Test.Sdk/18.13.0) | [MIT](https://licenses.nuget.org/MIT) | Both test projects |
| [System.Drawing.Common 11.0.1](https://www.nuget.org/packages/System.Drawing.Common/11.0.1) | [MIT](https://licenses.nuget.org/MIT) | HoldMyTimezone.Core.Tests |
| [xunit 2.9.3](https://www.nuget.org/packages/xunit/2.9.3) | [Apache-2.0](https://licenses.nuget.org/Apache-2.0) | Both test projects |
| [xunit.runner.visualstudio 4.0.2](https://www.nuget.org/packages/xunit.runner.visualstudio/4.0.2) | [Apache-2.0](https://licenses.nuget.org/Apache-2.0) | Both test projects |

## Distributed world-clock data, weather, and media

- Territory weekend conventions in `HoldMyTimezone.Core/Application/RegionalWeekend.cs` reference [Unicode CLDR 48 week data](https://github.com/unicode-org/cldr-json/blob/48.0.0/cldr-json/cldr-core/supplemental/weekData.json). Unicode publishes its data under the [Unicode License v3](https://www.unicode.org/license.txt).

- The Sun and Moon reference photographs in `HoldMyTimezone/Assets/Celestial/` are NASA public-domain U.S. government imagery. Sun credit: NASA/SDO; courtesy of NASA/SDO and the AIA, EVE, and HMI science teams. Moon credit: NASA, Apollo 11. The source pages, exact download URLs, SHA-256 values, framing, and NASA/SDO usage guidance are recorded in [`Celestial/PROVENANCE.md`](HoldMyTimezone/Assets/Celestial/PROVENANCE.md). Preserve the credits; NASA does not endorse HoldMyTimezone. These third-party photographs are outside the repository MIT grant and outside HoldMyTimezone Brand Assets.
- World-clock city coordinates, population, and IANA time zones are derived from [GeoNames cities500](https://download.geonames.org/export/dump/), licensed under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
- Optional current observations are supplied directly by OpenWeather under the API key and plan selected by the person running HoldMyTimezone. OpenWeather data is provider material, is not covered by the repository MIT License, and remains subject to the provider's applicable service, data, attribution, redistribution, and plan terms. The application preserves visible linked provider attribution whenever that weather is shown.
- `HoldMyTimezone/Assets/WorldClocks/ThirdParty/OpenWeather/ow_logo.svg` is the official OpenWeather attribution mark downloaded from [OpenWeather's published SVG](https://openweathermap.org/payload/api/media/file/ow_logo.svg). Its SHA-256 is `fd0ad613ebcdb5f013df98bf75603c83fe1f3f0a5f677118b99557da8ac9281c`. The mark is third-party provider artwork, not HoldMyTimezone-authored material, HoldMyTimezone Brand Assets, or MIT-licensed repository artwork; preserve it unchanged with its attribution when redistributing weather-enabled binaries.
- The bundled seasonal Urban Wash skyline files and composable atmosphere overlays are HoldMyTimezone-directed project artwork, not third-party Wikimedia derivatives. They are outside the repository MIT grant and were explicitly authorized by the project owner for public publication on 2026-08-30, as recorded in `HoldMyTimezone/Assets/WorldClocks/PROVENANCE.md`, `HoldMyTimezone/Assets/WorldClocks/Overlays/PROVENANCE.md`, and `ASSET_LICENSING.md`. Exact skyline SHA-256 values are distributed in `ATTRIBUTION.md`, `ATTRIBUTION.json`, and the SQLite catalog.

Other repository artwork is mapped in [`ASSET_LICENSING.md`](ASSET_LICENSING.md).
That record distinguishes owner-attested first-party assets from third-party
media while preserving the separate license scope of each category.

## Notes

- `Microsoft.WindowsAppSDK` publishes a bundled `license.txt` with Microsoft software license terms, not an OSS SPDX expression.
- `Microsoft.Windows.SDK.BuildTools` does not publish an SPDX license expression in NuGet metadata; this inventory links the package's official Windows SDK license URL.
