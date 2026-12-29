// SPDX-License-Identifier: MIT
namespace HoldMyTimezone.Application;

/// <summary>Describes a desktop view independently of its native or WinUI menu renderer.</summary>
public sealed record WindowViewDefinition(string WindowKey, string LabelKey, string Glyph);

/// <summary>Provides the canonical navigation order, labels and glyphs for HoldMyTimezone views.</summary>
public static class WindowViewCatalog
{
    /// <summary>Gets the destinations in launcher, notification-area and widget-menu order.</summary>
    public static IReadOnlyList<WindowViewDefinition> All { get; } = Array.AsReadOnly<WindowViewDefinition>(
    [
        new(WindowStateKeys.WorldClocks, "Launcher.Clocks", "\uE823"),
        new(WindowStateKeys.AvailabilityPlanner, "Planner.Title", "\uE8A5"),
        new(WindowStateKeys.WorldMap, "Launcher.Map", "\uE707"),
        new(WindowStateKeys.CelestialMap, "Launcher.Globe", "\uE774"),
        new(WindowStateKeys.AstronomyAgenda, "Launcher.Calendar", "\uE787"),
        new(WindowStateKeys.LocalSky, "Launcher.Sky", "\uE9CE"),
        new(WindowStateKeys.LunarPhase, "Launcher.Moon", "\uE708")
    ]);

    /// <summary>Resolves a window key to its navigation destination.</summary>
    public static WindowViewDefinition Get(string windowKey) => All.First(view => view.WindowKey == windowKey);
}
