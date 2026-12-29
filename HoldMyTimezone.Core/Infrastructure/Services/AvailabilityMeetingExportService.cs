// SPDX-License-Identifier: MIT
using System.Globalization;
using HoldMyTimezone.Application;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace HoldMyTimezone.Services;

/// <summary>Shares proposed intervals using the caller's Windows clipboard or save picker.</summary>
internal static class AvailabilityMeetingExportService
{
    /// <summary>Copies the local times or creates a calendar file without sending invitations.</summary>
    internal static async Task<bool> ShareAsync(long ownerWindowHandle, AvailabilityMeeting meeting, string language,
        bool saveCalendar, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (meeting.EndUtc <= meeting.StartUtc) throw new ArgumentException("A positive interval is required.", nameof(meeting));
        if (!saveCalendar)
        {
            var culture = new LocalizationService(language).Culture;
            var text = string.Join(Environment.NewLine, meeting.Cities.Select(city =>
                $"{city.Name} · {city.LocalStart.ToString("g", culture)} ({city.LocalStart:zzz}) – {city.LocalEnd.ToString("g", culture)} ({city.LocalEnd:zzz})"));
            var data = new DataPackage();
            data.SetText(text);
            Clipboard.SetContent(data);
            Clipboard.Flush();
            return true;
        }

        if (ownerWindowHandle == 0) throw new ArgumentException("An owner window is required.", nameof(ownerWindowHandle));
        var picker = new FileSavePicker
        {
            SuggestedFileName = "HoldMyTimezone",
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary
        };
        picker.FileTypeChoices.Add("iCalendar", [".ics"]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, new IntPtr(ownerWindowHandle));
        var file = await picker.PickSaveFileAsync().AsTask(cancellationToken);
        if (file is null) return false;

        // Commit the UTC event atomically after the destination has been chosen.
        using var transaction = await file.OpenTransactedWriteAsync().AsTask(cancellationToken);
        transaction.Stream.Size = 0;
        using var writer = new DataWriter(transaction.Stream);
        writer.WriteString(string.Join("\r\n", new[]
        {
            "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//HoldMyTimezone//Planner//EN",
            "BEGIN:VEVENT", $"UID:{Guid.NewGuid():N}@holdmytimezone",
            $"DTSTAMP:{Stamp(DateTimeOffset.UtcNow)}", $"DTSTART:{Stamp(meeting.StartUtc)}", $"DTEND:{Stamp(meeting.EndUtc)}",
            "SUMMARY:HoldMyTimezone", "END:VEVENT", "END:VCALENDAR", ""
        }));
        await writer.StoreAsync().AsTask(cancellationToken);
        await writer.FlushAsync().AsTask(cancellationToken);
        writer.DetachStream();
        cancellationToken.ThrowIfCancellationRequested();
        await transaction.CommitAsync();
        return true;
    }

    private static string Stamp(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
}
