// SPDX-License-Identifier: MIT
using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Tools.Widgets;
using Xunit;

namespace HoldMyTimezone.Core.Tests;

/// <summary>Checks the actual Sentry envelope and failure policy using an in-memory HTTP handler.</summary>
public sealed class WidgetErrorReportingTests
{
    /// <summary>Checks bounded outcomes and excludes exception data from the outgoing envelope.</summary>
    [Theory]
    [InlineData(200, "http-accepted")]
    [InlineData(429, "http-429")]
    [InlineData(503, "http-503")]
    [InlineData(-1, "unreachable")]
    [InlineData(-2, "timeout")]
    public void FatalReportsAreSanitizedAndDeduplicated(int statusCode, string expectedStatus)
    {
        using var handler = new RecordingHandler(statusCode);
        using var client = new HttpClient(handler);
        using var reporter = new WidgetErrorReporting("test", SyntheticDsn(), false, client, _ => { });
        var error = new InvalidOperationException("synthetic private data");
        reporter.CaptureFatal("test.operation", error);
        reporter.CaptureFatal("test.operation", error);

        Assert.Equal(1, handler.Count);
        Assert.Equal(expectedStatus, reporter.LastTransportResult);
        Assert.Contains("test.operation", handler.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(error.Message, handler.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('a', 32), handler.Body, StringComparison.Ordinal);
    }

    /// <summary>Checks that runtime opt-out overrides a valid destination.</summary>
    [Fact]
    public void OptOutSuppressesDelivery()
    {
        using var handler = new RecordingHandler(200);
        using var client = new HttpClient(handler);
        using var reporter = new WidgetErrorReporting("test", SyntheticDsn(), true, client, _ => { });
        reporter.CaptureFatal("test.operation", new InvalidOperationException());

        Assert.False(reporter.IsEnabled);
        Assert.Equal(0, handler.Count);
    }

    /// <summary>Checks that the explicit probe identifies itself and records its correlation ID.</summary>
    [Fact]
    public void SyntheticProbeIdentifiesItsEnvironmentAndEvent()
    {
        using var handler = new RecordingHandler(200);
        using var client = new HttpClient(handler);
        var status = "";
        using var reporter = new WidgetErrorReporting("test", SyntheticDsn(), false, client, result => status = result);

        Assert.True(reporter.SendSynthetic());
        Assert.Equal(1, handler.Count);
        Assert.Contains("synthetic-test", handler.Body, StringComparison.Ordinal);
        Assert.Contains("synthetic.transport_check", handler.Body, StringComparison.Ordinal);
        Assert.StartsWith("http-accepted event_id=", status);
        Assert.Contains(status.Split('=')[1], handler.Body, StringComparison.Ordinal);
    }

    private static string SyntheticDsn() => $"https://{new string('a', 32)}@o1.ingest.sentry.io/1";

    private sealed class RecordingHandler(int statusCode) : HttpMessageHandler
    {
        internal int Count { get; private set; }
        internal string Body { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Count++;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return statusCode switch
            {
                -1 => throw new HttpRequestException("synthetic network failure"),
                -2 => throw new OperationCanceledException(cancellationToken),
                _ => new HttpResponseMessage((HttpStatusCode)statusCode)
            };
        }
    }
}
