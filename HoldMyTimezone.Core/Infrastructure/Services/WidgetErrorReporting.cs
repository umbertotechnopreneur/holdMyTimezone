// SPDX-License-Identifier: MIT
using System;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Tools.Widgets;

internal sealed class WidgetErrorReporting : IDisposable
{
    private static readonly Regex DsnPattern = new(
        @"\Ahttps://(?<key>[a-f0-9]{32})@(?<host>o[0-9]+\.ingest(?:\.[a-z]+)?\.sentry\.io)/(?<project>[0-9]+)\z",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(3)
    };
    private readonly HttpClient client;
    private readonly Action<string> reportTransport;
    private readonly bool registered;
    private readonly string product;
    private readonly string release;
    private readonly Uri? endpoint;
    private readonly string auth;
    private readonly string configurationStatus;
    private bool disposed;
    private int reportedFatal;
    private string lastTransportResult = "not-attempted";

    /// <summary>Whether the reporter has a usable destination and has not been disposed.</summary>
    internal bool IsEnabled => endpoint is not null && !Volatile.Read(ref disposed);

    /// <summary>Distinguishes a valid destination from absent or disabled reporting.</summary>
    internal string ConfigurationStatus => Volatile.Read(ref disposed) ? "disabled" : configurationStatus;

    /// <summary>Returns the latest transport result independently of project-side ingestion.</summary>
    internal string LastTransportResult => Volatile.Read(ref lastTransportResult);

    /// <summary>Configures the product destination and registers automatic crash reporting.</summary>
    internal WidgetErrorReporting(string product)
        : this(product, SentryBuildConfiguration.DefaultDsn,
            string.Equals(Environment.GetEnvironmentVariable("VIBEWARE_ERROR_REPORTING"), "off", StringComparison.OrdinalIgnoreCase),
            Client, WriteTransportStatus, registerProcessHandler: true)
    {
    }

    /// <summary>Uses the supplied HTTP client and status sink to support transport contract tests.</summary>
    internal WidgetErrorReporting(string product, string? dsn, bool disabled, HttpClient client,
        Action<string> reportTransport, bool registerProcessHandler = false)
    {
        this.product = product;
        this.client = client;
        this.reportTransport = reportTransport;
        var version = Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "unknown";
        release = $"{product}@{version}";
        var match = DsnPattern.Match(disabled ? "" : dsn ?? "");
        configurationStatus = disabled ? "disabled"
            : match.Success ? "enabled"
            : string.IsNullOrWhiteSpace(dsn) ? "missing-destination" : "invalid-destination";
        if (match.Success)
            endpoint = new Uri($"https://{match.Groups["host"].Value}/api/{match.Groups["project"].Value}/envelope/");
        auth = "Sentry sentry_version=7, sentry_key=" + match.Groups["key"].Value;
        registered = endpoint is not null && registerProcessHandler;
        if (registered) AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
    }

    private void OnUnhandledException(object sender, UnhandledExceptionEventArgs args)
    {
        if (args.IsTerminating && args.ExceptionObject is Exception error)
            CaptureFatal("process.unhandled", error);
    }

    /// <summary>Sends one fatal report within the transport timeout before the process exits.</summary>
    internal void CaptureFatal(string operation, Exception error)
    {
        if (!IsEnabled || Interlocked.Exchange(ref reportedFatal, 1) != 0) return;
        try
        {
            SendAsync(CreateEnvelope(operation, error, synthetic: false)).GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            SetTransportStatus("report-failed");
        }
    }

    /// <summary>Sends one labeled event with a fixed synthetic payload through the fatal reporter's transport.</summary>
    internal bool SendSynthetic()
    {
        if (!IsEnabled) return false;

        SendAsync(CreateEnvelope("synthetic.transport_check", new InvalidOperationException(), synthetic: true))
            .GetAwaiter().GetResult();
        return LastTransportResult == "http-accepted";
    }

    private (string EventId, string Body) CreateEnvelope(string operation, Exception error, bool synthetic)
    {
        var type = error.GetType().Name;
        var frames = (new StackTrace(error, false).GetFrames() ?? [])
            .Take(40).Reverse()
            .Select(frame => frame.GetMethod())
            .Where(method => method is not null)
            .Select(method => new { function = method!.Name, module = method.DeclaringType?.FullName })
            .ToArray();
        var eventId = Guid.NewGuid().ToString("N");
        var payload = JsonSerializer.Serialize(new
        {
            event_id = eventId,
            timestamp = DateTimeOffset.UtcNow,
            level = synthetic ? "info" : "fatal",
            platform = "csharp",
            environment = synthetic ? "synthetic-test" : OperatingSystem.IsWindows() ? "windows" : "linux",
            release,
            fingerprint = new[] { product, operation, type },
            tags = new { operation, synthetic, architecture = RuntimeInformation.ProcessArchitecture.ToString() },
            exception = new
            {
                values = new[] { new
            {
                type, value = operation, stacktrace = new { frames },
                mechanism = new { type = "vibeware", handled = synthetic }
            } }
            }
        });
        return (eventId, JsonSerializer.Serialize(new { event_id = eventId }) + "\n{\"type\":\"event\"}\n" + payload);
    }

    /// <summary>Sends a single envelope without following redirects.</summary>
    private async Task SendAsync((string EventId, string Body) envelope)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.TryAddWithoutValidation("X-Sentry-Auth", auth);
            request.Content = new StringContent(envelope.Body, Encoding.UTF8);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-sentry-envelope");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            SetTransportStatus(response.IsSuccessStatusCode ? "http-accepted" : $"http-{(int)response.StatusCode}", envelope.EventId);
        }
        catch (OperationCanceledException)
        {
            SetTransportStatus("timeout", envelope.EventId);
        }
        catch (HttpRequestException)
        {
            SetTransportStatus("unreachable", envelope.EventId);
        }
    }

    private void SetTransportStatus(string status, string? eventId = null)
    {
        Volatile.Write(ref lastTransportResult, status);
        try
        {
            reportTransport(eventId is null ? status : $"{status} event_id={eventId}");
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Sentry status could not be recorded: {exception.GetType().Name}");
        }
    }

    private static void WriteTransportStatus(string status)
    {
        var directory = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HoldMyTimezone", "logs");
        System.IO.Directory.CreateDirectory(directory);
        System.IO.File.WriteAllText(System.IO.Path.Combine(directory, "sentry-transport-status.txt"),
            $"{DateTimeOffset.UtcNow:O} {status}");
    }

    /// <summary>Stops automatic crash reporting when the process exits.</summary>
    public void Dispose()
    {
        Volatile.Write(ref disposed, true);
        if (registered) AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;
    }
}
