// SPDX-License-Identifier: MIT

using HoldMyTimezone.Services;

namespace HoldMyTimezone.Application;

/// <summary>Owns the planner's reference input and last complete projection independently of its controls.</summary>
public sealed class AvailabilityPlannerSession
{
    private string? _cityId;
    private DateTime? _date;
    private TimeSpan _time = TimeSpan.MinValue;
    private TimeSpan? _referenceOffset;
    private bool _isLive = true;

    /// <summary>Gets the last successfully loaded timetable.</summary>
    public AvailabilityPlannerSnapshot? Snapshot { get; private set; }

    /// <summary>Gets or sets the committed time step for subsequent requests.</summary>
    public int StepMinutes { get; set; } = 30;

    /// <summary>Checks the same schedule rules used by durable saving.</summary>
    public static bool IsScheduleValid(AvailabilitySchedule schedule) => AvailabilityPlannerService.IsValid(schedule);

    /// <summary>Finds contiguous intervals using the individual city cells.</summary>
    public static IReadOnlyList<AvailabilityMeeting> FindMeetings(AvailabilityPlannerSnapshot snapshot,
        IReadOnlySet<string> cities, DateTimeOffset earliestUtc, int durationMinutes, bool allowReserve)
    {
        if (durationMinutes is < 15 or > 240 || cities.Count == 0) return [];

        var selected = snapshot.Cities.Select((city, index) => (city.Clock, Index: index))
            .Where(city => cities.Contains(city.Clock.CityId))
            .Select(city => (city.Clock.CityName, city.Index, Zone: TimeZoneInfo.FindSystemTimeZoneById(city.Clock.TimeZoneId))).ToArray();
        if (selected.Length != cities.Count) return [];

        var meetings = new List<AvailabilityMeeting>();
        for (var index = 0; index < snapshot.Rows.Count && meetings.Count < 12; index++)
        {
            var start = snapshot.Rows[index].StartUtc;
            if (start < earliestUtc) continue;
            var end = start.AddMinutes(durationMinutes);
            var cursor = start;
            var usesReserve = false;
            for (var next = index; next < snapshot.Rows.Count && cursor < end; next++)
            {
                var row = snapshot.Rows[next];
                if (row.StartUtc != cursor || selected.Any(city => row.Cells[city.Index].State is AvailabilityState.Unknown or AvailabilityState.Unavailable))
                    break;
                usesReserve |= selected.Any(city => row.Cells[city.Index].State == AvailabilityState.Reserve);
                if (usesReserve && !allowReserve) break;
                cursor = row.EndUtc;
            }
            if (cursor < end) continue;

            meetings.Add(new AvailabilityMeeting(start, end, usesReserve, selected.Select(city => new AvailabilityMeetingCity(
                city.CityName, TimeZoneRules.ConvertTime(start, city.Zone), TimeZoneRules.ConvertTime(end, city.Zone))).ToArray()));
        }
        return meetings.AsReadOnly();
    }

    /// <summary>Gets the current complete request, or null while an edit is incomplete.</summary>
    public AvailabilityPlannerRequest? Request => _isLive
        ? new(_cityId, StepMinutes: StepMinutes)
        : _cityId is not null && _date is { } date && _time >= TimeSpan.Zero
            ? new(_cityId, date.Date + _time, StepMinutes) { ReferenceOffset = _referenceOffset }
            : null;

    /// <summary>Captures the user's reference input for conversion, even while incomplete.</summary>
    public void EditReference(string? cityId, DateTime? date, TimeSpan time)
    {
        _cityId = cityId;
        _date = date;
        _time = time;
        _referenceOffset = null;
        _isLive = false;
    }

    /// <summary>Uses the current instant in the selected city.</summary>
    public void UseLive() => _isLive = true;

    /// <summary>Moves the current marker while the projected civil day and UTC offset are still valid.</summary>
    public bool TryAdvanceNow(DateTimeOffset nowUtc)
    {
        if (Snapshot is not { } snapshot)
        {
            return false;
        }

        var row = snapshot.Rows.FirstOrDefault(item => item.StartUtc <= nowUtc && nowUtc < item.EndUtc);
        if (_isLive)
        {
            var referenceIndex = Array.FindIndex(snapshot.Cities.ToArray(), city => city.Clock.CityId == snapshot.ReferenceCityId);
            if (row is null || referenceIndex < 0 ||
                row.Cells[referenceIndex].LocalStart.Date != snapshot.ReferenceLocalTime.Date ||
                row.Cells[referenceIndex].LocalStart.Offset != snapshot.ReferenceLocalTime.Offset)
            {
                return false;
            }
        }

        Snapshot = snapshot with { NowUtc = nowUtc };
        return true;
    }

    /// <summary>Reconciles a removed reference city before the next projection request.</summary>
    public void ReconcileCities(IReadOnlyList<WorldClockItem> cities)
    {
        if (_cityId is null || cities.Any(city => city.CityId == _cityId))
        {
            return;
        }

        _cityId = cities.FirstOrDefault()?.CityId;
        if (Snapshot?.Cities.FirstOrDefault(city => city.Clock.CityId == _cityId) is { } replacement)
        {
            _date = replacement.Clock.LocalTime.Date;
            _time = replacement.Clock.LocalTime.TimeOfDay;
            _referenceOffset = replacement.Clock.LocalTime.Offset;
        }
        else
        {
            UseLive();
        }
    }

    /// <summary>Commits the result and its resolved reference input.</summary>
    public void Apply(AvailabilityPlannerSnapshot snapshot)
    {
        Snapshot = snapshot;
        _cityId = snapshot.ReferenceCityId;
        _date = snapshot.ReferenceLocalTime.Date;
        _time = snapshot.ReferenceLocalTime.TimeOfDay;
        _referenceOffset = snapshot.ReferenceLocalTime.Offset;
    }
}
