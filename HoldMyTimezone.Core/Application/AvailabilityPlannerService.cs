// SPDX-License-Identifier: MIT
using CosineKitty;
using HoldMyTimezone.Services;
using NodaTime;

namespace HoldMyTimezone.Application;

/// <summary>Projects UTC slots through local working rules without presentation or network dependencies.</summary>
internal static class AvailabilityPlannerService
{
    /// <summary>Creates editable initial rules for a city.</summary>
    internal static AvailabilitySchedule DefaultSchedule(string cityId, bool isHome, string countryCode = "") => new(cityId,
        new TimeOnly(isHome ? 5 : 9, 0), new TimeOnly(isHome ? 23 : 18, 0),
        isHome ? [] : Enum.GetValues<DayOfWeek>().Where(day => RegionalWeekend.IsWeekend(countryCode, day)).ToArray());

    /// <summary>Rejects unsupported ranges before publishing or persisting a schedule.</summary>
    internal static bool IsValid(AvailabilitySchedule schedule) =>
        schedule.Start != schedule.End && schedule.Start.Ticks % TimeSpan.TicksPerMinute == 0 && schedule.End.Ticks % TimeSpan.TicksPerMinute == 0
        && schedule.RestDays is not null && schedule.RestDays.All(Enum.IsDefined)
        && schedule.ReserveBeforeMinutes is >= 0 and <= 360 && schedule.ReserveAfterMinutes is >= 0 and <= 360
        && (schedule.Exceptions?.Count ?? 0) <= 366
        && (schedule.Exceptions?.All(e => Enum.IsDefined(e.State) && e.State != AvailabilityState.Unknown) ?? true)
        && (schedule.Exceptions?.Select(e => e.Date).Distinct().Count() ?? 0) == (schedule.Exceptions?.Count ?? 0);

    /// <summary>Builds five civil days using real UTC elapsed time, including DST gaps and repetitions.</summary>
    internal static AvailabilityPlannerSnapshot Build(WorldClockSnapshot projection, WorldClockSnapshot current,
        string referenceId, int step, AppSettings settings, CancellationToken cancellationToken)
    {
        var reference = projection.Clocks.First(c => c.CityId == referenceId);
        var referenceZone = TimeZoneInfo.FindSystemTimeZoneById(reference.TimeZoneId);
        var day = DateOnly.FromDateTime(reference.LocalTime.DateTime);
        var first = StartOfDay(day.AddDays(-2), referenceZone);
        var last = StartOfDay(day.AddDays(3), referenceZone);
        // Resolve civil starts only in the selected reference zone. A skipped date may share
        // its resolved instant with a neighboring date; label the real date and draw one line.
        var dayBoundaries = Enumerable.Range(-2, 6)
            .Select(offset => StartOfDay(day.AddDays(offset), referenceZone))
            .Where(instant => instant >= first && instant < last)
            .Distinct()
            .OrderBy(instant => instant)
            .Select(instant => new AvailabilityDayBoundary(instant,
                DateOnly.FromDateTime(TimeZoneRules.ConvertTime(instant, referenceZone).DateTime)))
            .ToArray();
        var calendar = CelestialCalendarCatalog.Current;
        var holidays = calendar.Holidays.GroupBy(h => (h.Country, h.Date)).ToDictionary(g => g.Key, g => g.ToArray());
        var countries = calendar.Countries.ToDictionary(c => c.Code, StringComparer.Ordinal);
        var cities = projection.Clocks.Select(clock =>
        {
            var schedule = settings.AvailabilitySchedules?.GetValueOrDefault(clock.CityId)
                ?? DefaultSchedule(clock.CityId, clock.CityId == settings.HomeCityId, clock.CountryCode);
            return new AvailabilityPlannerCity(
                clock with { Weather = current.Clocks.FirstOrDefault(c => c.CityId == clock.CityId)?.Weather },
                schedule, IsNonWorking(clock.LocalTime, schedule, clock.CountryCode));
        }).ToArray();
        var zones = cities.Select(c => TimeZoneInfo.FindSystemTimeZoneById(c.Clock.TimeZoneId)).ToArray();
        var edges = cities.Select((city, index) => GetEvaluationEdges(city.Schedule, zones[index], first, last)).ToArray();
        var nextEdge = new int[cities.Length];
        var locations = projection.Map.Cities.ToDictionary(city => city.CityId, StringComparer.Ordinal);
        var rows = new List<AvailabilityRow>();
        for (var instant = first; instant < last; instant = instant.AddMinutes(step))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var end = instant.AddMinutes(step) < last ? instant.AddMinutes(step) : last;
            var cells = new AvailabilityCell[cities.Length];
            for (var index = 0; index < cities.Length; index++)
            {
                var city = cities[index];
                var local = TimeZoneRules.ConvertTime(instant, zones[index]);
                var result = Evaluate(local, city.Schedule, city.Clock.CountryCode);
                // Evaluate the original minute grid only when a rule may change; this preserves the first reason on ties.
                var changes = edges[index];
                while (nextEdge[index] < changes.Length && changes[nextEdge[index]] < end)
                {
                    var sample = changes[nextEdge[index]++];
                    if (sample <= instant || result.State == AvailabilityState.Unavailable) continue;
                    var candidate = Evaluate(TimeZoneRules.ConvertTime(sample, zones[index]), city.Schedule, city.Clock.CountryCode);
                    if (Rank(candidate.State) > Rank(result.State)) result = candidate;
                }
                cells[index] = new(local, TimeZoneRules.ConvertTime(end, zones[index]), result.State, result.Key, result.Detail,
                    IsNonWorking(local, city.Schedule, city.Clock.CountryCode))
                {
                    SolarPhase = locations.TryGetValue(city.Clock.CityId, out var location)
                        ? SolarPhaseAt(instant + (end - instant) / 2, zones[index], location)
                        : AvailabilitySolarPhase.Unknown
                };
            }
            // UTC slots remain equal elapsed intervals, so a civil boundary can fall inside a row.
            var boundary = dayBoundaries.FirstOrDefault(value => value.InstantUtc >= instant && value.InstantUtc < end);
            rows.Add(new(instant, end, cells, boundary));
        }
        var groups = CreateDisplayGroups(cities, rows, settings.WorldClockAutoGroupCities, settings.HomeCityId);
        var displayRows = rows.Select(row => row with
        {
            GroupedCells = groups.Select(group =>
            {
                var primary = row.Cells[group.PrimaryIndex];
                var mostRestrictive = group.CityIndices.Select(index => row.Cells[index]).MaxBy(cell => Rank(cell.State))!;
                return primary with
                {
                    State = mostRestrictive.State,
                    ReasonKey = mostRestrictive.ReasonKey,
                    Detail = mostRestrictive.Detail,
                    IsNonWorkingDay = group.CityIndices.Any(index => row.Cells[index].IsNonWorkingDay)
                };
            }).ToArray()
        }).ToArray();
        var next = Astronomy.SearchMoonQuarter(new AstroTime(projection.InstantUtc.UtcDateTime));
        return new(referenceId, reference.LocalTime, projection.InstantUtc, current.InstantUtc, step,
            cities, displayRows, current.WeatherStatus, projection.Map.MoonPhaseAngleDegrees,
            next.quarter, new DateTimeOffset(DateTime.SpecifyKind(next.time.ToUtcDateTime(), DateTimeKind.Utc)))
        { DisplayGroups = groups, HomeCityId = settings.HomeCityId };

