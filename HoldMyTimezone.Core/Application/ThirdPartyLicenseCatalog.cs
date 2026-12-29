// SPDX-License-Identifier: MIT
/* VBWR B
 *
 * Project: HoldMyTimezone
 * Repository: https://github.com/umbertotechnopreneur/HoldMyTimezone
 * Creator: Umberto Giacobbi | https://umbertogiacobbi.biz
 *
 * VibeWare: Human intent, AI execution, and plenty of tokens
 * Manifesto: https://umbertogiacobbi.biz/vibeware/manifesto
 *
 * Modified with AI: OpenAI Codex; added this header on 2026-10-10.
 * Human guidance: Umberto Giacobbi; requested VibeWare branding.
 *
 * Copyright (c) 2026 Umberto Giacobbi
 * License: MIT - see LICENSE
 *
 * VBWR E */

namespace HoldMyTimezone.Application;

/// <summary>Describes one runtime dependency and the license terms shown in the About window.</summary>
public sealed record ThirdPartyLicense(string PackageName, string Version, string LicenseName);

/// <summary>Provides the direct runtime dependency inventory documented in THIRD_PARTY_NOTICES.md.</summary>
public static class ThirdPartyLicenseCatalog
{
    /// <summary>Gets the direct runtime packages shipped with HoldMyTimezone.</summary>
    public static IReadOnlyList<ThirdPartyLicense> RuntimeDependencies { get; } =
    [
        new("CosineKitty.AstronomyEngine", "2.1.19", "MIT"),
        new("Microsoft.Data.Sqlite", "11.0.1", "MIT"),
        new("Microsoft.Extensions.DependencyInjection", "11.0.1", "MIT"),
        new("Microsoft.Extensions.Logging", "11.0.1", "MIT"),
        new("Microsoft.Extensions.Logging.Abstractions", "11.0.1", "MIT"),
        new("Microsoft.Graphics.Win2D", "1.4.0", "Microsoft Win2D software license terms"),
        new("Microsoft.WindowsAppSDK", "2.7.2", "Microsoft Software License Terms"),
        new("NodaTime", "3.3.7", "Apache-2.0"),
        new("Serilog", "4.4.2", "Apache-2.0"),
        new("Serilog.Extensions.Logging", "11.0.1", "Apache-2.0"),
        new("Serilog.Sinks.Console", "6.1.2", "Apache-2.0"),
        new("Serilog.Sinks.File", "8.0.0", "Apache-2.0"),
        new("SGP.NET", "1.6.2", "MIT"),
        new("SkiaSharp", "4.159.0", "MIT"),
        new("SkiaSharp.NativeAssets.Win32", "4.159.0", "MIT"),
        new("SQLitePCLRaw.lib.e_sqlite3", "3.53.3", "Apache-2.0"),
    ];
}