        bool IsNonWorking(DateTimeOffset local, AvailabilitySchedule schedule, string country)
        {
            var result = Evaluate(local, schedule, country);
            return result.State == AvailabilityState.Unavailable &&
                result.Key is "Planner.PersonalException" or "Planner.Holiday" or "Planner.RestDay";
        }

        (AvailabilityState State, string Key, string? Detail) Evaluate(DateTimeOffset local, AvailabilitySchedule schedule, string country)
        {
            var date = DateOnly.FromDateTime(local.DateTime);
            var personal = schedule.Exceptions?.FirstOrDefault(e => e.Date == date);
            if (personal is not null) return (personal.State, "Planner.PersonalException", null);
            var code = country;
            holidays.TryGetValue((code, date), out var events);
            var holiday = events?.FirstOrDefault(h => h.Kind == "holiday");
            if (holiday is not null) return (AvailabilityState.Unavailable, "Planner.Holiday", holiday.Name);
            var recovery = events?.Any(h => h.Kind == "workday") == true;
            var isRestDay = !recovery && schedule.RestDays.Contains(local.DayOfWeek);
            var available = false;
            var reserve = false;
            for (var offset = -1; offset <= 1; offset++)
            {
                var workDate = date.AddDays(offset);
                holidays.TryGetValue((code, workDate), out var workEvents);
                if (workEvents?.Any(h => h.Kind == "holiday") == true) continue;
                if (schedule.RestDays.Contains(workDate.DayOfWeek) && workEvents?.Any(h => h.Kind == "workday") != true) continue;
                var start = workDate.ToDateTime(schedule.Start);
                var finish = workDate.AddDays(schedule.End < schedule.Start ? 1 : 0).ToDateTime(schedule.End);
                available |= local.DateTime >= start && local.DateTime < finish;
                reserve |= local.DateTime >= start.AddMinutes(-schedule.ReserveBeforeMinutes)
                    && local.DateTime < finish.AddMinutes(schedule.ReserveAfterMinutes);
            }
            if (!available && !reserve)
                return (AvailabilityState.Unavailable, isRestDay ? "Planner.RestDay" : "Planner.OutsideHours", null);
            if (!countries.TryGetValue(code, out var coverage) || date < coverage.CoverageStart || date > coverage.CoverageEnd)
                return (AvailabilityState.Unknown, "Planner.CalendarUnknown", null);
            return available ? (AvailabilityState.Available, "Planner.WorkingHours", null)
                : (AvailabilityState.Reserve, "Planner.Reserve", null);
        }
    }

    /// <summary>Projects every possible rule change onto the existing UTC minute grid, including both sides of DST overlaps.</summary>
    private static DateTimeOffset[] GetEvaluationEdges(AvailabilitySchedule schedule, TimeZoneInfo zone,
        DateTimeOffset first, DateTimeOffset last)
    {
        var tz = TimeZoneRules.GetZone(zone);
        var changes = new SortedSet<DateTimeOffset>();
        var startDate = DateOnly.FromDateTime(first.UtcDateTime).AddDays(-2);
        var endDate = DateOnly.FromDateTime(last.UtcDateTime).AddDays(2);
        var overnight = schedule.End < schedule.Start ? 1 : 0;
        for (var date = startDate; date <= endDate; date = date.AddDays(1))
        {
            var start = date.ToDateTime(schedule.Start);
            var end = date.AddDays(overnight).ToDateTime(schedule.End);
            AddLocal(date.ToDateTime(TimeOnly.MinValue));
            AddLocal(start.AddMinutes(-schedule.ReserveBeforeMinutes));
            AddLocal(start);
            AddLocal(end);
            AddLocal(end.AddMinutes(schedule.ReserveAfterMinutes));
        }

        foreach (var interval in tz.GetZoneIntervals(Instant.FromDateTimeOffset(first), Instant.FromDateTimeOffset(last)))
        {
            if (interval.HasStart) AddInstant(interval.Start.ToDateTimeOffset());
        }
        return changes.ToArray();

        void AddLocal(DateTime wallTime)
        {
            var mapping = tz.MapLocal(LocalDateTime.FromDateTime(wallTime));
            if (mapping.Count == 0) return; // The UTC transition accounts for rules skipped by a wall-clock gap.
            AddInstant(mapping.First().ToInstant().ToDateTimeOffset());
            if (mapping.Count == 2) AddInstant(mapping.Last().ToInstant().ToDateTimeOffset());
        }

        void AddInstant(DateTimeOffset boundary)
        {
            if (boundary <= first || boundary >= last) return;
            var minutes = (boundary - first).Ticks;
            var sample = first.AddTicks(((minutes + TimeSpan.TicksPerMinute - 1) / TimeSpan.TicksPerMinute) * TimeSpan.TicksPerMinute);
            if (sample < last) changes.Add(sample);
        }
    }

    /// <summary>Projects the actual local solar phase at a slot's midpoint.</summary>
    private static AvailabilitySolarPhase SolarPhaseAt(DateTimeOffset instant, TimeZoneInfo zone, WorldClockMapCity location)
    {
        var events = LocalAstronomy.Calculate(location.Latitude, location.Longitude, zone, instant);
        var local = TimeZoneRules.ConvertTime(instant, zone);
        var daylight = events.SunAltitudeDegrees >= -0.833;
        var phase = WorldClockAtmosphereResolver.Resolve(local, events.Sunrise, events.Sunset, daylight).Phase;
        if (phase == "sunset") return AvailabilitySolarPhase.Sunset;
        return daylight ? AvailabilitySolarPhase.Day : AvailabilitySolarPhase.Night;
    }
    /// <summary>Groups only cities whose offsets agree throughout the displayed interval.</summary>
    internal static IReadOnlyList<AvailabilityPlannerGroup> CreateDisplayGroups(
        IReadOnlyList<AvailabilityPlannerCity> cities, IReadOnlyList<AvailabilityRow> rows, bool enabled, string referenceId)
    {
        if (!enabled || rows.Count == 0)
            return Enumerable.Range(0, cities.Count).OrderBy(index => cities[index].Clock.CityId != referenceId)
                .Select(index => new AvailabilityPlannerGroup(index, [index])).ToArray();
        var boundaries = rows.SelectMany(row => new[] { row.StartUtc, row.EndUtc }).Distinct().ToArray();
        return Enumerable.Range(0, cities.Count)
            .GroupBy(index =>
            {
                var zone = TimeZoneInfo.FindSystemTimeZoneById(cities[index].Clock.TimeZoneId);
                return string.Join(",", boundaries.Select(instant => TimeZoneRules.GetUtcOffset(instant, zone).Ticks));
            })
            .Select(group =>
            {
                var indices = group.ToArray();
                var primary = indices.FirstOrDefault(index => cities[index].Clock.CityId == referenceId, indices[0]);
                return new AvailabilityPlannerGroup(primary, indices);
            })
            .OrderBy(group => !group.CityIndices.Any(index => cities[index].Clock.CityId == referenceId))
            .ThenBy(group => group.CityIndices.Count == 1)
            .ToArray();
    }

    /// <summary>Orders conservative slot outcomes without relying on enum serialization values.</summary>
    private static int Rank(AvailabilityState state) => state switch
    { AvailabilityState.Unavailable => 3, AvailabilityState.Unknown => 2, AvailabilityState.Reserve => 1, _ => 0 };

    /// <summary>Resolves a civil boundary to its first real instant, including midnight DST transitions.</summary>
    private static DateTimeOffset StartOfDay(DateOnly date, TimeZoneInfo zone) => TimeZoneRules.StartOfDay(date, zone);
}
